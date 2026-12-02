#!/usr/bin/env python3
"""Sample a running isolated endurance test through procfs and its evidence files."""

import argparse
import hashlib
import json
import os
import time
from pathlib import Path


def process(pid):
    try:
        base = Path("/proc") / str(pid)
        fields = (base / "stat").read_text().rsplit(")", 1)[1].split()
        return {
            "identity": [pid, int(fields[19])],
            "cpu_ticks": int(fields[11]) + int(fields[12]),
            "rss_bytes": int(fields[21]) * os.sysconf("SC_PAGE_SIZE"),
            "threads": int(fields[17]),
            "fds": len(list((base / "fd").iterdir())),
            "state": fields[0],
        }
    except (ProcessLookupError, FileNotFoundError):
        return None


def directory(path, suffixes=()):
    count = size = 0
    for root, _, files in os.walk(path):
        for name in files:
            if suffixes and not name.endswith(suffixes):
                continue
            try:
                size += (Path(root) / name).lstat().st_size
            except FileNotFoundError:
                continue
            count += 1
    return {"files": count, "bytes": size}


def ffmpeg_children(pid):
    seen = set()
    for task in (Path("/proc") / str(pid) / "task").glob("*/children"):
        try:
            seen.update(int(value) for value in task.read_text().split())
        except (ProcessLookupError, FileNotFoundError):
            continue
    children = []
    for child in sorted(seen):
        try:
            name = (Path("/proc") / str(child) / "comm").read_text().strip()
        except (ProcessLookupError, FileNotFoundError):
            continue
        if name == "ffmpeg" and (snapshot := process(child)):
            children.append(snapshot)
    return children


def log_events(path, offset):
    markers = {
        "slate_recoveries": b"ended early. Inserting a generated station slate",
        "hardware_fallbacks": b"Switching this stream to software",
        "stream_errors": b"ended with",
        "error_lines": b"[ERR]",
    }
    counts = dict.fromkeys(markers, 0)
    with path.open("rb") as handle:
        handle.seek(offset)
        for line in handle:
            for key, marker in markers.items():
                if marker in line:
                    counts[key] += 1
        return counts, handle.tell()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("worktree", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--interval", type=int, default=10, choices=range(5, 61))
    args = parser.parse_args()
    root = args.worktree.resolve(strict=True)
    server = root / ".test-server"
    run = root / ".artifacts/endurance-24h"
    if args.output.resolve().is_relative_to(root):
        raise SystemExit("Choose an observer output outside the measured worktree.")
    runner = int((run / "runner.pid").read_text())
    jellyfin = int((server / "server.pid").read_text())
    runner_command = (Path("/proc") / str(runner) / "cmdline").read_bytes().split(b"\0")
    server_command = (Path("/proc") / str(jellyfin) / "cmdline").read_bytes().split(b"\0")
    if str(root / "tests/PseudoTV.IntegrationTests/endurance.py").encode() not in runner_command:
        raise SystemExit("Endurance runner identity does not match the requested worktree.")
    if f"--datadir={server / 'data'}".encode() not in server_command:
        raise SystemExit("Jellyfin identity does not match the isolated worktree.")
    expected_hash = (run / "package.sha256").read_text().split()[0]
    package = root / ".artifacts/fbc4b20/PseudoTV.Live.Jellyfin-0.1.0.0.zip"
    if hashlib.sha256(package.read_bytes()).hexdigest() != expected_hash:
        raise SystemExit("The preserved package does not match the reported run.")
    result = run / "endurance.result.json"
    log = server / "log/console.log"
    offset = log.stat().st_size
    previous = {}
    last_workers = set()
    starts = 0
    original = {pid: process(pid)["identity"] for pid in (runner, jellyfin)}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("x", encoding="utf-8") as evidence:
        while True:
            stamp = time.monotonic()
            sample = {pid: process(pid) for pid in (runner, jellyfin)}
            live = all(row and row["identity"] == original[pid] and row["state"] != "Z"
                       for pid, row in sample.items())
            workers = ffmpeg_children(jellyfin) if live else []
            now_workers = {tuple(row["identity"]) for row in workers}
            starts += len(now_workers - last_workers)
            last_workers = now_workers
            for row in [*filter(None, sample.values()), *workers]:
                identity = tuple(row["identity"])
                if identity in previous:
                    ticks, sampled = previous[identity]
                    row["cpu_percent_one_core"] = round(
                        100 * (row["cpu_ticks"] - ticks) / (stamp - sampled) / os.sysconf("SC_CLK_TCK"), 2)
            previous = {tuple(row["identity"]): (row["cpu_ticks"], stamp)
                        for row in [*filter(None, sample.values()), *workers]}
            events, offset = log_events(log, offset)
            record = {
                "time_unix": time.time(), "runner": sample[runner], "jellyfin": sample[jellyfin],
                "ffmpeg": workers, "observed_worker_starts": starts, "new_log_events": events,
                "transcode_cache": directory(server / "cache/transcodes"),
                "hls_segments_in_transcode_cache": directory(server / "cache/transcodes", (".ts", ".m4s", ".mp4")),
                "isolation_cache": directory(server / "cache"),
                "gpu": "software run; no attributed engine sample",
            }
            if result.exists() and result.stat().st_size:
                record["harness_result"] = json.loads(result.read_text())
            evidence.write(json.dumps(record, separators=(",", ":")) + "\n")
            evidence.flush()
            if "harness_result" in record or not live:
                break
            time.sleep(args.interval)


if __name__ == "__main__":
    main()
