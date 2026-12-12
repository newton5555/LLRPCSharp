"""Windows ConPTY smoke test for the simulated LLRP inline TUI.

Requires pywinpty; no physical reader is contacted.
Run from any directory after building the default (Grok) frontend and Host.
"""
from pathlib import Path
import re
import threading
import time

from winpty import PtyProcess
from inline_tui_test_screen import expect_ready, shown_since, visible_text

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "src/LlrpCli.Tui/target/debug/llrp-tui.exe"
DLL = ROOT / "src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"

assert EXE.is_file(), EXE
assert DLL.is_file(), DLL

pty = PtyProcess.spawn([str(EXE), str(DLL)], cwd=str(ROOT), dimensions=(30, 100))
chunks = []
lock = threading.Lock()
ended = threading.Event()

def drain():
    try:
        while True:
            data = pty.read(4096)
            if not data:
                break
            with lock:
                chunks.append(data)
    except (EOFError, OSError):
        pass
    finally:
        ended.set()

def transcript():
    with lock:
        return "".join(chunks)

def expect(needle, timeout=8, after=0):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if shown_since(transcript(), needle, after):
            print("PASS:", needle, flush=True)
            return
        if ended.is_set():
            break
        time.sleep(0.05)
    raise AssertionError("Missing " + repr(needle) + "; tail=" + repr(transcript()[-1800:]))

def expect_status(frames, rows=30, cols=100, after=0):
    expect("SIMULATED host | Reader status", after=after)
    end=time.monotonic()+8
    while time.monotonic()<end:
        lines=visible_text(transcript(),rows,cols).replace("│"," ").replace("|"," ").splitlines()
        if any(re.fullmatch(r"\s*Inventory\s+running\s*",line,re.I) for line in lines) and any(re.fullmatch(r"\s*Frame observation\s+"+("On" if frames else "Off")+r"\s*",line) for line in lines):
            return
        time.sleep(.05)
    raise AssertionError("Missing typed inventory/frame status")

threading.Thread(target=drain, daemon=True).start()
try:
    expect("Grok fullscreen")
    expect_ready(transcript,"SIM inventory idle",30,100)
    pty.write("inventory start\r")
    expect("SIM inventory started")
    expect_ready(transcript,"EPCs tracked",30,100)
    assert "EPC (sample)" not in visible_text(transcript()), "Expected compact default"
    pty.write("\x1bOQ")
    expect_ready(transcript,"Overview",30,100)
    pty.write("\t")
    expect_ready(transcript,"Tags | live sample",30,100)
    expect("300833B2DDD9014000000000")
    expect("RSSI")
    pty.write("\x1b")
    time.sleep(.3)
    pty.write("monitor frames\r")
    expect("SIM frame stream enabled")
    pty.write("/diagnostics\r")
    expect_ready(transcript,"Diagnostics",30,100)
    expect_ready(transcript,"SIM RX KEEPALIVE",30,100)
    time.sleep(1.2)
    expect_ready(transcript,"Frame observation",30,100)
    assert "SIM RX KEEPALIVE" in visible_text(transcript(),30,100)
    expect_ready(transcript,"Source",30,100)
    pty.write("\r")
    expect_ready(transcript,"Retained line detail",30,100)
    pty.write("\x1b")
    expect_ready(transcript,"Source",30,100)
    pty.write("/missing-event\r")
    expect_ready(transcript,"No matching events",30,100)
    assert "SIM RX KEEPALIVE" not in visible_text(transcript(),30,100)
    pty.write("\x1b")
    expect_ready(transcript,"[Dashboard]",30,100)
    assert "SIM RX KEEPALIVE" not in visible_text(transcript(),30,100)
    # Leave a draft in the editor while the backend emits frame events.
    pty.write("sta")
    time.sleep(1.2)
    pty.write("\t\r")
    expect_status(True)
    # Dashboard can observe frame streaming independently; close restores prompt.
    pty.write("\x1bOQ")
    expect_ready(transcript,"Overview",30,100)
    pty.write("d")
    expect_ready(transcript,"Frame observation",30,100)
    pty.write("\x1b")
    time.sleep(.3)
    pty.write("\x1b")
    time.sleep(.3)
    checkpoint = len(transcript())
    pty.write("status\r")
    expect_status(True,after=checkpoint)
    pty.setwinsize(24, 70)
    time.sleep(0.2)
    pty.write("frames\r")
    expect("SIM FRAME DETAIL")
    expect("Message: KEEPALIVE")
    expect("END FRAME DETAIL")
    pty.write("diagnose\r")
    expect("SIM diagnostic started")
    # Ctrl+C cancels diagnostic first, leaving inventory and monitoring active.
    pty.write("\x03")
    expect("SIM diagnostic cancelled")
    checkpoint = len(transcript())
    pty.write("status\r")
    expect_status(True,24,70,after=checkpoint)
    # Ctrl+C with no draft or diagnostic closes only the frame monitor.
    pty.write("\x03")
    expect("SIM frame stream disabled")
    pty.write("status\r")
    expect_status(False,24,70)
    pty.write("inventory stop\r")
    expect("SIM inventory stopped")
    pty.write("exit\r")
    expect("SIM session closed")
    expect("LLRP console exited.")
    output = transcript()
    assert output.count("\x1b[?1049h")==output.count("\x1b[?1049l"), "alternate screen enter/leave"
    assert "\x1b[3J" not in output, "Unexpected clear-scrollback"
    print("PASS: no alternate screen or scrollback clear in emitted transcript", flush=True)
finally:
    pty.close(force=True)
