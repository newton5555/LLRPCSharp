"""End-to-end SDK mode test, exclusively using a disposable loopback virtual reader."""
from pathlib import Path
import queue
import socket
import subprocess
import threading
import time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready

ROOT=Path(__file__).resolve().parents[1]
EXE=ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"
DLL=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
VIRTUAL=ROOT/"src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"
EPC="300833B2DDD901400000CAFE"
with socket.socket() as sock:
    sock.bind(("127.0.0.1",0))
    port=sock.getsockname()[1]

device=subprocess.Popen(["dotnet",str(VIRTUAL),"run","--listen","127.0.0.1","--port",str(port),"--tag",EPC,"--interval-ms","100","--count","0"], stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding="utf-8",errors="replace",cwd=ROOT)
lines=queue.Queue()
def device_output():
    for line in device.stdout:
        lines.put(line)
threading.Thread(target=device_output,daemon=True).start()
pty=None
chunks=[]
lock=threading.Lock()
def transcript():
    with lock:
        return "".join(chunks)
def drain():
    try:
        while True:
            data=pty.read(4096)
            if not data: break
            with lock: chunks.append(data)
    except (EOFError,OSError):
        pass
def expect(needle,timeout=15,after=0):
    deadline=time.monotonic()+timeout
    while time.monotonic()<deadline:
        if needle in transcript()[after:]:
            print("PASS:",needle,flush=True)
            return
        time.sleep(.05)
    raise AssertionError("Missing "+repr(needle)+"; tail="+repr(transcript()[-3000:]))
try:
    while True:
        line=lines.get(timeout=15)
        print("VIRTUAL:",line.strip(),flush=True)
        if "listening on" in line and str(port) in line:
            break
        if device.poll() is not None:
            raise RuntimeError("Virtual reader failed")
    pty=PtyProcess.spawn([str(EXE),str(DLL),"--sdk"],cwd=str(ROOT),dimensions=(32,120))
    threading.Thread(target=drain,daemon=True).start()
    expect("SDK, connect explicitly")
    expect_ready(transcript,"SDK inventory idle")
    pty.write("status\r")
    expect("SDK disconnected")
    pty.write("inventory start\r")
    expect("Connect a reader first.")
    # Enter accepts the incomplete candidate, but must not dispatch it.
    pty.write("c\r")
    time.sleep(.25)
    pty.write(f" 127.0.0.1 {port}\r")
    expect("SDK connected:")
    assert "Unknown SDK command" not in transcript(), "Incomplete candidate submitted"
    print("PASS: incomplete candidate accepted without dispatch",flush=True)
    pty.write("caps\r")
    expect("Reader capabilities")
    expect("Max antennas:")
    pty.write("inventory get\r")
    expect("Current intent:")
    pty.write("inventory set --session 1\r")
    expect("Inventory intent updated")
    expect("Pending changes: yes")
    pty.write("inventory prepare\r")
    expect("Inventory prepared")
    expect("Pending changes: no")
    pty.write("inventory start\r")
    expect("SDK inventory started")
    expect(EPC)
    expect("EPC (sample)")
    pty.write("status\r")
    expect("inventory=Inventorying")
    pty.write("inventory status --refresh\r")
    expect("Observation: Synchronized")
    expect("Local session: Running")
    pty.write("inventory reports\r")
    expect("Reader reports:")
    checkpoint=len(transcript())
    pty.write("inventory set --session 2\r")
    expect("Pending changes: yes",after=checkpoint)
    pty.write("inventory restart\r")
    expect("SDK inventory restarted")
    pty.write("inventory stop\r")
    expect("SDK inventory stopped")
    pty.write("status\r")
    expect("inventory=Idle")
    checkpoint=len(transcript())
    pty.write("disconnect\r")
    expect("SDK disconnected",after=checkpoint)
    pty.write("exit\r")
    expect("SDK session closed")
    expect("LLRP prototype exited.")
    assert "\x1b[?1049h" not in transcript()
    assert "\x1b[3J" not in transcript()
    print("PASS: no alternate screen or scrollback erase",flush=True)
finally:
    try:
        if pty is not None:
            try:
                pty.close(force=True)
            except PermissionError:
                # WinPTY can race an already exited process; do not suppress live-process errors.
                if pty.isalive():
                    raise
    finally:
        if device.poll() is None:
            device.terminate()
            try: device.wait(timeout=5)
            except subprocess.TimeoutExpired:
                device.kill()
                device.wait()