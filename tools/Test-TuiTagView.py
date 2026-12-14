"""Exercise the complete inventory projection on a disposable loopback reader."""
import argparse, json, queue, socket, subprocess, tempfile, threading, time
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
VIRTUAL=ROOT/"src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"
HOST=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
def run(tmp,port,version,capacity=False):
    program=[str(ROOT/"artifacts/llrp-tui/win-x64/host/LlrpCli.Host.exe")] if capacity else ["dotnet",str(HOST)]
    host=subprocess.Popen([*program,"--sdk"],cwd=tmp,stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8")
    events=queue.Queue()
    def collect():
        for line in host.stdout:
            events.put(json.loads(line))
    threading.Thread(target=collect,daemon=True).start()
    try:
        assert events.get(timeout=15)["wireCapture"]
        def capture(action):
            send(view="capture",action=action)
            while True:
                e=events.get(timeout=10)
                if e["type"]=="capture":
                    assert e["action"]==action and len(e["frames"])<=16
                    for f in e["frames"]:
                        raw=bytes.fromhex(f["hex"])
                        assert len(raw)==min(4096,f["length"])
                        assert int.from_bytes(raw[6:10],"big")==f["id"]
                        assert int.from_bytes(raw[2:6],"big")==f["length"]==f["declared"]
                        assert f["messageType"]==int.from_bytes(raw[:2],"big")&1023
                    return e
        def drain():
            frames=[]
            for _ in range(100):
                e=capture("poll")
                frames.extend(e["frames"])
                if not e["pending"]:
                    return frames
            raise AssertionError("Backlog did not drain")
        def stop_and_drain():
            # Stop disables new observations under the same lock that snapshots
            # pending. Consume exactly that backlog before checking for new frames.
            stop=capture("stop")
            assert not stop["active"]
            retained=drain()
            assert len(retained)==stop["pending"], (len(retained),stop["pending"])
            sequences=[f["sequence"] for f in stop["frames"]+retained]
            assert sequences==sorted(set(sequences))
            print(version,"capture stopped, retained",len(retained),flush=True)
            return len(retained)
        def send(**fields):
            host.stdin.write(json.dumps(fields)+"\n")
            host.stdin.flush()
        def decode(hex_text,expected="decoded"):
            send(view="decode",hex=hex_text)
            while True:
                e=events.get(timeout=10)
                if e["type"]=="decoded_view":
                    assert e["hex"]==hex_text and len(e["fields"])<=128
                    assert e["status"]==expected,e["status"]
                    return e["fields"]
        request_id=0
        def command(cmd):
            nonlocal request_id
            request_id+=1
            send(id=request_id,command=cmd)
            while True:
                e=events.get(timeout=10)
                if e["type"]=="result":
                    assert e["id"]==request_id and e["code"]=="ok",e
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
        assert not capture("poll")["active"]
        assert capture("start")["active"]
        command(f"reader connect 127.0.0.1 {port} --llrp {version}")
        frames=drain()
        assert any(f["direction"]=="RX" for f in frames)
        # Verify correlation before inventory traffic can evict the request.
        # An asynchronous report may reuse an ID and is not a response.
        assert any(a["direction"]=="TX" and b["direction"]=="RX" and a["id"]==b["id"]
                   and (a["session"],a["stream"])==(b["session"],b["stream"])
                   and a["sequence"]<b["sequence"] and a["messageType"]==1 and b["messageType"]==11
                   for a in frames for b in frames), [(f["direction"],f["messageType"],f["id"]) for f in frames]
        first=next(f for f in frames if f["direction"]=="RX" and f["messageType"]==63)
        assert decode(first["hex"])
        assert not decode("00000000000000000000","invalid_header")
        # Complete 1.0.1 header, GET_READER_CAPABILITIES missing RequestedData.
        assert not decode("04010000000A0000002A","body_unavailable")
        old=frames[-1]["session"]
        print(version,"handshake",len(frames),flush=True)
        if not capacity:
            # Force more than one 16-frame batch without relying on inventory rate.
            for _ in range(12):
                command("rospec list")
            assert stop_and_drain()>0
            assert not drain()
            assert capture("start")["active"]
        command("inventory start")
        deadline=time.monotonic()+15
        while True:
            e=events.get(timeout=max(0,deadline-time.monotonic()))
            if e["type"]=="inventory" and e["unique"]>48:
                assert len(e["tags"])==32
                break
        epoch,rev,n,rows=cut(e["epoch"],0)
        assert len(rows)==n>48
        frames=drain()
        report=next(f for f in frames if f["messageType"]==61 and f["direction"]=="RX")
        if report["length"]<=4096:
            fields=decode(report["hex"])
            assert any("TagReportData" in f["path"] for f in fields),[f["path"] for f in fields[:10]]
        else:
            assert capacity and not decode(report["hex"],"invalid_header"), "A truncated frame must not decode"
        stop_and_drain()
        time.sleep(.24)
        assert not drain()
        assert capture("start")["active"]
        if capacity:
            # Cross the tracking boundary with the public inventory command still running.
            checkpoint=0
            deadline=time.monotonic()+120
            while True:
                event=events.get(timeout=max(0,deadline-time.monotonic()))
                if event["type"]!="inventory":
                    continue
                assert event["unique"]<=10000 and len(event["tags"])<=32
                if event["unique"]>=checkpoint:
                    print(version,"progress",event["unique"],"dropped",event["dropped"],flush=True)
                    checkpoint=event["unique"]+1500
                if event["unique"]==10000 and event["untracked"]>0:
                    print(version,"tracked",event["unique"],"untracked reads",event["untracked"],
                          "dropped",event["dropped"],flush=True)
                    assert event["dropped"]==0
                    break
        else:
            time.sleep(.45)
        command("inventory stop")
        _,end,count,delta=cut(epoch,rev)
        rows.update(delta)
        assert end>rev and len(rows)==count
        if capacity:
            assert count==10000 and set(rows).issubset({f"{i:024d}" for i in range(1,10033)})
        assert cut(epoch,0)==(epoch,end,count,rows)
        assert cut(epoch,end)==(epoch,end,count,{})
        stopped=drain()
        assert any(f["direction"]=="TX" for f in stopped)
        assert any(f.get("name") for f in stopped)
        command("reader reconnect")
        assert max(f["session"] for f in drain())>old
        assert not capture("clear")["frames"]
        command("reader disconnect")
        new,_,n,remaining=cut(epoch,end)
        assert new!=epoch and not n and not remaining
        print("PASS tracked",count,"changed",len(delta),"stopped and cleared")
    finally:
        host.kill()
        host.wait()

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--capacity",action="store_true",help="Use the published Host and 10,032 loopback EPCs")
    args=parser.parse_args()
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    for version in ("1.0.1","1.1","2.0"):
        with tempfile.TemporaryDirectory() as tmp:
            source=Path(tmp)/"fixture.json"
            source.write_text(json.dumps(dict(schemaVersion=1,id="stress",tags=[
                dict(epc=f"{i:024d}",tid=f"E2003412{i:016d}",peakRssi=-43,antennaId=1,channelIndex=1,userMemory=[0]*4)
                for i in range(1,10033 if args.capacity else 1025)])))
            device=subprocess.Popen(["dotnet",str(VIRTUAL),"run","--llrp",version,"--listen","127.0.0.1","--port",str(port),"--data-source",str(source),"--max-tags-per-round","512" if args.capacity else "64","--interval-ms","100","--count","0"],cwd=tmp,stdout=subprocess.PIPE,text=True,encoding="utf8")
            try:
                if not any("listening on" in line and str(port) in line for line in device.stdout):
                    raise RuntimeError("virtual reader unavailable")
                def drain():
                    for _ in device.stdout:
                        pass
                threading.Thread(target=drain,daemon=True).start()
                run(Path(tmp),port,version,args.capacity)
            finally:
                device.kill()
                device.wait()
