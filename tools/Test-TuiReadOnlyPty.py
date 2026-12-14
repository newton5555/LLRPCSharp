"""Explicit read-only packaged TUI check. No inventory, configuration or tag commands."""
import argparse
import hashlib
import ipaddress
import os
from pathlib import Path
import re
import tempfile
import threading
import time

from winpty import PtyProcess
from inline_tui_test_screen import visible_text


def check(exe, address, port, tmp):
    env=dict(os.environ,LLRP_TUI_CONFIG_DIR=tmp,LLRP_TUI_NO_SYSTEM_CLIPBOARD="1",
             TERM="xterm-256color")
    p=PtyProcess.spawn([str(exe),"--sdk","--lang","zh-CN"],cwd=tmp,env=env,dimensions=(32,120))
    chunks=[]
    def drain():
        try:
            while data:=p.read(4096):
                chunks.append(data)
        except (EOFError,OSError):
            pass
    threading.Thread(target=drain,daemon=True).start()

    def wait(label):
        deadline=time.monotonic()+12
        while time.monotonic()<deadline:
            screen=visible_text("".join(chunks),32,120)
            if label in screen:
                print("PASS",label,flush=True)
                return screen
            time.sleep(.08)
        # Do not dump raw device data or the full transcript into a log.
        raise AssertionError("Missing on current screen: "+label)

    def step(keys,label):
        p.write(keys)
        return wait(label)

    try:
        wait("SDK 盘点空闲")
        step(f"reader connect {address} {port}\r","已连接读卡器")
        step("/diagnostics\r","c 开始采集")
        step("c","Esc 返回后继续采集")
        step("\x1b","Ctrl+P")
        step("rospec list\r","ROSpec 共")
        step("/diagnostics\r","type=36 ID=")
        step("c","c 采集")
        wait("丢弃 0 · 淘汰 0 · 排队 0")
        step("/","Enter 应用")
        step("rx type=36\r","筛选 rx type=36")
        response=wait("type=36 ID=")
        match=re.search(r"type=36 ID=(\d+) (\d+) B",response)
        assert match and int(match[1])>0 and 10<=int(match[2])<=4096
        mid=match[1]
        linked=step("l","Esc 恢复筛选")
        assert f"type=26 ID={mid} " in linked and f"type=36 ID={mid} " in linked
        print("GET_ROSPECS pair",mid,"response bytes",match[2],flush=True)
        step("\r","t 参数/十六进制")
        step("t","M_Success")
        step("\x1b","Esc 恢复筛选")
        step("\x1b","筛选 rx type=36")
        step("\x1b","Ctrl+P")
        step("/language en-US\r","Language saved: English")
        step("/diagnostics\r","0 dropped · 0 evicted · 0 queued")
        wait("type=36 ID=")
        step("x","0 retained lines")
        step("\x1b","Ctrl+P")
        step("reader disconnect\r","SDK disconnected")
        p.write("exit\r")
        deadline=time.monotonic()+10
        while p.isalive() and time.monotonic()<deadline:
            time.sleep(.1)
        assert not p.isalive()
        print("PASS disconnected and exited")
    finally:
        try:
            p.close(force=True)
        except PermissionError:
            if p.isalive():
                raise


if __name__=="__main__":
    if not __debug__:
        raise SystemExit("Assertions must be enabled")
    parser=argparse.ArgumentParser()
    parser.add_argument("address",type=ipaddress.IPv4Address)
    parser.add_argument("--port",type=int,default=5084)
    parser.add_argument("--package",type=Path,help="Explicit win-x64 package directory")
    args=parser.parse_args()
    if not 1<=args.port<=65535:
        parser.error("Port must be 1 through 65535")
    package=args.package or Path(__file__).resolve().parents[1]/"artifacts/llrp-tui/win-x64"
    exe=package.resolve()/"llrp.exe"
    print("llrp.exe",hashlib.sha256(exe.read_bytes()).hexdigest(),flush=True)
    with tempfile.TemporaryDirectory() as tmp:
        check(exe,args.address,args.port,tmp)
