"""Temporary live monitor from SIM inventory, no physical reader."""
from pathlib import Path
import os,threading,time
from winpty import PtyProcess
from inline_tui_test_screen import visible_text, expect_ready, shown, shown_since
ROOT=Path(__file__).resolve().parents[1]
ARGS=[str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")]
def run(disabled):
    env=os.environ.copy()
    env["LLRP_TUI_NO_SYSTEM_CLIPBOARD"]="1"
    for k in ("LLRP_TUI_NO_ALT_SCREEN","LLRP_TUI_NO_MOUSE","LLRP_TUI_ASCII"):
        env.pop(k,None)
    if disabled:env.update(LLRP_TUI_NO_ALT_SCREEN="1",LLRP_TUI_NO_MOUSE="1",LLRP_TUI_ASCII="1")
    pty=PtyProcess.spawn(ARGS,cwd=str(ROOT),dimensions=(32,120),env=env)
    chunks=[];lock=threading.Lock()
    def drain():
        try:
            while True:
                d=pty.read(4096)
                if not d:break
                with lock:chunks.append(d)
        except (EOFError,OSError):pass
    threading.Thread(target=drain,daemon=True).start()
    def transcript():
        with lock:return "".join(chunks)
    def expect(needle,after=0,timeout=10):
        end=time.monotonic()+timeout
        while time.monotonic()<end:
            if shown_since(transcript(), needle, after):
                print("PASS:",needle,flush=True);return
            time.sleep(.05)
        raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-2400:]))
    def key(s):pty.write(s);time.sleep(.3)
    try:
        expect_ready(transcript,"SIM inventory idle")
        if not disabled:
            key("| Max antennas | 4 |\r")
            expect_ready(transcript,"Table row ignored")
        key("inventory start\r")
        expect("SIM inventory started")
        expect_ready(transcript,"EPCs tracked")
        key("st")
        key("\x1b")
        n=len(transcript())
        key("\x1b[15~")
        if disabled:
            expect_ready(transcript,"Dashboard unavailable")
        else:
            expect("Live sample",n)
            expect_ready(transcript,"sampled /")
            expect_ready(transcript,"300833B2DDD9014000000000")
            time.sleep(1.2)
            expect_ready(transcript,"Rate trend (")
            key("/")
            key("FFFF")
            key("\r")
            expect_ready(transcript,"No matching EPCs")
            key("/")
            key("\x15")
            key("\r")
            expect_ready(transcript,"300833B2DDD9014000000000")
            key("s")
            expect_ready(transcript,"sort RSSI")
            key("s")
            expect_ready(transcript,"sort EPC")
            key("\x1b[B")
            key("y")
            expect_ready(transcript,"System clipboard unavailable; EPC not copied")
            key("r")
            expect_ready(transcript,"Tag operations require connected SDK mode")
            # Input is exclusive: Enter cannot dispatch the parked draft.
            key("\r")
            expect_ready(transcript,"Tag details")
            key("\x1b")
            expect_ready(transcript,"Live sample")
            key("atus")
            assert not shown(transcript()[n:], "SIMULATED host | Reader status")
            pty.setwinsize(4,16)
            expect("Resize terminal")
            pty.setwinsize(32,120)
            time.sleep(.5)
            key("\x1b")
            expect_ready(transcript,"F2 dashboard")
        n=len(transcript())
        key("atus\r")
        expect("SIMULATED host; inventory=True; frames=False" if disabled else "SIMULATED host | Reader status",n)
        if not disabled:
            deadline=time.monotonic()+8
            while True:
                screen=visible_text(transcript(),32,120)
                if any('Inventory' in line and 'running' in line.lower() for line in screen.splitlines()) and any('Frame observation' in line and line.rstrip(' │|').endswith('Off') for line in screen.splitlines()):
                    break
                assert time.monotonic()<deadline,screen
                time.sleep(.05)
        key("inventory stop\r")
        expect("SIM inventory stopped")
        key("exit\r")
        expect("LLRP console exited.")
        data=transcript()
        assert "\x1b[3J" not in data
        enters=data.count("\x1b[?1049h");leaves=data.count("\x1b[?1049l")
        if disabled:assert enters==0
        elif enters:assert enters==leaves
        print("PASS: monitor "+("fallback" if disabled else "round trip")+" preserves draft and inventory",flush=True)
    finally:
        try:pty.close(force=True)
        except PermissionError:
            if pty.isalive():raise
if __name__=="__main__":
    run(False)
    run(True)
