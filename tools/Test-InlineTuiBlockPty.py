"""ConPTY navigation tests for the inline Grok search adapter."""
from pathlib import Path
import threading,time,os
from winpty import PtyProcess
from inline_tui_test_screen import expect_sim_status, expect_ready, shown_since
ROOT=Path(__file__).resolve().parents[1]
os.environ["LLRP_TUI_NO_SYSTEM_CLIPBOARD"]="1"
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
    checkpoint=len(transcript())
    pty.write("\r")
    expect("Block viewer",after=checkpoint)
    # The original native block must still be available behind the hex projection.
    expect("END FRAME DETAIL",after=checkpoint)
    pty.write("g")
    time.sleep(.2)
    # The suite sets LLRP_TUI_NO_SYSTEM_CLIPBOARD=1 before spawn.
    pty.write("vj")
    time.sleep(.15)
    pty.write("y")
    expect("Copied internally",after=checkpoint)
    pty.write("w")
    time.sleep(.15)
    pty.write("w")
    time.sleep(.15)
    pty.write("/")
    time.sleep(.15)
    pty.write("KEEPALIVE")
    time.sleep(.3)
    pty.write("\r")
    pty.write("\x1b")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("q")
    expect("scrollback (snapshot)",after=checkpoint)
    pty.write("\t")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("status\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    pty.write("exit\r")
    expect("LLRP console exited.")
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: viewer closes without modifying native scrollback or dispatching keys",flush=True)
finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
