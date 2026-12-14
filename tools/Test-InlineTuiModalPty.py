from pathlib import Path
import os,threading,time
from winpty import PtyProcess
from inline_tui_test_screen import expect_sim_status, expect_ready, shown_since
ROOT=Path(__file__).resolve().parents[1]
os.environ["LLRP_TUI_THEME_FILE"]=""
os.environ["LLRP_TUI_THEME"]="groknight"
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
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2600:]))
try:
    expect_ready(transcript,"SIM inventory idle")
    pty.write("status\r")
    expect("SIMULATED host | Reader status")
    expect_sim_status(transcript,"stopped",False)
    pty.write("st")
    time.sleep(.15)
    pty.write("\x1b")
    time.sleep(.15)
    pty.write("\x12")
    time.sleep(.25)
    pty.write("\x18")
    expect("Keyboard shortcuts")
    pty.write("\x1b")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("\x10")
    expect("Command palette",after=checkpoint)
    # Narrow viewport cannot show the picker. Enter must not choose a hidden row.
    pty.setwinsize(8,20)
    time.sleep(.6)
    pty.write("\r")
    time.sleep(.25)
    pty.setwinsize(32,120)
    time.sleep(.6)
    pty.write("\x1b")
    time.sleep(.25)
    checkpoint=len(transcript())
    pty.write("atus\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    print("PASS: history/help/hidden picker transitions preserved draft",flush=True)
    pty.write("/keys\r")
    expect("Keyboard shortcuts")
    pty.write("\x1b")
    time.sleep(.2)
    checkpoint=len(transcript())
    pty.write("\x10")
    expect("Command palette",after=checkpoint)
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("status\r")
    expect("SIMULATED host | Reader status",after=checkpoint)
    expect_sim_status(transcript,"stopped",False)
    pty.write("exit\r")
    expect("LLRP console exited.")
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: exclusive focus; native scrollback retained",flush=True)
finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
