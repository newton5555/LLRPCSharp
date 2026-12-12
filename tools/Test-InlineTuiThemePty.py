from pathlib import Path
import os,threading,time,tempfile
from winpty import PtyProcess
from inline_tui_test_screen import visible_text, expect_ready, shown, shown_since
ROOT=Path(__file__).resolve().parents[1]
# Explicit test capability, independent of the remote host's terminal profile.
os.environ.pop("NO_COLOR",None)
os.environ.pop("LLRP_TUI_TERMINAL_THEME",None)
os.environ["LLRP_TUI_COLOR"]="truecolor"
os.environ["LLRP_TUI_THEME"]="groknight"
os.environ["LLRP_TUI_APPEARANCE"]="light"
config=tempfile.TemporaryDirectory(prefix="llrp-theme-")
preference=Path(config.name)/"theme.txt"
os.environ["LLRP_TUI_THEME_FILE"]=str(preference)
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
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2400:]))
try:
    expect_ready(transcript,"SIM inventory idle")
    preference.write_text("grokday\n")
    for command in ["/theme","/t","/theme terminal"]:
        checkpoint=len(transcript())
        pty.write(command+"\r")
        expect("Interactive theme switching removed",after=checkpoint)
        assert preference.read_text().strip()=="grokday"
    assert not shown(transcript(), "Theme picker")
    pty.write("status\r")
    expect("SIMULATED host | Reader status")
    deadline=time.monotonic()+8
    while True:
        screen=visible_text(transcript(),32,120)
        if any('Inventory' in line and 'stopped' in line.lower() for line in screen.splitlines()) and any('Frame observation' in line and line.rstrip(' │|').endswith('Off') for line in screen.splitlines()):
            break
        assert time.monotonic()<deadline,screen
        time.sleep(.05)
    pty.write("exit\r")
    expect("LLRP console exited.")
    data=transcript();assert "\x1b[3J" not in data and data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
    print("PASS: retired theme commands local, old preference untouched",flush=True)

finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
    config.cleanup()
