"""ConPTY acceptance of Grok-style task cancellation, using only a stalled loopback reader."""
from pathlib import Path
import socket
import threading
import time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready, shown, shown_since, visible_text

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "src/LlrpCli.Tui/target/debug/llrp-tui.exe"
DLL = ROOT / "src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
chunks = []
lock = threading.Lock()
accepted = threading.Event()
closed = threading.Event()

with socket.socket() as listener:
    listener.bind(("127.0.0.1", 0))
    listener.listen()
    listener.settimeout(45)
    port = listener.getsockname()[1]
    def stalled_reader():
        try:
            conn, _ = listener.accept()
            with conn:
                conn.settimeout(0.2)
                accepted.set()
                while not closed.is_set():
                    try:
                        if not conn.recv(4096):
                            break
                    except TimeoutError:
                        pass
        except OSError:
            pass
    threading.Thread(target=stalled_reader, daemon=True).start()
    pty = PtyProcess.spawn([str(EXE), str(DLL), "--sdk"], cwd=str(ROOT), dimensions=(32, 120))
    def drain():
        try:
            while True:
                data = pty.read(4096)
                if not data:
                    break
                with lock:
                    chunks.append(data)
        except (EOFError, OSError):
            pass
    threading.Thread(target=drain, daemon=True).start()
    def transcript():
        with lock:
            return "".join(chunks)
    def expect(needle, after=0, timeout=8):
        until = time.monotonic() + timeout
        while time.monotonic() < until:
            if shown_since(transcript(), needle, after):
                print("PASS:", needle, flush=True)
                return
            time.sleep(0.025)
        raise AssertionError("Missing "+repr(needle)+"; tail="+repr(transcript()[-3000:]))
    def expect_visible(needle, timeout=2):
        until = time.monotonic() + timeout
        while time.monotonic() < until:
            if needle in visible_text(transcript()):
                print("PASS:", needle, flush=True)
                return
            time.sleep(.025)
        raise AssertionError("Missing visible text "+repr(needle)+"; screen="+repr(visible_text(transcript())))
    try:
        # Preserve cells between differential cursor writes.
        assert "Press Ctrl+C" in visible_text("\x1b[2;1Hscrollback\x1b[2;1HPres\x1b[2;5Hs Ctr\x1b[2;10Hl+C")
        expect_ready(transcript,"SDK inventory idle")
        pty.write(f"connect 127.0.0.1 {port}\r")
        assert accepted.wait(10), "Loopback socket was not connected"
        expect("[stop]")
        expect_visible("Run")
        pty.write("status\r")
        expect("Current operation still running; draft retained.")
        pty.write("\x1b")
        expect_visible("Press Ctrl+C to cancel", timeout=2)
        assert not shown(transcript(), "SDK operation cancelled"), "Esc cancelled the operation"
        pty.write("\x10")
        expect("Command palette")
        pty.write("\x03")
        expect("SDK operation cancelled or timed out",timeout=4)
        expect("Cancelled or timed out |",timeout=4)
        time.sleep(.3)
        assert not shown(transcript(), "SDK disconnected"), "Draft ran without explicit Enter"
        checkpoint = len(transcript())
        pty.write("\r")
        expect("SDK disconnected", after=checkpoint)
        pty.write("exit\r")
        expect("SDK session closed")
        expect("LLRP console exited.")
        print("PASS: cancelled connection preserves draft; explicit Enter executes it", flush=True)
    finally:
        closed.set()
        pty.close(force=True)
