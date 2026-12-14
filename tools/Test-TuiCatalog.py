"""Exercise every SDK catalog path on disposable loopback hardware, then replay in Rust."""
import json, os, queue, socket, subprocess, tempfile, threading, time
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
VIRTUAL=ROOT/"src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"
HOST=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
EPC="E28011710000020D056E9BEE"
GET="041A0000000A0000002A"
COMMANDS="""help
reader connect 127.0.0.1 {port}
reader connect 127.0.0.1 {port}
inventory clear
reader reconnect
reader status
reader capabilities
inventory get
inventory set --session 2
inventory validate
inventory save inv.json
inventory reset
inventory load inv.json
configuration show
configuration get keepalive
configuration set keepalive 5000
configuration save config.json
configuration validate config.json
configuration apply config.json
gpi list
gpo list
gpo set 1 on
protocol encode get-rospecs --message-id 42
protocol inspect {get}
protocol decode {get}
protocol validate {get}
protocol tree {get}
protocol edit 04160000000E0000002A000002BC set message.ROSpecID 701
protocol request get-rospecs
protocol transact {get} --response-type 36
protocol send {get}
inventory prepare
inventory start
inventory status --refresh
inventory reports
tag targets
tag read {epc} --bank epc --word 2 --count 1 --timeout 3
tag read-tid {epc} --count 1 --timeout 3
tag write {epc} --bank user --word 0 --data CAFE
tag write-epc {epc} 300833B2DDD901400000ABCD
tag lock {epc} --target user --privilege lock
tag kill {epc} --kill-pwd 12345678
tag erase {epc} --bank user --word 0 --count 1
tag sequence {epc} --read epc:2:1 --timeout 3
tag review
inventory restart
inventory stop
inventory clear
plan compile
plan show
plan validate
plan tree
plan set rospec.Priority 2
plan edit set rospec.Priority 1
plan export plan.json
plan import plan.json --replace
plan start --retain
plan stop
plan release
plan clear
rospec draft new --id 710
accessspec draft new --id 711 --rospec 710 --count 1
rospec add --id 700 --yes
rospec list
rospec tree 700
rospec run 700
rospec stop 700
rospec disable 700
rospec enable 700
rospec start 700
rospec attach 700
rospec detach 700
accessspec add --id 701 --rospec 700 --count 1 --yes
accessspec list
accessspec tree 701
accessspec enable 701
accessspec disable 701
rospec stop 700
rospec disable 700
accessspec delete 701
rospec delete 700
resources review
resources delete-all
rospec add --id 710 --yes
accessspec draft edit replace accessspec.AccessCommand.AccessCommandOpSpecItems.0 hex:01560011000100000000C0000000011234
accessspec draft add
reader disconnect
exit"""

def run(tmp,port):
    host=subprocess.Popen(["dotnet",str(HOST),"--sdk"],cwd=tmp,stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8")
    events=queue.Queue()
    def collect():
        for line in host.stdout:
            events.put(json.loads(line))
    threading.Thread(target=collect,daemon=True).start()
    try:
        hello=events.get(timeout=15)
        (tmp/"hello.json").write_text(json.dumps(hello),encoding="utf8")
        paths={v["path"] for v in hello["operations"]}
        seen=set()
        failures=[]
        replay=tmp/"results.ndjson"
        with replay.open("w",encoding="utf8") as out:
            for i,cmd in enumerate(COMMANDS.format(port=port,get=GET,epc=EPC).splitlines(),1):
                path=max((p for p in paths if cmd==p or cmd.startswith(p+" ")),key=len)
                repeated=path in seen
                seen.add(path)
                host.stdin.write(json.dumps(dict(id=i,command=cmd))+"\n")
                host.stdin.flush()
                deadline=time.monotonic()+25
                while True:
                    event=events.get(timeout=max(0,deadline-time.monotonic()))
                    if event["type"]=="result":
                        break
                assert event["id"]==i
                if path in ("reader connect","reader reconnect"):
                    assert event.get("protocolVersion")=="Version101",event
                    assert event["messageId"]==path.replace(" ","."),event
                    assert "SDK connected:" in event["text"]
                    if path=="reader connect" and repeated:
                        assert "already connected" in event["text"]
                if path=="inventory clear" and "inventory start" not in seen:
                    assert event["messageId"]=="inventory.clear.empty",event
                    assert "Nothing removed" in event["text"]
                out.write(json.dumps(event)+"\n")
                data=event.get("data") or {}
                if cmd=="accessspec draft add":
                    assert data["kind"]=="embedded_access" and data["preview"]["risk"]=="Review"
                    resource=data["preview"]["resources"][0]
                    assert resource["id"]==711 and resource["target"]==710 and "C1G2Write" in resource["operations"]
                preview="review" if '"confirmation": "' in json.dumps(data) else "-"
                print(path,event["code"],data.get("kind","text"),preview,flush=True)
                if event["code"]!="ok":
                    failures.append((path,event["code"]))
                if cmd=="inventory start":
                    time.sleep(.6)
        assert paths==seen,paths-seen
        print("Catalog paths",len(seen),flush=True)
        replay_run=subprocess.run(["cargo","test","--offline","--manifest-path","src/LlrpCli.Tui/Cargo.toml","catalog_replay","--","--ignored","--nocapture"],
                       cwd=ROOT,env=dict(os.environ,LLRP_TUI_REPLAY=str(replay)),check=True,stdout=subprocess.PIPE,text=True)
        print(replay_run.stdout)
        assert "Replayed " in replay_run.stdout
        assert not failures,failures
    finally:
        host.kill()
        host.wait()

if __name__=="__main__":
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    with tempfile.TemporaryDirectory() as tmp:
        device=subprocess.Popen(["dotnet",str(VIRTUAL),"run","--listen","127.0.0.1","--port",str(port),"--data-source",str(ROOT/"src/LlrpDevice.Virtual/config/llrp/data-sources/default.json"),"--interval-ms","100","--count","0"],cwd=tmp,stdout=subprocess.PIPE,text=True,encoding="utf8")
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
