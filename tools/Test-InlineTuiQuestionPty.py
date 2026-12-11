"""Question F4 integration, offline protocol only; no hardware access."""
from pathlib import Path
import os,threading,time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready, shown, shown_since
ROOT=Path(__file__).resolve().parents[1]
env=os.environ.copy()
env.update(LLRP_TUI_THEME_FILE="",LLRP_TUI_THEME="groknight")
pty=PtyProcess.spawn([str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"),"--sdk"],cwd=str(ROOT),dimensions=(32,120),env=env)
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
def expect(needle,after=0,timeout=12):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        if shown_since(transcript(), needle, after):
            print("PASS:",needle,flush=True);return
        time.sleep(.05)
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2500:]))
def key(s):
    pty.write(s)
    time.sleep(.35)
try:
    expect_ready(transcript,"SDK inventory idle")
    key("protocol encode get-rospecs --message-id ")
    key("\x1bOS")
    expect("Parameter question - draft only")
    key("99")
    key("\x1b")
    assert not shown(transcript(), "Exact roundtrip: yes")
    checkpoint=len(transcript())
    key("\x1bOS")
    expect("Parameter question - draft only",after=checkpoint)
    key("42")
    pty.setwinsize(8,20)
    time.sleep(.6)
    key("\r")
    assert not shown(transcript(), "Exact roundtrip: yes")
    pty.setwinsize(32,120)
    time.sleep(.6)
    key("\r")
    assert not shown(transcript(), "Exact roundtrip: yes")
    expect_ready(transcript,"protocol encode get-rospecs --message-id 42")
    key("\r")
    expect("Exact roundtrip: yes")
    expect("ID 42")
    checkpoint=len(transcript())
    key("\t")
    expect("scrollback (snapshot)",after=checkpoint)
    checkpoint=len(transcript())
    key("\r")
    expect("Block viewer | r reflow",after=checkpoint)
    pty.setwinsize(32,60)
    time.sleep(.6)
    checkpoint=len(transcript())
    key("r")
    expect_ready(transcript,"reflowed (r original)")
    checkpoint=len(transcript())
    key("r")
    expect_ready(transcript,"Block viewer | r reflow")
    key("\x1b")
    key("\x1b")
    key("exit\r")
    expect("LLRP console exited.")
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: F4, cancellation, hidden answer blocked, draft-only insert, explicit submit",flush=True)
finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
