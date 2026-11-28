#!/usr/bin/env python3
"""Takes the README screenshots (Docs/img/) from the Linux build.

    python3 Tools/nettest/nettest.py build     # first, if the code changed
    python3 Tools/nettest/screenshots.py

The game runs on a hidden X display (Xvfb), so no window opens on your desktop.
It renders with Vulkan on the real GPU; the Xvfb OpenGL fallback is software-only
and too slow (a few fps), which would make the on-screen numbers meaningless.

Shots:
  tela-inicial   start screen
  jogo-sem-lag   host (server + client in one window) and two bot clients, no lag
  jogo-com-lag   the same with 150 +-40 ms each way and 5% loss (tc netem, port 8899)
"""
import os
import subprocess
import time
from pathlib import Path

import nettest as nt

IMG = nt.REPO / "Docs" / "img"
LOGS = nt.OUT / "screenshots"
DISPLAY = ":77"
WIDTH, HEIGHT = 1280, 720


def window(args, name, env):
    return subprocess.Popen(
        [str(nt.EXE), "-force-vulkan", "-screen-fullscreen", "0",
         "-screen-width", str(WIDTH), "-screen-height", str(HEIGHT),
         "-port", str(nt.PORT), "-logFile", str(LOGS / f"{name}.log")] + args,
        env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def shot(name):
    subprocess.run(["import", "-display", DISPLAY, "-window", "root", str(IMG / f"{name}.png")], check=True)
    nt.log(f"[shot] {IMG / name}.png")


def match(env, name, settle):
    """Host window plus two headless bots; returns the processes."""
    procs = [window(["-server", "-client", "-bot", "1"], f"{name}-host", env)]
    time.sleep(4)
    for seed in (2, 3):
        procs.append(nt.launch(["-port", str(nt.PORT), "-client", "-ip", "127.0.0.1", "-bot", str(seed)],
                               LOGS / f"{name}-bot{seed}.log"))
    time.sleep(settle)
    return procs


def main():
    if not nt.EXE.exists():
        raise SystemExit(f"{nt.EXE} not found: run `python3 Tools/nettest/nettest.py build` first")
    IMG.mkdir(parents=True, exist_ok=True)
    LOGS.mkdir(parents=True, exist_ok=True)
    nt.check_sudo()

    xvfb = subprocess.Popen(["Xvfb", DISPLAY, "-screen", "0", f"{WIDTH}x{HEIGHT}x24", "-nolisten", "tcp"],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    env = dict(os.environ, DISPLAY=DISPLAY)
    env.pop("WAYLAND_DISPLAY", None)
    procs = []
    try:
        time.sleep(1.5)
        start = window([], "start", env)
        time.sleep(6)
        shot("tela-inicial")
        nt.stop(start)

        procs = match(env, "sem-lag", 14)
        shot("jogo-sem-lag")
        for p in procs: nt.stop(p)

        nt.netem_on(150, 40, 5.0)
        procs = match(env, "com-lag", 13)
        shot("jogo-com-lag")
    finally:
        for p in procs: nt.stop(p)
        nt.netem_off()
        xvfb.terminate()


if __name__ == "__main__":
    main()
