"""Isolated language preference and in-session switching on real Windows ConPTY."""
from pathlib import Path
import os, tempfile, threading, time
from winpty import PtyProcess
from inline_tui_test_screen import expect_ready

ROOT=Path(__file__).resolve().parents[1]
EXE=ROOT/"src/LlrpCli.Tui/target/debug/llrp-tui.exe"
DLL=ROOT/"src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"

def session(args,steps):
    proc=PtyProcess.spawn([str(EXE),"--sdk","--host",str(DLL),*args],cwd=str(ROOT),dimensions=(32,120))
    chunks=[]
    def drain():
        try:
            while data:=proc.read(4096):
                chunks.append(data)
        except (EOFError,OSError):
            pass
    thread=threading.Thread(target=drain,daemon=True)
    thread.start()
    try:
        for keys,expected in steps:
            time.sleep(.25)
            if keys:
                proc.write(keys)
            expect_ready(lambda:"".join(chunks),expected,timeout=8)
        time.sleep(.4)
        proc.write("exit\r")
        deadline=time.monotonic()+8
        while proc.isalive() and time.monotonic()<deadline:
            time.sleep(.1)
        assert not proc.isalive(),ascii("".join(chunks)[-500:])
    finally:
        try:
            proc.close(force=True)
        except PermissionError:
            if proc.isalive():
                raise

with tempfile.TemporaryDirectory() as tmp:
    os.environ["LLRP_TUI_CONFIG_DIR"]=tmp
    os.environ.pop("LLRP_TUI_LANG",None)
    session([], [("", "SDK inventory idle"),("/language zh-CN\r","界面语言已保存"),("\x10","搜索"),
                 ("读卡器能力","reader capabilities"),("\x1b","Ctrl+P 命令"),("reader status\r","SDK 未连接 | 读卡器状态"),
                 ("reader reconnect\r","没有上次连接记录"),("plan validate\r","请先使用 connect"),
                 ("","Connect a reader first."),("protocol encode bad-frame\r","请检查命令参数和用法")])
    assert (Path(tmp)/"language").read_text()=="zh-CN"
    session(["--lang","zh-CN"],[("","SDK 盘点空闲"),
            ("protocol encode get-rospecs --message-id ","--message-id"),
            ("\x1bOS","报文编号"),("42","42"),("\r","protocol encode get-rospecs --message-id 42"),
            ("\r","往返字节一致")])
    session(["--lang","en-US"],[("","SDK inventory idle")])
    session([],[("","SDK 盘点空闲"),("/language\r","Language saved: English")])
    assert (Path(tmp)/"language").read_text()=="en-US"
    print("PASS: runtime language, command search, preference and startup override")
