"""Run two local development Players through a bidirectional jittered LAN proxy."""
import argparse
import asyncio
import csv
import json
import math
import os
from pathlib import Path
import random
import statistics
import sys

from native_plugins import MACOS_RECAST_NAME, validate_macos_recast


async def forward(reader, writer, rtt, seed, observed):
    """Delay each framed message independently while preserving TCP delivery order."""
    queue = asyncio.Queue(maxsize=64)
    loop = asyncio.get_running_loop()
    rng = random.Random(seed)

    async def receive():
        try:
            while True:
                header = await reader.readexactly(4)
                body = await reader.readexactly(int.from_bytes(header, "big"))
                now = loop.time()
                due = now + (rtt / 2 + rng.uniform(-20, 20)) / 1000
                await queue.put((due, now, header + body))
        except asyncio.IncompleteReadError:
            await queue.put(None)

    task = asyncio.create_task(receive())
    try:
        while (item := await queue.get()) is not None:
            due, received, message = item
            await asyncio.sleep(max(0, due - loop.time()))
            writer.write(message)
            await writer.drain()
            observed.append((loop.time() - received) * 1000)
    finally:
        task.cancel()
        writer.close()


async def run(player, folder, rtt):
    folder.mkdir(parents=True, exist_ok=False)
    samples = [[], []]
    async def connect(reader, writer):
        port = int((folder / "host-port").read_text())
        remote, upstream = await asyncio.open_connection("127.0.0.1", port)
        await asyncio.gather(forward(reader, upstream, rtt, 7, samples[0]),
                             forward(remote, writer, rtt, 37, samples[1]))

    async with await asyncio.start_server(connect, "127.0.0.1", 0) as proxy:
        proxy_port = proxy.sockets[0].getsockname()[1]
        processes = []
        try:
            for role in ("host", "guest"):
                data = folder / (role + "-data")
                data.mkdir()
                processes.append(await asyncio.create_subprocess_exec(
                    str(Path(__file__).resolve().parent / "unity.sh"), "player", str(player),
                    "-noaudio", "-muted", "-screen-fullscreen", "0", "-screen-width", "960",
                    "-screen-height", "600", "-persistentDataPath", str(data),
                    "-logFile", str(folder / (role + ".log")), "-lanEvidence", role, str(folder),
                    env={**os.environ, "SPACEWARS_LAN_QA_PROXY_PORT": str(proxy_port)}))
            codes = await asyncio.wait_for(asyncio.gather(*(p.wait() for p in processes)), 240)
            if any(codes):
                raise RuntimeError(f"Player exits {codes}, see {folder}")
        finally:
            for process in processes:
                if process.returncode is None:
                    process.terminate()
            await asyncio.gather(*(p.wait() for p in processes))
    with (folder / "guest-motion.csv").open() as file:
        rows = list(csv.DictReader(file))
    between = sum(a["tick"] == b["tick"] and (a["x"], a["z"]) != (b["x"], b["z"])
                  for a, b in zip(rows, rows[1:]))
    guest = json.loads((folder / "guest-result.json").read_text())
    with (folder / "host-positions.csv").open() as file:
        points = {int(t): (float(x), float(z)) for t, unit, x, z in csv.reader(file)
                  if int(unit) == guest["unit"]}
    errors = []
    for row in rows:
        t = float(row["displayTick"])
        low, high = math.floor(t), math.ceil(t)
        if low not in points or high not in points or points[low] == points[high]:
            continue
        a, b = points[low], points[high]
        expected = tuple(v + (w - v) * (t - low) for v, w in zip(a, b))
        errors.append(math.dist(expected, (float(row["x"]), float(row["z"]))))
    if len(errors) < 3 or max(errors) > .001:
        raise RuntimeError(f"Rendered trajectory mismatch: {len(errors)} samples, worst={max(errors, default=None)}")
    elapsed = float(rows[-1]["time"]) - float(rows[0]["time"])
    updates = sum(a["tick"] != b["tick"] for a, b in zip(rows, rows[1:]))
    result = {"targetRttMs": rtt, "jitterMsEachWay": 20,
              "guestUpdatesPerSecond": round(updates / elapsed, 1),
              "movingSamplesChecked": len(errors), "maxPathErrorMetres": max(errors),
              "medianInjectedOneWayMs": [round(statistics.median(s), 1) for s in samples],
              "renderFrames": len(rows), "movingFramesBetweenPackets": between,
              "guest": guest,
              "host": json.loads((folder / "host-result.json").read_text())}
    (folder / "motion-result.json").write_text(json.dumps(result, ensure_ascii=False, indent=2))
    print(json.dumps(result, ensure_ascii=False), flush=True)


async def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    player = args.player.resolve()
    if sys.platform == "darwin":
        validate_macos_recast(player.parents[1] / "Plugins" / MACOS_RECAST_NAME)
    for rtt in (50, 150):
        await run(player, args.output.resolve() / str(rtt), rtt)


if __name__ == "__main__":
    asyncio.run(main())
