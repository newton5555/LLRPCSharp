"""End-to-end SDK mode test, exclusively using a disposable loopback virtual reader."""
from pathlib import Path
import queue, re
import socket
import subprocess
import threading
import time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready, shown, shown_since, visible_text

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
        if shown_since(transcript(), needle, after):
            print("PASS:",needle,flush=True)
            return
        time.sleep(.05)
    raise AssertionError("Missing "+repr(needle)+"; tail="+repr(transcript()[-3000:]))
def review(resize=False):
    # Never infer consent from raw output. Only the current painted page counts.
    expect_ready(transcript,"> Cancel")
    if resize:
        pty.setwinsize(20,74)
        time.sleep(.6)
        expect_ready(transcript,"Yes (review)",20,74)
        pty.write("\x1b[D")
        time.sleep(.25)
        screen=visible_text(transcript(),20,74)
        assert "> Cancel" in screen and "> Yes, continue" not in screen, screen
        pty.setwinsize(32,120)
        time.sleep(.6)
        expect_ready(transcript,"> Cancel")
    for _ in range(32):
        screen=visible_text(transcript())
        assert "Review required - not executed" in screen and "> Cancel" in screen, screen
        if "Yes, continue" in screen and "Yes (review)" not in screen:
            return
        assert "PgDn review" in screen, screen
        pty.write("\x1b[6~")
        time.sleep(.25)
    raise AssertionError("Incomplete visible review")
def expect_row(label,value,timeout=15):
    # Typed status is a Property/Value table; match the painted row, not a raw stream.
    pat=re.compile(r"\s*"+re.escape(label)+r"\s+"+re.escape(value)+r"\s*",re.I)
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        lines=visible_text(transcript()).splitlines()
        if any(pat.fullmatch(line.replace("│"," ").replace("|"," ")) for line in lines):
            print("PASS: typed row",label,"=",value,flush=True);return
        time.sleep(.05)
    raise AssertionError("Missing typed row "+label+"="+value+"; screen="+ascii(visible_text(transcript())))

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
    pty.write("protocol encode get-rospecs --message-id 42\r")
    expect("Protocol encode")
    expect("ID 42")
    expect("Exact roundtrip: yes")
    pty.write("status\r")
    expect("SDK disconnected")
    pty.write("inventory start\r")
    expect("Connect a reader first.")
    # Enter accepts the incomplete candidate, but must not dispatch it.
    pty.write("c\r")
    time.sleep(.25)
    pty.write(f" 127.0.0.1 {port}\r")
    expect("SDK connected:")
    assert not shown(transcript(), "Unknown SDK command"), "Incomplete candidate submitted"
    print("PASS: incomplete candidate accepted without dispatch",flush=True)
    pty.write("caps\r")
    expect("Reader capabilities")
    expect("Max antennas")
    pty.write("configuration get keepalive\r")
    expect("Configuration: keepalive")
    pty.write("configuration set keepalive 5000\r")
    expect("configuration.set: preview")
    review(resize=True)
    pty.write("\r")
    expect("Confirmation cancelled; no request sent.")
    time.sleep(.35)
    pty.write("\t")
    expect_ready(transcript,"scrollback (snapshot)")
    pty.write("\x1b[A")
    time.sleep(.25)
    pty.write("\r")
    expect_ready(transcript,"Block viewer | r reflow")
    pty.write("r")
    expect_ready(transcript,"reflowed (r original)")
    expect_ready(transcript,"Before")
    assert re.search(r"Field[ │|]+Before[ │|]+After",visible_text(transcript()))
    assert re.search(r"configuration.keepalive.intervalMs[ │|]+0[ │|]+5000",visible_text(transcript()))
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\x1b")
    time.sleep(.2)
    print("PASS: cancelled configuration preview opens typed diff without dispatch",flush=True)
    pty.write("gpi list\r")
    expect("GPIO input ports")
    pty.write("gpo list\r")
    expect_ready(transcript,"GPIO output ports")
    assert re.search(r"(?m)^ *[│|] +1 +[│|] +Off +[│|]",visible_text(transcript()))
    pty.write("gpo set ")
    expect_ready(transcript,"cached observation")
    pty.write("1 on\r")
    expect("gpo.set: preview")
    expect_ready(transcript,"Port 1")
    assert re.search(r"Port 1[ │|]+Off[ │|]+On",visible_text(transcript()))
    review()
    checkpoint=len(transcript())
    pty.write("\x1b[D")
    expect_ready(transcript,"> Yes, continue")
    time.sleep(.25)
    assert not shown(transcript()[checkpoint:], "gpo.set: verified"), "Selection dispatched automatically"
    pty.write("\r")
    expect("gpo.set: verified",after=checkpoint)
    pty.write("rospec list\r")
    expect("ROSpec: 0 item(s)")
    pty.write("accessspec list\r")
    expect("AccessSpec: 0 item(s)")
    pty.write("rospec draft new --id 700\r")
    expect("Resource definition compiled locally")
    pty.write("rospec draft tree rospec.Priority\r")
    expect("local rospec parameter tree")
    pty.write("rospec draft clear\r")
    expect("Local resource definition discarded")
    pty.write("plan compile\r")
    expect("plan.compile: Plan compiled locally")
    pty.write("plan show\r")
    expect("plan.show: Plan definition")
    expect("Local Plan:")
    pty.write("plan tree rospec.Priority\r")
    expect("Local Plan parameter tree")
    expect("rospec.Priority")
    time.sleep(.35)
    checkpoint=len(transcript())
    pty.write("\t")
    expect("scrollback (snapshot)",after=checkpoint)
    checkpoint=len(transcript())
    pty.write("\r")
    expect("Block viewer | t tree",after=checkpoint)
    checkpoint=len(transcript())
    pty.write("t")
    expect_ready(transcript,"Parameter tree snapshot: Local Plan")
    pty.write("\x1b")
    time.sleep(.25)
    # Incremental output may contain only changed cells.
    expect_ready(transcript,"Block viewer | t tree")
    pty.write("\x1b")
    time.sleep(.2)
    pty.write("\x1b")
    time.sleep(.2)
    print("PASS: historical tree returns to original result and prompt",flush=True)
    pty.write("/tree\r")
    expect_ready(transcript,"Parameter tree snapshot: Local Plan")
    pty.write("\x1b")
    time.sleep(.15)
    pty.write("\x1b")
    time.sleep(.15)
    pty.write("plan set rospec.Priority 2\r")
    expect("Plan field updated locally")
    pty.write("plan edit set rospec.Priority 1\r")
    expect("Plan transaction applied locally")
    pty.write("plan validate\r")
    expect("Local structure and codec roundtrip valid")
    pty.write("plan clear\r")
    expect("plan.clear: Plan cleared")
    pty.write("inventory get\r")
    expect("Inventory intent")
    # Enter/Tab completes a parameter value without dispatch; the following Enter submits.
    pty.write("inventory set --session ")
    time.sleep(.15)
    pty.write("\x1b[B")
    pty.write("\t")
    time.sleep(.15)
    pty.write("\r")
    expect("Inventory intent updated")
    expect("Pending changes: yes")
    pty.write("inventory set --antennas 65535 --mode 65535\r")
    expect("SET-INV-009")
    expect("SET-INV-033")
    pty.write("rospec add --id 14150 --yes\r")
    expect("ROSpec 14150: add acknowledged")
    checkpoint=len(transcript())
    pty.write("inventory prepare\r")
    expect_ready(transcript,"Resource takeover")
    expect_ready(transcript,"14150")
    expect_ready(transcript,"Remove")
    review()
    pty.write("\x1b[D")
    expect_ready(transcript,"> Yes, continue")
    pty.write("\r")
    expect_ready(transcript,"Inventory prepared")
    expect_ready(transcript,"Pending changes: no")
    assert "Review required - not executed" not in visible_text(transcript())
    pty.write("inventory start\r")
    expect_ready(transcript,"SDK inventory started")
    expect_ready(transcript,"EPCs tracked")
    assert "EPC (sample)" not in visible_text(transcript(),32,120)
    pty.write("\x1bOQ")
    expect_ready(transcript,"Overview")
    pty.write("\t")
    expect_ready(transcript,"Live inventory")
    expect_ready(transcript,EPC)
    pty.write("/")
    time.sleep(.2)
    pty.write("CAFE\r")
    expect_ready(transcript,"filter CAFE")
    pty.write("\x1b[B")
    time.sleep(.25)
    checkpoint=len(transcript())
    pty.write("t")
    expect("Tracked EPC selected",after=checkpoint)
    expect_ready(transcript,"tag read-tid epc:"+EPC)
    assert not shown(transcript()[checkpoint:], "Tag read-tid:")
    # Unsubmitted TID draft must survive a write shortcut.
    pty.write("\x1b[15~")
    expect_ready(transcript,"Live inventory")
    pty.write("\x1b[B")
    time.sleep(.25)
    pty.write("w")
    expect_ready(transcript,"Existing draft preserved")
    pty.write("\x1b")
    expect_ready(transcript,"tag read-tid epc:"+EPC)
    pty.write("\x03")
    time.sleep(.25)
    pty.write("\x1b[15~")
    expect_ready(transcript,"Live inventory")
    pty.write("\x1b[B")
    time.sleep(.25)
    checkpoint=len(transcript())
    pty.write("w")
    expect("Tracked EPC selected",after=checkpoint)
    expect_ready(transcript,"tag write epc:"+EPC)
    assert not shown(transcript()[checkpoint:], "Tag write:")
    pty.write("\x03")
    time.sleep(.25)
    pty.write("\x1b[15~")
    expect_ready(transcript,"Live inventory")
    pty.write("\x1b[B")
    time.sleep(.25)
    pty.setwinsize(32,32)
    time.sleep(.5)
    expect_ready(transcript,"EPC clipped",32,32)
    checkpoint=len(transcript())
    pty.write("w")
    time.sleep(.35)
    assert not shown(transcript()[checkpoint:], "Tracked EPC selected")
    expect_ready(transcript,"EPC clipped",32,32)
    pty.setwinsize(32,120)
    time.sleep(.5)
    checkpoint=len(transcript())
    pty.write("r")
    expect("Tracked EPC selected",after=checkpoint)
    expect_ready(transcript,"tag read epc:"+EPC)
    assert not shown(transcript()[checkpoint:], "Tag read: SUCCESS")
    pty.write("\x03")
    time.sleep(.25)
    print("PASS: monitor Read/TID/write drafts only, clipped target blocked, existing draft preserved",flush=True)
    pty.write("tag targets\r")
    expect("Observed tag candidates:")
    expect("Selector")
    checkpoint=len(transcript())
    pty.write("/tags\r")
    expect("Tag sample snapshot | Read draft",after=checkpoint)
    expect("F5 all tracked",after=checkpoint)
    pty.write("FFFFFFFFFFFFFFFFFFFFFFFF")
    expect("F5 all tracked | Esc close",after=checkpoint)
    pty.write("\x15")
    time.sleep(.2)
    pty.write("cafe")
    time.sleep(.25)
    checkpoint=len(transcript())
    pty.write("\x1b[15~")
    expect("filter CAFE",after=checkpoint)
    expect_ready(transcript,EPC)
    pty.write("\x1b")
    time.sleep(.35)
    checkpoint=len(transcript())
    pty.write("/tags\r")
    expect("Tag sample snapshot | Read draft",after=checkpoint)
    # Inspect a fixed-size terminal reconstruction (text only, not a screenshot).
    time.sleep(.2)
    screen=visible_text(transcript(),32,120)
    assert "Tag sample snapshot | Read draft" in screen
    assert EPC in screen
    print("SCREEN: tag picker",flush=True)
    for line in screen.splitlines():
        if line.strip(): print(line.rstrip().encode("ascii","backslashreplace").decode("ascii"),flush=True)
    pty.write("\r")
    expect("Sampled EPC selected",after=checkpoint)
    time.sleep(.2)
    assert not shown(transcript()[checkpoint:], "Tag read: SUCCESS"), "Tag picker executed read automatically"
    pty.write("--bank epc --word 2 --count 1 --timeout 5\r")
    expect("Tag read: SUCCESS")
    expect("Read data")
    pty.write(f"tag write {EPC} --bank user --word 0 --data CAFE --dry-run\r")
    expect("Tag write: dry_run")
    pty.write(f"tag write {EPC} --bank user --word 0 --data CAFE\r")
    expect("Tag write: preview")
    expect("User word 0, data CAFE")
    pty.write("\x1b")
    expect("Confirmation cancelled; no request sent.",after=checkpoint)
    pty.write("status\r")
    expect_row("Inventory","Inventorying")
    pty.write("inventory status --refresh\r")
    expect_row("Observation","Synchronized")
    expect_row("Local session","Running")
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
    expect_row("Inventory","Idle")
    checkpoint=len(transcript())
    pty.write("disconnect\r")
    expect("SDK disconnected",after=checkpoint)
    pty.write("exit\r")
    expect("SDK session closed")
    expect("LLRP console exited.")
    assert transcript().count("\x1b[?1049h")==transcript().count("\x1b[?1049l")
    assert "\x1b[3J" not in transcript()
    print("PASS: balanced alternate screen and no scrollback erase",flush=True)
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