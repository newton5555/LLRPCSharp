"""Direct v2 NDJSON contract tests, no TUI or physical device required."""
import json
import queue
import subprocess
import threading
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
DLL=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"

def run(sdk):
    p=subprocess.Popen(["dotnet",str(DLL)]+(["--sdk"] if sdk else []),
                       cwd=ROOT,stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                       stderr=subprocess.PIPE,text=True,encoding="utf-8")
    events=queue.Queue()
    def read():
        for line in p.stdout:
            events.put(json.loads(line))
        events.put(None)
    t=threading.Thread(target=read,daemon=True);t.start()
    def send(obj):
        p.stdin.write(json.dumps(obj)+"\n");p.stdin.flush()
    def receive(kind,id=None,timeout=20):
        while True:
            event=events.get(timeout=timeout)
            assert event is not None,"Host closed early"
            if event["type"]==kind and (id is None or event.get("id")==id):
                return event
            assert event["type"] not in ("result","protocol_error"),event
    def result(id,code):
        event=receive("result",id)
        assert event["code"]==code,event
        return event
    try:
        h=receive("hello")
        assert h["protocol"]==2 and h["simulated"]==(not sdk)
        assert "status" in h["commands"]
        send({"id":1,"command":"status"})
        data=result(1,"ok")["data"]
        assert data["kind"]=="status" and data["simulated"]==(not sdk)
        assert data["connected"] is False and data["endpoint"]==""
        assert data["inventory"]==("Idle" if sdk else "stopped")
        print("PASS:", "SDK" if sdk else "SIM", "typed status and hello",flush=True)
        for malformed in [{"id":1,"command":"status"},{"id":0,"command":"status"},{"id":2,"command":"st\natus"},{"id":2,"command":"x"*16385},{"id":2,"command":"status","cancel":1}]:
            send(malformed)
            receive("protocol_error")
        send({"id":2,"command":"unknown"})
        invalid=result(2,"invalid_command")
        if not sdk:assert invalid["messageId"]=="sim.invalid"
        print("PASS: malformed and repeated IDs rejected; next valid request succeeds",flush=True)
        if sdk:
            send({"id":3,"command":"inventory start"})
            result(3,"failed")
        else:
            send({"id":3,"command":"diagnose"})
            assert receive("started",3)["cancellable"]
            send({"id":4,"command":"diagnose"})
            assert result(4,"busy")["messageId"]=="sim.diagnose.busy"
            send({"cancel":999})
            send({"cancel":3})
            assert result(3,"cancelled")["messageId"]=="sim.diagnose.cancelled"
            send({"id":5,"command":"status"})
            assert result(5,"ok")["data"]["inventory"]=="stopped"
            print("PASS: busy, mismatched cancel, matching cancel, continued session",flush=True)
        send({"id":6,"command":"exit"})
        result(6,"ok")
        p.stdin.close()
        assert p.wait(timeout=20)==0
        print("PASS: correlated exit and clean shutdown",flush=True)
    finally:
        if p.poll() is None:
            p.kill();p.wait(timeout=5)
        for stream in (p.stdin,p.stdout,p.stderr):
            if stream and not stream.closed:stream.close()

if __name__=="__main__":
    run(False)
    run(True)
