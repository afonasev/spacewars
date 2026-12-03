import base64
from collections import namedtuple
from contextlib import closing
import gzip
import http.client
import json
import queue
import sqlite3
import tempfile
import threading
import unittest
from pathlib import Path

from server import DAY, Receiver, ReplayArchive, Store, valid_record
from replay_archive import FRAME, token_hash

DiskUsage = namedtuple("DiskUsage", "total used free")


def error(at, ordinal, count=1):
    return {
        "v": 1, "id": f"{ordinal:032x}", "at": at, "client": "0.6.20", "kind": "error",
        "data": {"os": "macos", "type": "Exception", "stack": ["Spacewars.Game.Run"], "count": count},
    }


def match(at, ordinal):
    timeline = json.dumps({"v": 1, "events": [[2, 0, 1, 4]]}).encode()
    return {
        "v": 1, "id": f"{ordinal:032x}", "at": at, "client": "0.6.20", "kind": "match",
        "data": {
            "map": "crossings-v1", "profile": "spacewars-default", "revision": 26,
            "mode": "Domination", "seconds": 12, "winner": 2, "reason": "Surrender",
            "players": [
                {"slot": 0, "team": 1, "human": True, "difficulty": None, "handicap": 10, "units": {"4": 1}},
                {"slot": 1, "team": 2, "human": False, "difficulty": 3, "handicap": 25, "units": {}},
            ],
            "timeline": base64.b64encode(gzip.compress(timeline)).decode(),
        },
    }


class TelemetryTests(unittest.TestCase):
    def test_http_receipts_retry_and_privacy(self):
        now = DAY * 100
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "telemetry.sqlite"
            ready = queue.Queue()

            def serve():
                store = Store(path, clock=lambda: now, disk_usage=lambda _: DiskUsage(10_000_000, 4_000_000, 6_000_000))
                try:
                    with Receiver(("127.0.0.1", 0), store) as receiver:
                        ready.put(receiver)
                        receiver.serve_forever(poll_interval=0.05)
                finally:
                    store.db.close()

            worker = threading.Thread(target=serve)
            worker.start()
            receiver = ready.get(timeout=5)
            try:
                def send(record):
                    with closing(http.client.HTTPConnection("127.0.0.1", receiver.server_port, timeout=5)) as connection:
                        connection.request("POST", "/v1/telemetry", json.dumps(record),
                                           {"Content-Type": "application/json"})
                        return connection.getresponse().status

                self.assertEqual(send(match(now, 1)), 204)
                self.assertEqual(send(match(now, 1)), 204)
                self.assertEqual(send(error(now, 2)), 204)
                self.assertEqual(send(error(now, 2, 3)), 204)
                self.assertEqual(send(error(now, 2, 2)), 204)
                invalid = match(now, 3)
                invalid["data"]["players"][0]["name"] = "private"
                self.assertEqual(send(invalid), 400)
                invalid = error(now, 4)
                invalid["data"]["stack"] = ["at /Users/local/private.cs:123"]
                self.assertEqual(send(invalid), 400)
                self.assertEqual(send(error(now - DAY * 31, 5)), 204)
                with sqlite3.connect(path) as conn:
                    stored = [json.loads(row[0]) for row in conn.execute("SELECT payload FROM records ORDER BY id")]
                self.assertEqual(len(stored), 2)
                self.assertEqual(stored[1]["data"]["count"], 3)
            finally:
                receiver.shutdown()
                worker.join(timeout=5)

    def test_age_threshold_rejects_writes_without_deleting_telemetry(self):
        now = DAY * 100
        pressure = [0]

        def disk(_):
            fraction = pressure[0]
            return DiskUsage(10_000_000, 100_000 * fraction, 100_000 * (100 - fraction))

        with tempfile.TemporaryDirectory() as folder:
            store = Store(Path(folder) / "test.sqlite", lambda: now, disk)
            try:
                self.assertEqual(store.ingest(error(now - 29 * DAY, 1)), 204)
                self.assertEqual(store.ingest(error(now - DAY, 2)), 204)
                now += DAY
                store.rotate()
                self.assertEqual(store.db.execute("SELECT count(*) FROM records").fetchone()[0], 1)
                pressure[0] = 85
                self.assertEqual(store.ingest(error(now, 3)), 503)
                self.assertEqual(store.db.execute("SELECT count(*) FROM records").fetchone()[0], 1)
                self.assertEqual(store.ingest(error(now - 2 * DAY, 2)), 204)
                pressure[0] = 82
                self.assertEqual(store.ingest(error(now, 3)), 204)
            finally:
                store.db.close()

    def test_shared_volume_eviction_reclaims_multiple_old_replays_first(self):
        now = DAY * 100
        total = 16_000_000
        background = 100_000
        with tempfile.TemporaryDirectory() as folder:
            folder = Path(folder)
            path = folder / "replays.sqlite3"

            def disk(_):
                used = background + sum(entry.stat().st_size for entry in folder.iterdir())
                return DiskUsage(total, used, total - used)

            with closing(ReplayArchive(path, lambda: now, disk)) as archive:
                store = Store(folder / "telemetry.sqlite", lambda: now, disk, path)
                self.addCleanup(store.db.close)
                humanless = match(now, 1)
                humanless["data"]["players"][0].update(human=False, difficulty=2)
                self.assertTrue(valid_record(humanless))
                self.assertEqual(store.ingest(humanless), 204)
                secret = "a" * 64
                token = "b" * 64
                ids = [f"{i:032x}" for i in range(1, 5)]
                for i, key in enumerate(ids, 1):
                    now += 1
                    archive.begin(key, "lan:" + key, token_hash(secret), {}, [token])
                    frame = FRAME.pack(0, 400_000) + b"x" * 400_000
                    archive.append(key, secret, 0, frame)
                    if i < 4:
                        archive.seal(key, secret, {}, {})
                    archive.db.execute("PRAGMA wal_checkpoint(TRUNCATE)")
                start_size = path.stat().st_size
                background += total * 85 // 100 - disk(folder).used + 500_000
                self.assertEqual(store.ingest(match(now, 2)), 204)
                self.assertEqual(store.ingest(match(now, 2)), 204)
                remaining = archive.db.execute("SELECT id FROM replay ORDER BY started").fetchall()
                self.assertEqual(remaining, [(ids[2],), (ids[3],)])
                self.assertLess(path.stat().st_size, start_size - 750_000)
                self.assertLessEqual(disk(folder).used, total * 85 // 100)
                self.assertEqual(store.db.execute("SELECT count(*) FROM records").fetchone()[0], 2)

                # With no completed match eligible, keep existing telemetry and refuse a new write.
                background += total * 85 // 100 - disk(folder).used + 500_000
                self.assertEqual(store.ingest(match(now, 3)), 503)
                self.assertEqual(store.db.execute("SELECT count(*) FROM records").fetchone()[0], 2)
                self.assertEqual(archive.db.execute("SELECT id FROM replay").fetchall(), [(ids[3],)])

    def test_uncompressed_identifiers_and_compressed_limit(self):
        record = match(DAY, 1)
        self.assertTrue(valid_record(record))
        long_timeline = gzip.compress(b'{"v":1,"events":[' + b'[0,0,0,0],' * 240_000 + b'[1,1,2,3]]}')
        self.assertLess(len(long_timeline), 64000)
        record["data"]["timeline"] = base64.b64encode(long_timeline).decode()
        self.assertTrue(valid_record(record))
        record["data"]["timeline"] = base64.b64encode(b"x" * 64001).decode()
        self.assertFalse(valid_record(record))
        record["data"]["timeline"] = None
        self.assertTrue(valid_record(record))
        record["data"]["players"][0]["handicap"] = 11
        self.assertFalse(valid_record(record))


if __name__ == "__main__":
    unittest.main()
