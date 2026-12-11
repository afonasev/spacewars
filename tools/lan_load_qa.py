"""Measure eight-seat input response in a local Player and across seven delayed LAN links."""
import argparse
import asyncio
import json
import math
import os
from pathlib import Path
import statistics
import sys
import time

from lan_motion_qa import forward
from native_plugins import MACOS_RECAST_NAME, validate_macos_recast


async def run(player, output, mode):
    folder = output / mode
    folder.mkdir(parents=True, exist_ok=False)
    port = None
    samples = [[], []]
    connected = 0
    tasks = set()

    async def proxy_connection(reader, writer):
        nonlocal connected
        connected += 1
        upstream_port = int((folder / "host-port").read_text())
        upstream_reader, upstream_writer = await asyncio.open_connection("127.0.0.1", upstream_port)
        relays = [
            asyncio.create_task(forward(reader, upstream_writer, int(mode), 7, samples[0])),
            asyncio.create_task(forward(upstream_reader, writer, int(mode), 37, samples[1])),
        ]
        try:
            await asyncio.wait(relays, return_when=asyncio.FIRST_COMPLETED)
            for relay in relays:
                if relay.done():
                    relay.result()
        finally:
            for relay in relays:
                relay.cancel()
            await asyncio.gather(*relays, return_exceptions=True)
            writer.close()
            upstream_writer.close()

    def accept(reader, writer):
        task = asyncio.create_task(proxy_connection(reader, writer))
        tasks.add(task)
        def finished(done):
            writer.close()
            tasks.discard(done)
            if not done.cancelled():
                error = done.exception()
                if error and not isinstance(error, (ConnectionError, asyncio.IncompleteReadError)):
                    print(f"Proxy connection failed: {error}", file=sys.stderr)
        task.add_done_callback(finished)

    server = None
    processes = []
    try:
        if mode != "local":
            server = await asyncio.start_server(accept, "127.0.0.1", 0)
            port = server.sockets[0].getsockname()[1]
        roles = ["local"] if mode == "local" else ["host", "guest"]
        for role in roles:
            data = folder / (role + "-data")
            data.mkdir()
            env = dict(os.environ, SPACEWARS_TELEMETRY_ENDPOINT="off")
            if port:
                env["SPACEWARS_LAN_QA_PROXY_PORT"] = str(port)
                env["SPACEWARS_QA_LAN_DISCOVERY_PORT"] = str(port)
            proc = await asyncio.create_subprocess_exec(
                str(player), "-noaudio", "-muted", "-screen-fullscreen", "0", "-screen-width", "960",
                "-screen-height", "600", "-persistentDataPath", str(data), "-logFile", str(folder / (role + ".log")),
                "-networkLoad400", "-lanEvidence", role, str(folder), env=env)
            processes.append(proc)
        deadline = time.monotonic() + 210
        while any(p.returncode is None for p in processes):
            failure = next(folder.glob("*-failure.txt"), None)
            if failure:
                raise RuntimeError(failure.read_text().splitlines()[0])
            if time.monotonic() > deadline or any(p.returncode not in (0, None) for p in processes):
                raise RuntimeError(f"{mode}: Player timeout or failure. Inspect {folder}")
            await asyncio.sleep(.2)
        if any(p.returncode for p in processes):
            raise RuntimeError(f"{mode}: failed Player")
    finally:
        if server:
            server.close()
        for proc in processes:
            if proc.returncode is None:
                proc.terminate()
        for proc in processes:
            try:
                await asyncio.wait_for(proc.wait(), timeout=6)
            except TimeoutError:
                proc.kill()
                await proc.wait()
        active = list(tasks)
        for task in active:
            task.cancel()
        await asyncio.gather(*active, return_exceptions=True)
        if server:
            await server.wait_closed()
    role = roles[-1]
    measured = json.loads((folder / (role + "-input.json")).read_text())
    motion = (folder / (roles[0] + "-motion.csv")).read_text().splitlines()[1:]
    summary = {"mode": mode, "connections": connected, "medianOneWayMs": [
        round(statistics.median(s), 1) if s else None for s in samples],
        "maxDisplaced": max(int(row.split(",")[3]) for row in motion), "response": {}}
    for action in ("menu", "cursor", "mouseCursor", "marker"):
        group = [s for s in measured if s["action"] == action and s["hit"]]
        values = sorted(s["ms"] for s in group)
        if len(values) != 12:
            raise RuntimeError(f"Incomplete {action} measurements")
        summary["response"][action] = {"samples": len(values), "medianMs": statistics.median(values),
                                       "p95Ms": values[math.ceil(.95 * len(values)) - 1],
                                       "maxMs": max(values), "maxFrames": max(s["frames"] for s in group)}
    (folder / "summary.json").write_text(json.dumps(summary, indent=2))
    print(json.dumps(summary), flush=True)
    if summary["maxDisplaced"] != 400:
        raise RuntimeError(f"Peak displacement covered {summary['maxDisplaced']} of 400 units")
    if mode != "local" and connected != 7:
        raise RuntimeError(f"Expected seven connections, got {connected}")


async def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("modes", nargs="+", choices=("local", "50", "2000"))
    args = parser.parse_args()
    player = args.player.resolve()
    if sys.platform == "darwin":
        validate_macos_recast(player.parents[1] / "Plugins" / MACOS_RECAST_NAME)
    failures = []
    for mode in args.modes:
        try:
            await run(player, args.output.resolve(), mode)
        except (RuntimeError, ValueError, OSError) as exc:
            failures.append(f"{mode}: {exc}")
            print(failures[-1], file=sys.stderr, flush=True)
    if failures:
        raise SystemExit("\n".join(failures))


if __name__ == "__main__":
    asyncio.run(main())
