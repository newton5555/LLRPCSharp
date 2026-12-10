"""ConPTY acceptance of Grok-style task cancellation, using only a stalled loopback reader."""
from pathlib import Path
import socket
import threading
import time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready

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
    listener.settimeout(10)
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
            if needle in transcript()[after:]:
                print("PASS:", needle, flush=True)
                return
            time.sleep(0.025)
        raise AssertionError("Missing "+repr(needle)+"; tail="+repr(transcript()[-3000:]))
    try:
        expect_ready(transcript,"SDK inventory idle")
        pty.write(f"connect 127.0.0.1 {port}\r")
        assert accepted.wait(3), "Loopback socket was not connected"
        expect("[stop]")
        pty.write("status\r")
        expect("1 queued")
        pty.write("/queue\r")
        expect("Queued commands (1)")
        pty.write("x")
        # The queue must be empty before cancellation, and never dispatch status.
        expect("No queued commands")
        pty.write("\t")
        time.sleep(.15)
        pty.write("\x03")
        expect("SDK operation cancelled or timed out",timeout=4)
        assert "SDK disconnected" not in transcript(), "Deleted command ran"
        checkpoint = len(transcript())
        pty.write("status\r")
        expect("SDK disconnected", after=checkpoint)
        pty.write("/keys\r")
        expect("Keyboard shortcuts")
        pty.write("\x1b")
        time.sleep(.15)
        pty.write("exit\r")
        expect("SDK session closed")
        expect("LLRP prototype exited.")
        print("PASS: cancelled connection leaves host usable; no queued command was executed", flush=True)
    finally:
        closed.set()
        pty.close(force=True)
