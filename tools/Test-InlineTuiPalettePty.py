"""ConPTY validation of welcome and command palette. No physical device."""
from pathlib import Path
import threading,time
from winpty import PtyProcess
from inline_tui_test_screen import expect_sim_status, expect_ready, shown, shown_since
ROOT=Path(__file__).resolve().parents[1]
pty=PtyProcess.spawn([str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")],cwd=str(ROOT),dimensions=(32,120))
chunks=[];lock=threading.Lock()
def drain():
    try:
        while True:
            data=pty.read(4096)
            if not data:break
            with lock:chunks.append(data)
    except (EOFError,OSError):pass
threading.Thread(target=drain,daemon=True).start()
def transcript():
    with lock:return "".join(chunks)
def expect(needle,after=0,timeout=8):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        if shown_since(transcript(), needle, after):
            print("PASS:",needle,flush=True);return
        time.sleep(.025)
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2000:]))
try:
    expect_ready(transcript,"LLRPCSharp V3")
    # Idle is emitted only after the Host hello and command catalog are received.
    expect_ready(transcript,"SIM inventory idle")
    pty.write("\x10")
    expect("Command palette")
    pty.write("status")
    time.sleep(.25)
    pty.write("\r")
    time.sleep(.3)
    assert not shown(transcript(), "SIMULATED host | Reader status") and not shown(transcript(), "SIMULATED host;"),"Palette dispatched without confirmation"
    print("PASS: selected device command not sent before confirmation",flush=True)
    checkpoint=len(transcript())
    pty.write("\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    pty.write("st")
    time.sleep(.2)
    pty.write("\x1b")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("\x10")
    expect("Command palette",after=checkpoint)
    pty.write("zzzzzzz")
    expect("No matching commands",after=checkpoint)
    pty.write("\r")
    time.sleep(.15)
    pty.write("\x1b")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("atus\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    pty.write("/commands\r")
    expect("Command palette",after=checkpoint)
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("exit\r")
    expect("LLRP console exited.")
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: native scrollback retained",flush=True)
finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
