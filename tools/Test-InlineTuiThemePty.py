from pathlib import Path
import os,threading,time,tempfile
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready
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
        if needle in transcript()[after:]:
            print("PASS:",needle,flush=True);return
        time.sleep(.025)
    raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2400:]))
try:
    expect_ready(transcript,"SIM inventory idle")
    pty.write("/theme\r")
    expect("Theme picker")
    pty.write("\x1b[B")
    time.sleep(.2)
    pty.write("\x1b")
    time.sleep(.2)
    assert not preference.exists(),"Preview persisted before confirmation"
    checkpoint=len(transcript())
    pty.write("/t\r")
    expect("Theme picker",after=checkpoint)
    pty.write("grokday")
    time.sleep(.2)
    pty.write("\r")
    expect("Theme: grokday")
    assert preference.read_text().strip()=="grokday"
    print("PASS: preview cancelled without save; picker selection persisted",flush=True)
    for name in ["grokday","tokyonight","rosepine-moon","oscura-midnight","terminal","auto","groknight"]:
        checkpoint=len(transcript())
        pty.write("/theme "+name+"\r")
        expect("Theme: "+name,after=checkpoint)
    assert preference.read_text().strip()=="groknight"
    pty.write("/theme not-a-theme\r")
    expect("Unknown theme: not-a-theme")
    pty.write("status\r")
    expect("SIMULATED host; inventory=False; frames=False")
    pty.write("exit\r")
    expect("LLRP prototype exited.")
    assert "\x1b[3J" not in transcript() and "\x1b[?1049h" not in transcript()
    print("PASS: themes stay local; terminal history retained",flush=True)
    # Start a fresh process without an explicit theme override and verify active picker row.
    pty.close(force=True)
    os.environ.pop("LLRP_TUI_THEME",None)
    preference.write_text("grokday\n")
    chunks.clear()
    pty=PtyProcess.spawn([str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")],cwd=str(ROOT),dimensions=(32,120))
    threading.Thread(target=drain,daemon=True).start()
    expect_ready(transcript,"SIM inventory idle")
    pty.write("/theme\r")
    expect("Theme picker")
    pty.write("\r")
    expect("Theme: grokday")
    assert preference.read_text().strip()=="grokday"
    pty.write("exit\r")
    expect("LLRP prototype exited.")
    print("PASS: committed preference restored in fresh process",flush=True)
finally:
    try:pty.close(force=True)
    except PermissionError:
        if pty.isalive():raise
    config.cleanup()
