"""Exercise the complete inventory projection on a disposable loopback reader."""
import json, os, queue, socket, subprocess, tempfile, threading, time
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
VIRTUAL=ROOT/"src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"
HOST=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
def run(tmp,port):
    host=subprocess.Popen(["dotnet",str(HOST),"--sdk"],cwd=tmp,stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8")
    events=queue.Queue()
    def collect():
        for line in host.stdout:
            events.put(json.loads(line))
    threading.Thread(target=collect,daemon=True).start()
    try:
        assert events.get(timeout=15)["type"]=="hello"
        def send(**fields):
            host.stdin.write(json.dumps(fields)+"\n")
            host.stdin.flush()
        def command(i,cmd):
            send(id=i,command=cmd)
            while True:
                e=events.get(timeout=10)
                if e["type"]=="result":
                    assert e["id"]==i and e["code"]=="ok",e
                    return
        def cut(epoch,after):
            send(view="tags",epoch=epoch,after=after)
            rows={}
            version=None
            while True:
                e=events.get(timeout=10)
                if e["type"]!="tag_view":
                    continue
                assert e["offset"]==len(rows) and len(e["rows"])<=48
                current=(e["epoch"],e["revision"],e["totalTracked"])
                assert version in (None,current)
                version=current
                for row in e["rows"]:
                    assert row["epc"] not in rows
                    rows[row["epc"]]=row
                if e["last"]:
                    return (*version,rows)
        command(1,f"reader connect 127.0.0.1 {port}")
        command(2,"inventory start")
        deadline=time.monotonic()+15
        while True:
            e=events.get(timeout=max(0,deadline-time.monotonic()))
            if e["type"]=="inventory" and e["unique"]>48:
                assert len(e["tags"])==32
                break
        epoch,rev,n,rows=cut(e["epoch"],0)
        assert len(rows)==n>48
        time.sleep(.45)
        command(3,"inventory stop")
        _,end,count,delta=cut(epoch,rev)
        rows.update(delta)
        assert end>rev and len(rows)==count
        assert cut(epoch,0)==(epoch,end,count,rows)
        assert cut(epoch,end)==(epoch,end,count,{})
        command(4,"reader disconnect")
        new,_,n,remaining=cut(epoch,end)
        assert new!=epoch and not n and not remaining
        print("PASS tracked",count,"changed",len(delta),"stopped and cleared")
    finally:
        host.kill()
        host.wait()

if __name__=="__main__":
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    with tempfile.TemporaryDirectory() as tmp:
        source=Path(tmp)/"fixture.json"
        source.write_text(json.dumps(dict(schemaVersion=1,id="stress",tags=[
            dict(epc=f"{i:024d}",tid=f"E2003412{i:016d}",peakRssi=-43,antennaId=1,channelIndex=1,userMemory=[0]*4)
            for i in range(1,1025)])))
        device=subprocess.Popen(["dotnet",str(VIRTUAL),"run","--listen","127.0.0.1","--port",str(port),"--data-source",str(source),"--max-tags-per-round","64","--interval-ms","100","--count","0"],cwd=tmp,stdout=subprocess.PIPE,text=True,encoding="utf8")
        try:
            if not any("listening on" in line and str(port) in line for line in device.stdout):
                raise RuntimeError("virtual reader unavailable")
            def drain():
                for _ in device.stdout:
                    pass
            threading.Thread(target=drain,daemon=True).start()
            run(Path(tmp),port)
        finally:
            device.kill()
            device.wait()
