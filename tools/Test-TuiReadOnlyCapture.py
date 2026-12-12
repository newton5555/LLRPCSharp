"""Exercise the packaged Host's bounded observer using only reader queries."""
import argparse
import json
from pathlib import Path
import queue
import subprocess
import tempfile
import threading
import time

HOST = Path(__file__).resolve().parents[1] / "artifacts/llrp-tui/win-x64/host/LlrpCli.Host.exe"


def exercise(host, address, port):
    events = queue.Queue()

    def collect():
        for line in host.stdout:
            events.put(json.loads(line))
        events.put(None)

    threading.Thread(target=collect, daemon=True).start()
    assert events.get(timeout=15)["wireCapture"]

    def request(kind, **fields):
        host.stdin.write(json.dumps(fields) + "\n")
        host.stdin.flush()
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            event = events.get(timeout=max(0, deadline - time.monotonic()))
            if event is None:
                raise RuntimeError("Host exited before reply")
            if event["type"] == kind:
                return event
        raise TimeoutError(kind)

    def capture(action):
        result = request("capture", view="capture", action=action)
        assert result["action"] == action and len(result["frames"]) <= 16
        return result

    def command(number, text):
        result = request("result", id=number, command=text)
        if result["id"] != number or result["code"] != "ok":
            raise RuntimeError(result["text"])
        return result

    def drain():
        frames = []
        for _ in range(12):
            batch = capture("poll")
            frames.extend(batch["frames"])
            if not batch["pending"]:
                return frames, batch
        raise AssertionError("Backlog did not drain")

    assert not capture("poll")["active"]
    version = command(1, f"reader connect {address} {port}")["protocolVersion"]
    try:
        assert capture("start")["active"]
        start = time.monotonic()
        # An intentionally stalled UI leaves more than 128 frames queued.
        for i in range(70):
            before = time.monotonic()
            command(i + 2, "rospec list")
            time.sleep(max(0, 1 - (time.monotonic() - before)))
        elapsed = time.monotonic() - start
        frames, batch = drain()
        assert 0 < len(frames) <= 128
        assert batch["evicted"] >= 12 and batch["dropped"] == 0
        pairs = []
        requests = {}
        for frame in frames:
            raw = bytes.fromhex(frame["hex"])
            assert len(raw) == min(4096, frame["length"])
            assert frame["length"] == int.from_bytes(raw[2:6], "big")
            assert frame["id"] == int.from_bytes(raw[6:10], "big")
            assert frame["messageType"] == int.from_bytes(raw[:2], "big") & 1023
            key = frame["session"], frame["stream"], frame["id"]
            if frame["direction"] == "TX" and frame["messageType"] == 26:
                requests[key] = frame["sequence"]
            if frame["direction"] == "RX" and frame["messageType"] == 36 and key in requests:
                assert requests.pop(key) < frame["sequence"]
                pairs.append(frame)
        assert pairs and not requests
        last = pairs[-1]
        if last["length"] <= 4096:
            decoded = request("decoded_view", view="decode", hex=last["hex"])
            assert decoded["hex"] == last["hex"] and 0 < len(decoded["fields"]) <= 128
        print(version, "seconds", round(elapsed, 2), "queries", 70, "retained", len(frames),
              "pairs", len(pairs), "evicted", batch["evicted"], "dropped", batch["dropped"],
              "last ID", last["id"], "bytes", last["length"], flush=True)
        assert not capture("stop")["active"]
        command(72, "rospec list")
        assert not drain()[0]
        cleared = capture("clear")
        assert not any(cleared[k] for k in ("frames", "pending", "evicted", "dropped"))
        print("PASS: stopped capture, verified no new frames and cleared counters")
    finally:
        command(73, "reader disconnect")
        command(74, "exit")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Run without Python optimization so all checks are active")
    import ipaddress
    parser = argparse.ArgumentParser()
    parser.add_argument("address", type=ipaddress.IPv4Address)
    parser.add_argument("--port", type=int, default=5084)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        with subprocess.Popen([str(HOST), "--sdk"], cwd=tmp, stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE, text=True, encoding="utf8") as proc:
            try:
                exercise(proc, args.address, args.port)
                assert proc.wait(timeout=10) == 0
            finally:
                if proc.poll() is None:
                    proc.kill()
