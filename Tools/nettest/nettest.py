#!/usr/bin/env python3
"""Automated local network test for the client prediction prototype.

    python3 Tools/nettest/nettest.py build            # build the Linux player
    python3 Tools/nettest/nettest.py run [scenario]   # run one scenario (default: all)
    python3 Tools/nettest/nettest.py all              # build, then run every scenario

What it does:
  * Builds from a mirror copy of the project (~/.cache/mmo-game-3d/mirror) so the
    Unity Editor you have open on the real project is never touched or locked.
  * Adds realistic latency / jitter / loss with `tc netem` on the loopback interface,
    ONLY for traffic on the test port (8899), and always removes it afterwards.
  * Starts a headless server and bot clients (-batchmode -nographics), waits for
    them, then checks the [METRIC] / [SUMMARY] lines they log.

Needs: the Unity CLI (`unity`), the project's editor version installed, and
passwordless sudo for `tc` (run `sudo -v` first if it asks for a password).
"""
import argparse
import os
import random
import re
import shutil
import signal
import statistics
import subprocess
import sys
import time
import zlib
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
EXE = REPO / "Builds" / "Linux" / "mmo.x86_64"
OUT = REPO / "Builds" / "nettest"
MIRROR = Path(os.environ.get("NETTEST_MIRROR", Path.home() / ".cache" / "mmo-game-3d" / "mirror"))
PORT = int(os.environ.get("NETTEST_PORT", "8899"))
WARMUP = 3.0  # seconds of client metrics ignored while the clock settles

# netem per direction: (delay ms, jitter ms, loss %). Loopback is crossed once each
# way, so RTT is about 2 x delay.
REALISTIC = (75, 15, 2.0)

SCENARIOS = {
    # One client, no added lag: prediction must match the server exactly.
    "baseline": dict(netem=None, clients=1, duration=20, missing=0.0, local=0.0),
    # One client over a realistic link: redundant inputs and the input buffer must
    # hide the loss and jitter, so there should be almost nothing to correct.
    "lag": dict(netem=REALISTIC, clients=1, duration=30, missing=0.5, local=0.5),
    # Four bots that keep running into (and onto) each other over the same link.
    "crowd": dict(netem=REALISTIC, clients=4, duration=40, missing=3.0, local=1.0, contacts=True),
    # Players join and leave at random while two stay the whole time.
    "churn": dict(netem=REALISTIC, clients=2, duration=60, churn=8, missing=1.0, local=1.0),
    # Server and a client in ONE process, like pressing both buttons in the Editor.
    "combined": dict(netem=REALISTIC, clients=2, duration=30, host=True, missing=1.0, local=1.0),
    # A bad connection: 300 ms RTT, heavy jitter, 5% loss.
    "bad": dict(netem=(150, 40, 5.0), clients=3, duration=40, missing=5.0, local=2.0, resync=3),
}


def log(msg):
    print(msg, flush=True)


def sh(cmd, check=True):
    result = subprocess.run(cmd, shell=True, text=True, capture_output=True)
    if check and result.returncode != 0:
        raise RuntimeError(f"command failed ({result.returncode}): {cmd}\n{result.stderr.strip()}")
    return result


# ---------------------------------------------------------------- build

def editor_version():
    text = (REPO / "ProjectSettings" / "ProjectVersion.txt").read_text()
    return re.search(r"m_EditorVersion: (\S+)", text).group(1)


def build():
    MIRROR.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    log(f"[build] syncing project to {MIRROR}")
    sh(f"rsync -a --delete --exclude /Library --exclude /Temp --exclude /Logs --exclude /UserSettings "
       f"--exclude /Builds --exclude /.git --exclude '*.csproj' --exclude '*.sln' '{REPO}/' '{MIRROR}/'")

    build_log = OUT / "build.log"
    log(f"[build] building {EXE} with Unity {editor_version()} (log: {build_log})")
    started = time.time()
    result = subprocess.run(
        ["unity", "run", str(MIRROR), "--editor-version", editor_version(), "--timeout", "1800", "--no-banner",
         "--", "-executeMethod", "BuildScript.BuildLinux", "-buildOutput", str(EXE), "-logFile", str(build_log)],
        text=True, capture_output=True)
    errors = []
    if build_log.exists():
        errors = sorted(set(l.strip() for l in build_log.read_text(errors="replace").splitlines() if "error CS" in l))
    if result.returncode != 0 or not EXE.exists():
        log(result.stdout[-2000:])
        for e in errors[:30]:
            log("  " + e)
        raise SystemExit(f"[build] FAILED (exit {result.returncode}) after {time.time() - started:.0f}s")
    log(f"[build] ok in {time.time() - started:.0f}s")


# ---------------------------------------------------------------- netem

def netem_on(delay, jitter, loss):
    current = sh("tc qdisc show dev lo").stdout
    if "noqueue" not in current and "nettest" not in current and "netem" not in current:
        raise SystemExit(f"[netem] loopback already has a custom qdisc, refusing to replace it:\n{current}")
    netem_off()
    # Band 1:1 gets netem; everything else on loopback goes to band 1:4 untouched.
    sh("sudo -n tc qdisc add dev lo root handle 1: prio bands 4 priomap 3 3 3 3 3 3 3 3 3 3 3 3 3 3 3 3")
    sh(f"sudo -n tc qdisc add dev lo parent 1:1 handle 10: netem delay {delay}ms {jitter}ms distribution normal loss {loss}%")
    for direction in ("dport", "sport"):
        sh(f"sudo -n tc filter add dev lo parent 1: protocol ip prio 1 u32 match ip {direction} {PORT} 0xffff flowid 1:1")
    log(f"[netem] port {PORT}: {delay}ms +-{jitter}ms each way, {loss}% loss")


def netem_off():
    current = sh("tc qdisc show dev lo", check=False).stdout
    if "netem" in current or "prio 1:" in current:
        sh("sudo -n tc qdisc del dev lo root", check=False)


def check_sudo():
    if sh("sudo -n tc qdisc show dev lo", check=False).returncode != 0:
        raise SystemExit("[netem] sudo needs a password. Run `sudo -v` in this terminal, then try again.")


# ---------------------------------------------------------------- processes

def launch(args, log_file):
    cmd = [str(EXE), "-batchmode", "-nographics", "-port", str(PORT), "-logFile", str(log_file)] + args
    return subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, start_new_session=True)


def stop(proc, grace=5.0):
    if proc.poll() is not None:
        return
    proc.send_signal(signal.SIGTERM)
    try:
        proc.wait(grace)
    except subprocess.TimeoutExpired:
        proc.kill()
        proc.wait()


def wait_for(path, text, timeout):
    deadline = time.time() + timeout
    while time.time() < deadline:
        if path.exists() and text in path.read_text(errors="replace"):
            return True
        time.sleep(0.2)
    return False


def run_scenario(name):
    cfg = SCENARIOS[name]
    out = OUT / name
    shutil.rmtree(out, ignore_errors=True)
    out.mkdir(parents=True)
    rng = random.Random(1234)

    # (name, start offset, duration) for every client session.
    sessions = [(f"client{i}", i * 1.0, cfg["duration"]) for i in range(cfg["clients"])]
    for j in range(cfg.get("churn", 0)):
        start = rng.uniform(2, cfg["duration"] - 10)
        sessions.append((f"churn{j}", start, rng.uniform(4, 12)))

    log(f"\n=== {name}: {len(sessions)} client sessions, {cfg['duration']}s, netem={cfg['netem']}")
    procs = {}
    try:
        if cfg["netem"]:
            netem_on(*cfg["netem"])
        else:
            netem_off()

        server_log = out / "server.log"
        server_args = ["-server"]
        if cfg.get("host"):
            server_args += ["-client", "-ip", "127.0.0.1", "-bot", "4242"]
        procs["server"] = launch(server_args, server_log)
        if not wait_for(server_log, "Server started!", 30):
            raise SystemExit(f"[{name}] server did not start, see {server_log}")

        began = time.time()
        pending = sorted(sessions, key=lambda s: s[1])
        while pending or any(p.poll() is None for k, p in procs.items() if k != "server"):
            now = time.time() - began
            while pending and pending[0][1] <= now:
                client, _, duration = pending.pop(0)
                seed = zlib.crc32(client.encode()) % 100000
                procs[client] = launch(["-client", "-ip", "127.0.0.1", "-bot", str(seed),
                                        "-duration", f"{duration:.1f}"], out / f"{client}.log")
            if now > cfg["duration"] + 30:
                log(f"[{name}] clients did not quit in time, killing them")
                break
            if procs["server"].poll() is not None:
                log(f"[{name}] SERVER EXITED early (code {procs['server'].returncode})")
                break
            time.sleep(0.2)
        server_alive = procs["server"].poll() is None
        time.sleep(1.5)  # let the server log the last disconnects
    finally:
        for proc in procs.values():
            stop(proc)
        netem_off()

    return analyse(name, cfg, out, sessions, server_alive)


# ---------------------------------------------------------------- analysis

METRIC = re.compile(r"\[(METRIC|SUMMARY)\] (.*)")


def parse(path):
    rows, summary, exceptions = [], None, []
    text = path.read_text(errors="replace") if path.exists() else ""
    for line in text.splitlines():
        m = METRIC.search(line)
        if m:
            fields = dict(kv.split("=", 1) for kv in m.group(2).split() if "=" in kv)
            if m.group(1) == "SUMMARY":
                summary = fields
            else:
                rows.append(fields)
        if "Exception" in line and "ObjectDisposedException" not in line:
            exceptions.append(line.strip())
    return rows, summary, exceptions, text


def num(rows, key, role=None):
    return [float(r[key]) for r in rows if key in r and (role is None or r.get("role") == role)]


def analyse(name, cfg, out, sessions, server_alive):
    checks = []

    def check(ok, label):
        checks.append((ok, label))

    srv_rows, _, srv_exc, srv_text = parse(out / "server.log")
    tps = num(srv_rows, "tps", "server")[1:]
    player_rows = [r for r in srv_rows if r.get("role") == "server-player" and r.get("active") == "1"]
    sim_ticks = sum(num(player_rows, "ticks"))
    missing = sum(num(player_rows, "missing"))
    missing_pct = 100 * missing / sim_ticks if sim_ticks else 0.0

    check(server_alive, "server still running at the end")
    check(not srv_exc, f"server exceptions: {len(srv_exc)}")
    check(bool(tps) and 115 <= statistics.mean(tps) <= 125, f"server tick rate {statistics.mean(tps) if tps else 0:.1f}/s")

    log(f"{'client':<9}{'rtt ms':>8}{'lead':>7}{'target':>7}{'corr/s':>8}{'local/s':>8}{'maxLocalErr':>12}"
        f"{'p95Err':>8}{'visErr':>8}{'resync':>7}  result")
    clients = [(c, out / f"{c}.log") for c, _, _ in sessions]
    if cfg.get("host"):
        clients.insert(0, ("host", out / "server.log"))
    for client, path in clients:
        rows, summary, exc, text = parse(path)
        if client == "host":
            summary, exc = summary or {}, []  # killed with the server; exceptions counted above
        steady = [r for r in rows if r.get("role") == "client" and float(r.get("t", 0)) >= WARMUP]
        secs = max(len(steady), 1)
        corr = sum(num(steady, "corr")) / secs
        local = sum(num(steady, "localCorr")) / secs
        local_err = max(num(steady, "maxLocalErr") or [0])
        errs = sorted(num(steady, "maxErr")) or [0]
        p95 = errs[min(len(errs) - 1, int(0.95 * len(errs)))]
        vis = max(num(steady, "visErr") or [0])
        resync = sum(num(steady, "resync"))
        rtt = statistics.mean(num(steady, "rtt") or [0])
        lead = statistics.mean(num(steady, "lead") or [0])
        target = statistics.mean(num(steady, "target") or [0])
        spawned = "[CLIENT] spawned" in text

        ok = spawned and summary is not None and not exc
        if not client.startswith("churn"):
            ok &= local <= cfg["local"]
            if cfg["netem"]:
                # Redundant inputs mean the fastest packet carrying an input acks it,
                # so measured RTT sits below the configured mean once jitter is high.
                expected = 2 * cfg["netem"][0]
                ok &= 0.6 * expected <= rtt <= 1.25 * expected
            ok &= resync <= cfg.get("resync", 2)
            # The input lead must settle on its target (clock sync works).
            tail = steady[len(steady) // 2:]
            drift = statistics.mean([abs(float(r["lead"]) - float(r["target"])) for r in tail]) if tail else 99
            ok &= drift < 3
        check(ok, f"{client} healthy")
        log(f"{client:<9}{rtt:>8.0f}{lead:>7.1f}{target:>7.1f}{corr:>8.2f}{local:>8.2f}{local_err:>12.3f}"
            f"{p95:>8.3f}{vis:>8.3f}{resync:>7.0f}  {'ok' if ok else 'FAIL'}"
            + ("" if spawned else " (never spawned)") + ("" if summary else " (no clean exit)")
            + (f" ({len(exc)} exceptions)" if exc else ""))
        for e in exc[:3]:
            log(f"    {e}")

    limit = cfg["missing"]
    check(missing_pct <= limit, f"server inputs missing {missing_pct:.2f}% (limit {limit}%)")
    contacts = sum(num(srv_rows, "contacts", "server"))
    stacked = sum(num(srv_rows, "stacked", "server")) / 120
    log(f"  server: {contacts:.0f} player-player contacts, {stacked:.1f}s spent standing on another cube")
    if cfg.get("contacts"):
        check(contacts > 0, "players collided (the hard case was exercised)")
    joined = len(re.findall(r"\[SERVER\] player \S+ connected by tcp", srv_text))
    left = len(re.findall(r"\[SERVER\] player .* disconnected \(", srv_text))
    expected_joins = len(sessions) + (1 if cfg.get("host") else 0)
    check(joined == expected_joins, f"server saw {joined}/{expected_joins} joins, {left} leaves")
    check(left >= len(sessions), f"every client that quit was removed ({left}/{len(sessions)})")
    for e in srv_exc[:3]:
        log(f"    server: {e}")

    passed = all(ok for ok, _ in checks)
    for ok, label in checks:
        log(f"  [{'ok' if ok else 'FAIL'}] {label}")
    log(f"=== {name}: {'PASS' if passed else 'FAIL'}  (logs: {out})")
    return passed


# ---------------------------------------------------------------- main

def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=["build", "run", "all"])
    parser.add_argument("scenarios", nargs="*", help=f"subset of: {', '.join(SCENARIOS)}")
    args = parser.parse_args()

    if args.command in ("build", "all"):
        build()
    if args.command == "build":
        return

    names = args.scenarios or list(SCENARIOS)
    unknown = [n for n in names if n not in SCENARIOS]
    if unknown:
        raise SystemExit(f"unknown scenario(s): {unknown}")
    if not EXE.exists():
        raise SystemExit(f"{EXE} not found, run the build first")
    if any(SCENARIOS[n]["netem"] for n in names):
        check_sudo()

    results = {}
    try:
        for name in names:
            results[name] = run_scenario(name)
    finally:
        netem_off()

    log("\n" + "  ".join(f"{n}: {'PASS' if ok else 'FAIL'}" for n, ok in results.items()))
    sys.exit(0 if all(results.values()) else 1)


if __name__ == "__main__":
    main()
