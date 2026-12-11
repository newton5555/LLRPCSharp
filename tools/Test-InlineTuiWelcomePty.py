"""Startup welcome commands: local draft preparation only, no network access."""
from pathlib import Path
import os,threading,time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready, shown, visible_text
ROOT=Path(__file__).resolve().parents[1]
ARGS=[str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")]
def run(sdk):
    env=os.environ.copy()
    env["LLRP_TUI_NO_SYSTEM_CLIPBOARD"]="1"
    p=PtyProcess.spawn(ARGS+(["--sdk"] if sdk else []),cwd=str(ROOT),dimensions=(32,120),env=env)
    chunks=[];lock=threading.Lock()
    def drain():
        try:
            while True:
                d=p.read(4096)
                if not d:break
                with lock:chunks.append(d)
        except (EOFError,OSError):pass
    threading.Thread(target=drain,daemon=True).start()
    def transcript():
        with lock:return "".join(chunks)
    def key(s):p.write(s);time.sleep(.3)
    try:
        expect_ready(transcript,"SDK inventory idle" if sdk else "SIM inventory idle")
        expect_ready(transcript,"Reader discovery info")
        key("\x1b[18~")
        expect_ready(transcript,"Network reader discovery is not available")
        if sdk:
            key("\x1b[19~")
            expect_ready(transcript,"llrp --sim")
            key("\x1b[17~")
            expect_ready(transcript,"reader connect")
            assert not shown(transcript(), "SDK connected")
            key("\x03")
            key("status\r")
            expect_ready(transcript,"SDK disconnected")
        else:
            key("\x1b[19~")
            expect_ready(transcript,"inventory start")
            assert not shown(transcript(), "SIM inventory started")
            key("\r")
            expect_ready(transcript,"SIM inventory started")
            key("inventory stop\r")
            expect_ready(transcript,"SIM inventory stopped")
        key("exit\r")
        expect_ready(transcript,"LLRP console exited.")
        print("PASS: welcome local actions, "+("SDK" if sdk else "SIM"),flush=True)
    finally:
        try:p.close(force=True)
        except PermissionError:
            if p.isalive():raise
if __name__=="__main__":
    run(True)
    run(False)
