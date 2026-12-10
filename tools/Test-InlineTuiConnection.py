"""Real loopback connection option parity for the SDK-backed TUI host."""
import json
import queue
import socket
import subprocess
import threading
import tempfile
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
        hello = events.get(timeout=20)
        assert hello["type"] == "hello"
        ops = hello["operations"]
        assert len({op["id"] for op in ops}) == len(ops)
        assert len(ops) == 20
        paths = {op["path"]: op for op in ops}
        assert paths["reader connect"]["aliases"] == ["connect"]
        assert paths["reader connect"]["cancellable"]
        assert not paths["inventory start"]["cancellable"]
        assert paths["inventory start"]["requiresConnection"]
        advertised = {name for op in ops for name in [op["path"], *op["aliases"]]}
        assert advertised == set(hello["commands"]) == set(hello["hints"])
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
        command(2, f"reader connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
        status = command(3, "READER  STATUS", "ok")["data"]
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
        initial = command(8, "inventory get", "ok")["data"]
        assert initial["kind"] == "inventory_intent"
        changed = command(9, "inventory set --antennas 1 --session 1 --population 64", "ok")["data"]
        assert changed["pending"] and changed["intent"]["session"] == 1 and changed["applied"] is None
        assert command(10, "inventory validate", "ok")["data"]["isValid"]
        prepared = command(11, "inventory prepare", "ok")["data"]
        assert not prepared["pending"] and prepared["applied"]["session"] == 1
        assert command(12, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        command(13, "start", "ok")
        changed = command(14, "inventory set --session 2", "ok")["data"]
        assert changed["pending"] and changed["intent"]["session"] == 2 and changed["applied"]["session"] == 1
        command(15, "inventory set --session 4", "invalid_command")
        command(16, "inventory prepare", "failed")
        assert command(17, "status", "ok")["data"]["reader"]["operationState"] == "Inventorying"
        state = command(18, "inventory status --refresh", "ok")["data"]
        assert state["kind"] == "inventory_status" and state["pending"]
        assert state["status"]["operationState"] == "Inventorying"
        assert state["sessionState"] == "Running" and state["intent"]["session"] == 2, state
        assert state["applied"]["session"] == 1
        reports = command(19, "inventory reports", "ok")["data"]
        assert reports["kind"] == "inventory_reports" and reports["total"] == len(reports["reports"]) == 0
        command(20, "inventory restart --unexpected", "invalid_command")
        command(21, "inventory restart", "ok")
        restarted = command(22, "inventory status --refresh", "ok")["data"]
        assert not restarted["pending"] and restarted["applied"]["session"] == 2
        assert restarted["status"]["operationState"] == "Inventorying"
        command(23, "inventory restart", "ok")
        assert command(24, "inventory status", "ok")["data"]["status"]["operationState"] == "Inventorying"
        # Restore pending state for the existing stop/reconnect checks.
        command(25, "inventory set --session 1", "ok")
        command(26, "inventory set --session 2", "ok")
        command(27, "stop", "ok")
        command(28, "reconnect", "failed")
        command(29, "start", "ok")
        deployed = command(30, "inventory get", "ok")["data"]
        assert not deployed["pending"] and deployed["applied"]["session"] == 2
        command(31, "stop", "ok")
        command(32, "start", "ok")
        command(33, "stop", "ok")
        reset = command(34, "inventory reset", "ok")["data"]
        assert reset["pending"] and reset["intent"] == initial["intent"] and reset["applied"]["session"] == 2
        command(35, "inventory clear", "invalid_command")
        assert command(36, "inventory get", "ok")["data"]["applied"]["session"] == 2
        cleared = command(37, "inventory clear --yes", "ok")["data"]
        assert cleared["pending"] and cleared["intent"] == reset["intent"] and cleared["applied"] is None
        command(38, "start", "ok")
        assert command(39, "inventory get", "ok")["data"]["applied"] == reset["intent"]
        command(40, "stop", "ok")
        command(41, "start", "ok")
        command(42, "reconnect", "failed")
        command(43, connect.replace("--vendor none", "--vendor auto"), "failed")
        active = command(44, "status", "ok")["data"]["reader"]
        assert active["connectionId"] == fresh["connectionId"] and active["operationState"] == "Inventorying"
        command(45, "stop", "ok")
        command(46, connect.replace("--vendor none", "--vendor auto"), "ok")
        switched = command(47, "status", "ok")["data"]["reader"]
        assert switched["connectionId"] != fresh["connectionId"] and switched["operationState"] == "Idle"
        command(48, "reader disconnect", "ok")
        status = command(49, "status", "ok")["data"]
        assert not status["connected"] and status["reader"] is None
        command(50, "reader reconnect", "ok")
        assert command(51, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        command(52, "reader status unexpected", "invalid_command")
        command(53, "inventory start --unexpected", "invalid_command")
        command(54, "reader", "invalid_command")
        caps = command(55, "caps", "ok")["data"]
        assert caps["kind"] == "capabilities"
        snapshot = caps["capabilities"]
        assert snapshot["maxNumberOfAntennas"] > 0
        assert isinstance(snapshot["txPowers"], list)
        assert isinstance(snapshot["rxSensitivities"], list)
        assert isinstance(snapshot["rfModes"], list)
        assert isinstance(snapshot["resourceLimits"], dict)
        assert command(56, "reader capabilities", "ok")["data"]["capabilities"] == snapshot
        command(57, "reader capabilities unexpected", "invalid_command")
        command(58, "inventory prepare", "failed")
        command(59, "disconnect", "ok")
        command(60, "caps", "failed")
        command(61, "inventory get", "failed")
        command(62, "reconnect", "ok")
        assert not command(63, "inventory get", "ok")["data"]["pending"]
        with tempfile.TemporaryDirectory(prefix="llrp intent ") as directory:
            path = Path(directory) / "inventory intent.json"
            saved = command(64, f'inventory save "{path}"', "ok")["data"]
            assert path.is_file() and not saved["pending"]
            command(65, "inventory set --session 2", "ok")
            loaded = command(66, f'inventory load "{path}"', "ok")["data"]
            assert loaded["pending"] and loaded["intent"] == saved["intent"] and loaded["applied"] is None
            command(67, "inventory load", "invalid_command")
        # Explicit restart must never adopt resources left by an earlier connection.
        command(68, "inventory restart", "failed")
        foreign = command(69, "inventory status --refresh", "ok")["data"]
        assert foreign["kind"] == "inventory_status"
        assert foreign["status"]["observedState"] == "Synchronized"
        assert foreign["status"]["hasForeignResources"] is True
        assert foreign["status"]["appliedRoSpecId"] is None
        command(70, "inventory status --unexpected", "invalid_command")
        command(71, "exit", "ok")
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
