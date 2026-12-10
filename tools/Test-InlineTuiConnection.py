"""Real loopback connection option parity for the SDK-backed TUI host."""
import json
import queue
import socket
import subprocess
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HOST = ROOT / "src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
VIRTUAL = ROOT / "src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"

def exercise(version):
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        port = s.getsockname()[1]
    device = subprocess.Popen(["dotnet", str(VIRTUAL), "run", "--listen", "127.0.0.1",
                               "--port", str(port), "--llrp", version, "--count", "0"],
                              cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, encoding="utf-8", errors="replace")
    p = None
    try:
        lines = queue.Queue()
        def read_device():
            for line in device.stdout:
                lines.put(line)
            lines.put(None)
        threading.Thread(target=read_device, daemon=True).start()
        while True:
            line = lines.get(timeout=20)
            assert line is not None, "Virtual reader exited"
            if "listening on" in line and str(port) in line:
                break
        p = subprocess.Popen(["dotnet", str(HOST), "--sdk"], cwd=ROOT,
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                             text=True, encoding="utf-8")
        events = queue.Queue()
        def read_host():
            for line in p.stdout:
                events.put(json.loads(line))
            events.put(None)
        threading.Thread(target=read_host, daemon=True).start()
        assert events.get(timeout=20)["type"] == "hello"
        def command(id, text, code):
            p.stdin.write(json.dumps({"id": id, "command": text}) + "\n")
            p.stdin.flush()
            while True:
                event = events.get(timeout=20)
                assert event is not None
                if event["type"] == "result":
                    assert event["id"] == id and event["code"] == code, event
                    return event
        command(1, f"connect 127.0.0.1 {port} --vendor none --vendor auto", "invalid_command")
        command(2, f"connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
        status = command(3, "status", "ok")["data"]
        assert status["connected"]
        reader = status["reader"]
        assert reader["negotiatedVersion"] == {"1.0.1": "Version101", "1.1": "Version11", "2.0": "Version20"}[version]
        assert reader["connectionState"] == "Ready"
        assert reader["operationState"] == status["inventory"] == "Idle"
        assert reader["host"] == "127.0.0.1" and reader["port"] == port
        assert reader["activeExtensions"] == []
        assert reader["connectionId"]
        connect = f"connect 127.0.0.1 {port} --llrp {version} --vendor none"
        first_id = reader["connectionId"]
        command(4, connect, "ok")
        assert command(5, "status", "ok")["data"]["reader"]["connectionId"] == first_id
        command(6, "reconnect", "ok")
        fresh = command(7, "status", "ok")["data"]["reader"]
        assert fresh["connectionId"] != first_id and fresh["operationState"] == "Idle"
        command(8, "inventory start", "ok")
        command(9, "reconnect", "failed")
        command(10, connect.replace("--vendor none", "--vendor auto"), "failed")
        active = command(11, "status", "ok")["data"]["reader"]
        assert active["connectionId"] == fresh["connectionId"] and active["operationState"] == "Inventorying"
        command(12, "inventory stop", "ok")
        command(13, connect.replace("--vendor none", "--vendor auto"), "ok")
        switched = command(14, "status", "ok")["data"]["reader"]
        assert switched["connectionId"] != fresh["connectionId"] and switched["operationState"] == "Idle"
        command(15, "disconnect", "ok")
        status = command(16, "status", "ok")["data"]
        assert not status["connected"] and status["reader"] is None
        command(17, "reconnect", "ok")
        assert command(18, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        command(19, "exit", "ok")
        p.stdin.close()
        assert p.wait(timeout=20) == 0
        print(f"PASS: {version} connection options, status and disconnect", flush=True)
    finally:
        for process in (p, device):
            if process is not None:
                if process.poll() is None:
                    process.kill()
                process.wait(timeout=10)
                for stream in (process.stdin, process.stdout, process.stderr):
                    if stream and not stream.closed:
                        stream.close()

if __name__ == "__main__":
    for version in ("1.0.1", "1.1", "2.0"):
        exercise(version)
