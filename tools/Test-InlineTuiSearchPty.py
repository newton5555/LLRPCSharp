"""ConPTY navigation tests for the inline Grok search adapter."""
from pathlib import Path
import threading,time
from winpty import PtyProcess
from inline_tui_test_screen import expect_sim_status, expect_ready, shown_since
ROOT=Path(__file__).resolve().parents[1]
pty=PtyProcess.spawn([str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")],cwd=str(ROOT),dimensions=(32,120))
chunks=[]
lock=threading.Lock()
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
        time.sleep(.05)
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2500:]))
try:
    expect_ready(transcript,"SIM inventory idle")
    pty.write("frames\r")
    expect("Simulated payload")
    expect("0000  AA 55")
    expect("0048  AA 55")
    pty.write("\t")
    expect("scrollback (snapshot)")
    pty.write("\x06")
    time.sleep(.25)
    pty.write("KEEPALIVE")
    time.sleep(.5)
    # Search hit count is verified separately by the original async-state unit tests.
    pty.write("\r")
    pty.write("n")
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\t")
    checkpoint=len(transcript())
    pty.write("status\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    # /find is local, not a C# command. The current prompt draft survives a search initiated with Ctrl+F.
    pty.write("st")
    time.sleep(.2)
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\x06")
    time.sleep(.2)
    pty.write("FRAME")
    time.sleep(.25)
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\t")
    checkpoint=len(transcript())
    pty.write("atus\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    pty.write("/find KEEPALIVE\r")
    expect("scrollback (snapshot)",after=checkpoint)
    time.sleep(.25)
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\t")
    checkpoint=len(transcript())
    pty.write("exit\r")
    expect("LLRP console exited.",after=checkpoint)
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: native scrollback retained",flush=True)
finally:
    pty.close(force=True)
