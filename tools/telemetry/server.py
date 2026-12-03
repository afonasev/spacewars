"""Spacewars telemetry receiver. Run behind an HTTPS proxy with access logs disabled."""

import argparse
from contextlib import nullcontext
import base64
import gzip
import io
import json
import os
import re
import shutil
import sqlite3
import sys
import time
import zlib
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

# Both services use the same locking and eviction logic against the shared archive.
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "services" / "native-internet"))
from replay_archive import ArchiveFull, ReplayArchive, fits

DAY = 86400
RETENTION = 30 * DAY
MAX_BODY = 120_000
MAX_TIMELINE = 64_000
IDENTIFIER = re.compile(r"[a-zA-Z0-9][a-zA-Z0-9_.+-]{0,63}\Z")
FRAME = re.compile(r"(?:Spacewars|UnityEngine|UnityEditor|System|Newtonsoft|Mono)\.[A-Za-z0-9_.+]{1,155}\Z")


def exact(obj, fields):
    return type(obj) is dict and set(obj) == set(fields.split())


def number(x, low, high):
    return type(x) is int and low <= x <= high


TIMELINE_START = re.compile(rb'\{\s*"v"\s*:\s*1,\s*"events"\s*:\s*\[\s*')
TIMELINE_END = re.compile(rb'\]\s*\}\s*\Z')
EVENT = re.compile(rb'\[\s*(0|[1-9][0-9]{0,9})\s*,\s*(0|[1-9][0-9]{0,9})\s*,\s*'
                   rb'(0|[1-9][0-9]{0,9})\s*,\s*(0|[1-9][0-9]{0,9})\s*\]\s*')
EVENT_SEPARATOR = re.compile(rb',\s*')


def valid_events(stream, slots):
    # The client writes one compact JSON document. Read it a chunk at a time so
    # validating compressed input uses bounded memory even for highly repetitive matches.
    chunk = stream.read(65536)
    start = TIMELINE_START.match(chunk)
    if start is None:
        return False
    cursor = start.end()
    needs_event = False
    while True:
        if len(chunk) - cursor < 128:
            chunk = chunk[cursor:] + stream.read(65536)
            cursor = 0
        if not needs_event and TIMELINE_END.fullmatch(chunk, cursor):
            return not stream.read(1)
        event = EVENT.match(chunk, cursor)
        if event is None:
            return False
        seconds, slot, kind, entity = map(int, event.groups())
        if slot >= slots or kind > 18 or seconds > 2**31 - 1 or entity > 2**31 - 1:
            return False
        cursor = event.end()
        if len(chunk) - cursor < 128:
            chunk = chunk[cursor:] + stream.read(65536)
            cursor = 0
        separator = EVENT_SEPARATOR.match(chunk, cursor)
        if separator is None:
            return bool(TIMELINE_END.fullmatch(chunk, cursor)) and not stream.read(1)
        cursor = separator.end()
        needs_event = True


def valid_timeline(encoded, slots):
    if not isinstance(encoded, str) or len(encoded) > ((MAX_TIMELINE + 2) // 3) * 4:
        return False
    try:
        data = base64.b64decode(encoded, validate=True)
        if len(data) > MAX_TIMELINE:
            return False
        with gzip.GzipFile(fileobj=io.BytesIO(data)) as stream:
            return valid_events(stream, slots)
    except (ValueError, OSError, EOFError, zlib.error):
        return False


def valid_record(row):
    if not exact(row, "v id at client kind data") or not number(row["v"], 1, 1):
        return False
    if not isinstance(row["id"], str) or re.fullmatch("[0-9a-f]{32}", row["id"]) is None:
        return False
    if not number(row["at"], 0, 2**53) or not isinstance(row["client"], str) or not IDENTIFIER.fullmatch(row["client"]):
        return False
    data = row["data"]
    if row["kind"] == "error":
        return (
            exact(data, "os type stack count")
            and data["os"] in ("macos", "windows", "linux", "other")
            and data["type"] in ("Error", "Exception", "Assert", "InterruptedProcess")
            and type(data["stack"]) is list and len(data["stack"]) <= 16
            and all(isinstance(frame, str) and FRAME.fullmatch(frame) for frame in data["stack"])
            and number(data["count"], 1, 2**31 - 1)
        )
    if row["kind"] != "match" or not exact(data, "map profile revision mode seconds winner reason players timeline"):
        return False
    if not all(isinstance(data[k], str) and IDENTIFIER.fullmatch(data[k]) for k in ("map", "profile")):
        return False
    players = data["players"]
    if not isinstance(players, list) or not 1 <= len(players) <= 8:
        return False
    for index, player in enumerate(players):
        if not exact(player, "slot team human difficulty handicap units"):
            return False
        if not number(player["slot"], index, index) or not number(player["team"], 1, 8):
            return False
        if type(player["human"]) is not bool or not number(player["handicap"], 0, 50) or player["handicap"] not in (0, 10, 25, 50):
            return False
        if player["human"]:
            if player["difficulty"] is not None:
                return False
        elif not number(player["difficulty"], 0, 16):
            return False
        units = player["units"]
        if type(units) is not dict or len(units) > 64 or not all(
            re.fullmatch("[0-9]{1,3}", key) and number(val, 1, 2**31 - 1) for key, val in units.items()
        ):
            return False
    wins = ("Destruction", "Surrender", "Domination")
    unfinished = ("Left", "Disconnected", "Interrupted")
    return (
        number(data["revision"], 1, 2**31 - 1)
        and data["mode"] in ("Destruction", "Domination")
        and number(data["seconds"], 0, 2**31 - 1)
        and (
            data["reason"] in wins and number(data["winner"], 1, 8)
            and any(p["team"] == data["winner"] for p in players)
            or data["reason"] in unfinished and data["winner"] is None
        )
        and (data["timeline"] is None or valid_timeline(data["timeline"], len(players)))
    )


class Store:
    def __init__(self, database, clock=time.time, disk_usage=shutil.disk_usage, replay_db=None):
        self.clock = clock
        self.path = database.parent
        self.disk_usage = disk_usage
        self.replay_db = Path(replay_db).resolve() if replay_db else None
        if self.replay_db and self.replay_db.parent.stat().st_dev != self.path.stat().st_dev:
            raise ValueError("telemetry and the replay archive must be on the same filesystem")
        self.db = sqlite3.connect(database)
        self.db.execute("PRAGMA auto_vacuum=FULL")
        self.db.execute("PRAGMA secure_delete=ON")
        self.db.execute(
            "CREATE TABLE IF NOT EXISTS records ("
            "id TEXT PRIMARY KEY, event_time INTEGER NOT NULL, kind TEXT NOT NULL, payload TEXT NOT NULL)"
        )
        self.db.execute("CREATE INDEX IF NOT EXISTS records_age ON records(event_time, id)")
        self.db.commit()

    def rotate(self):
        with self.db:
            self.db.execute("DELETE FROM records WHERE event_time <= ?", (int(self.clock()) - RETENTION,))

    def ingest(self, record):
        now = int(self.clock())
        at = min(record["at"], now)
        if at <= now - RETENTION:
            return 204
        self.rotate()
        record["at"] = at
        payload = json.dumps(record, separators=(",", ":"), ensure_ascii=True)
        previous = self.db.execute("SELECT kind, payload FROM records WHERE id = ?", (record["id"],)).fetchone()
        if previous is not None:
            if previous[0] != "error" or record["kind"] != "error":
                return 204
            old = json.loads(previous[1])
            data, old_data = record["data"], old["data"]
            if (data["count"] <= old_data["count"] or record["client"] != old["client"]
                    or any(data[key] != old_data[key] for key in ("type", "os", "stack"))):
                return 204
            old_data["count"] = data["count"]
            payload = json.dumps(old, separators=(",", ":"), ensure_ascii=True)

        # The receiver serializes requests. The budget lock coordinates with
        # the replay process and keeps the reclaimed space available until commit.
        growth = 2 * len(payload) + 128 * 1024
        archive = ReplayArchive(self.replay_db, self.clock, self.disk_usage, initialize=False) if self.replay_db else None
        try:
            with archive.budget() if archive else nullcontext():
                if archive:
                    archive.reserve(growth, volume=self.path)
                elif not fits(self.path, growth, self.disk_usage):
                    return 503
                with self.db:
                    if previous is None:
                        self.db.execute("INSERT OR IGNORE INTO records VALUES (?, ?, ?, ?)",
                                        (record["id"], at, record["kind"], payload))
                    else:
                        self.db.execute("UPDATE records SET payload = ? WHERE id = ?", (payload, record["id"]))
        except ArchiveFull:
            return 503
        finally:
            if archive:
                archive.close()
        return 204


class Receiver(HTTPServer):
    def __init__(self, address, store):
        self.store = store
        self.next_rotation = 0
        super().__init__(address, Handler)

    def service_actions(self):
        now = time.monotonic()
        if now >= self.next_rotation:
            self.next_rotation = now + 60
            try:
                self.store.rotate()
            except (OSError, sqlite3.Error):
                # Retain the database and retry on the next interval.
                pass

    def handle_error(self, request, client_address):
        # BaseServer otherwise writes endpoint IPs and exception contents to stderr.
        pass


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        self.request.settimeout(5)
        super().setup()

    def log_message(self, *args):
        pass

    def reply(self, status):
        self.send_response(status)
        self.send_header("Content-Length", "0")
        self.end_headers()

    def do_POST(self):
        if self.path != "/v1/telemetry":
            self.reply(404)
            return
        if self.headers.get_content_type() != "application/json" or self.headers.get("Transfer-Encoding"):
            self.reply(415)
            return
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if not 0 < length <= MAX_BODY:
                self.reply(413)
                return
            record = json.loads(self.rfile.read(length))
            if not valid_record(record):
                self.reply(400)
                return
        except (ValueError, RecursionError):
            self.reply(400)
            return
        except OSError:
            return
        try:
            status = self.server.store.ingest(record)
        except (OSError, sqlite3.Error):
            status = 503
        self.reply(status)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bind", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8086)
    parser.add_argument("--database", required=True, type=Path)
    parser.add_argument("--replay-db", default=os.environ.get("SPACEWARS_REPLAY_DB"), type=Path)
    args = parser.parse_args()
    args.database.parent.mkdir(parents=True, exist_ok=True)
    store = Store(args.database, replay_db=args.replay_db)
    try:
        with Receiver((args.bind, args.port), store) as server:
            server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        store.db.close()


if __name__ == "__main__":
    main()
