"""Explicit same-process alternate viewer, draft, inventory and fallback regression."""
from pathlib import Path
import os, threading, time
from winpty import PtyProcess
from inline_tui_test_screen import visible_text, expect_ready, shown_since

ROOT=Path(__file__).resolve().parents[1]
ARGS=[str(ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"),str(ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")]

def run(disabled):
    env=os.environ.copy()
    if disabled:
        env.update(LLRP_TUI_NO_ALT_SCREEN="1",LLRP_TUI_NO_MOUSE="1",LLRP_TUI_ASCII="1",LLRP_TUI_MOUSE="1")
    else:
        for name in ("LLRP_TUI_NO_ALT_SCREEN","LLRP_TUI_NO_MOUSE","LLRP_TUI_ASCII","LLRP_TUI_MOUSE"):
            env.pop(name,None)
    pty=PtyProcess.spawn(ARGS,cwd=str(ROOT),dimensions=(32,120),env=env)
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
    def expect(needle,after=0,timeout=10):
        end=time.monotonic()+timeout
        while time.monotonic()<end:
            if shown_since(transcript(), needle, after):
                print("PASS:",needle,flush=True);return
            time.sleep(.05)
        raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-3500:]))
    def key(text):
        pty.write(text)
        time.sleep(.28)
    try:
        expect_ready(transcript,"SIM inventory idle")
        key("inventory start\r")
        expect("SIM inventory started")
        expect_ready(transcript,"EPCs tracked")
        key("st")
        key("\x1b")
        key("\x06")
        expect("scrollback (snapshot)")
        key("\x1b")
        checkpoint=len(transcript())
        key("\r")
        expect("Block viewer",checkpoint)
        if not disabled: expect("F3 fullscreen",checkpoint)
        checkpoint=len(transcript())
        key("\x07")
        if disabled:
            expect("Fullscreen unavailable",checkpoint)
        else:
            expect("F3 inline",checkpoint)
            pty.setwinsize(4,16)
            expect("Resize terminal",checkpoint)
            pty.setwinsize(32,120)
            checkpoint=len(transcript())
            key("\x07")
            expect("F3 fullscreen",checkpoint)
            # Second round trip enters with the terminal F3 sequence, exits via Esc.
            checkpoint=len(transcript())
            key("\x1bOR")
            expect("F3 inline",checkpoint)
            key("/")
            key("tag")
            key("\x1b")
            checkpoint=len(transcript())
            key("\x1b")
            expect("scrollback (snapshot)",checkpoint)
            key("\x1b")
        if disabled:
            key("\x1b")
            key("\x1b")
        checkpoint=len(transcript())
        key("atus\r")
        expect("SIMULATED host; inventory=True; frames=False" if disabled else "SIMULATED host | Reader status",checkpoint)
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
        assert "\x1b[3J" not in data, "native scrollback purge"
        if disabled:
            assert "\x1b[?1049h" not in data
            for mode in ("1000","1002","1003","1006"):
                assert "\x1b[?"+mode+"h" not in data, "mouse capture enabled in keyboard-only mode"
        else:
            # Windows ConPTY may translate the console buffer switch; the
            # explicit viewer-mode transitions are mandatory in either case.
            enters=data.count("\x1b[?1049h")
            leaves=data.count("\x1b[?1049l")
            print("ALT_SCREEN_SEQUENCES",enters,leaves,flush=True)
            if enters: assert enters==leaves,(enters,leaves)
        print("PASS: draft and ongoing inventory preserved; "+("fallback" if disabled else "fullscreen round trips"),flush=True)
    finally:
        try:pty.close(force=True)
        except PermissionError:
            if pty.isalive():raise

if __name__=="__main__":
    run(False)
    run(True)
