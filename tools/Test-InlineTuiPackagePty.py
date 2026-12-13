"""Verify an actual packaged frontend and its exact child process on Windows."""
import ctypes
from ctypes import wintypes as w
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import time
from winpty import PtyProcess
from inline_tui_test_screen import expect_sim_status, expect_ready, shown_since

PACKAGE=Path(sys.argv[1]).resolve()
K=ctypes.WinDLL("kernel32",use_last_error=True)
K.CreateToolhelp32Snapshot.argtypes=[w.DWORD,w.DWORD];K.CreateToolhelp32Snapshot.restype=w.HANDLE
K.CloseHandle.argtypes=[w.HANDLE];K.CloseHandle.restype=w.BOOL
class Entry(ctypes.Structure):
    _fields_=[("dwSize",w.DWORD),("cntUsage",w.DWORD),("th32ProcessID",w.DWORD),
              ("th32DefaultHeapID",ctypes.c_size_t),("th32ModuleID",w.DWORD),
              ("cntThreads",w.DWORD),("th32ParentProcessID",w.DWORD),
              ("pcPriClassBase",w.LONG),("dwFlags",w.DWORD),("szExeFile",w.WCHAR*260)]
K.Process32FirstW.argtypes=[w.HANDLE,ctypes.POINTER(Entry)]
K.Process32NextW.argtypes=[w.HANDLE,ctypes.POINTER(Entry)]
K.OpenProcess.argtypes=[w.DWORD,w.BOOL,w.DWORD];K.OpenProcess.restype=w.HANDLE
K.WaitForSingleObject.argtypes=[w.HANDLE,w.DWORD];K.WaitForSingleObject.restype=w.DWORD
K.QueryFullProcessImageNameW.argtypes=[w.HANDLE,w.DWORD,w.LPWSTR,ctypes.POINTER(w.DWORD)]
def children(pid):
    snap=K.CreateToolhelp32Snapshot(2,0)
    assert snap!=ctypes.c_void_p(-1).value
    try:
        e=Entry();e.dwSize=ctypes.sizeof(e)
        more=K.Process32FirstW(snap,ctypes.byref(e))
        while more:
            if e.th32ParentProcessID==pid and e.szExeFile.lower()=="llrpcli.host.exe":
                yield e.th32ProcessID
            more=K.Process32NextW(snap,ctypes.byref(e))
    finally:K.CloseHandle(snap)
def child_handle(pty,host):
    deadline=time.monotonic()+8
    while time.monotonic()<deadline:
        for pid in children(pty.pid):
            h=K.OpenProcess(0x101000,False,pid)
            if h:
                buf=ctypes.create_unicode_buffer(32768);n=w.DWORD(len(buf))
                if K.QueryFullProcessImageNameW(h,0,buf,ctypes.byref(n)) and Path(buf.value).resolve()==host.resolve():
                    return h
                K.CloseHandle(h)
        time.sleep(.05)
    raise AssertionError("Expected packaged Host child not found")

def run(exe,cwd,sim,abrupt=False,zh=False):
    # No dotnet on PATH; launch requires the self-contained apphost.
    env=dict(os.environ)
    if zh:env["LLRP_TUI_LANG"]="zh-CN"
    env["PATH"]=str(Path(os.environ["SystemRoot"])/"System32")
    env["DOTNET_ROOT"]=str(cwd/"not-installed")
    env["DOTNET_ROOT_X64"]=env["DOTNET_ROOT"]
    env["LLRP_TUI_THEME_FILE"]=""
    env["LLRP_TUI_THEME"]="groknight"
    p=PtyProcess.spawn([str(exe)]+(["--sim"] if sim else []),cwd=str(cwd),env=env,dimensions=(32,120))
    chunks=[];lock=threading.Lock()
    def drain():
        try:
            while True:
                data=p.read(4096)
                if not data:break
                with lock:chunks.append(data)
        except (EOFError,OSError):pass
    threading.Thread(target=drain,daemon=True).start()
    def transcript():
        with lock:return "".join(chunks)
    def expect(needle,after=0):
        end=time.monotonic()+15
        while time.monotonic()<end:
            if shown_since(transcript(), needle, after):return
            time.sleep(.025)
        raise AssertionError("Missing "+repr(needle)+" tail="+ascii(transcript()[-1800:]))
    h=None
    try:
        expect_ready(transcript,"SDK 盘点空闲" if zh else "SIM inventory idle" if sim else "SDK inventory idle")
        h=child_handle(p,exe.parent/"host/LlrpCli.Host.exe")
        print("PASS: automatic packaged Host, no dotnet in PATH,", "sim" if sim else "SDK",flush=True)
        if abrupt:
            p.close(force=True)
            assert K.WaitForSingleObject(h,30000)==0,"Host survived frontend close"
            print("PASS: Host exits when frontend terminal closes",flush=True)
        else:
            p.write("status\r")
            expect("SDK 未连接" if zh else "SIMULATED host | Reader status" if sim else "SDK disconnected")
            if sim:expect_sim_status(transcript,"stopped",False)
            p.write("exit\r")
            expect("LLRP 控制台已退出。" if zh else "LLRP console exited.")
            assert K.WaitForSingleObject(h,10000)==0,"Host survived normal frontend exit"
            data=transcript();assert data.count("\x1b[?1049h")==data.count("\x1b[?1049l")
            print("PASS: status, exit acknowledgement, exact Host process exited",flush=True)
    finally:
        if h:K.CloseHandle(h)
        try:p.close(force=True)
        except PermissionError:
            if p.isalive():raise

assert (PACKAGE/"host/coreclr.dll").is_file(),"Expected self-contained package"
with tempfile.TemporaryDirectory(prefix="llrp package relocation ") as temp:
    os.environ["LLRP_TUI_LANG"]="en-US"
    cwd=Path(temp)/"unrelated cwd";cwd.mkdir()
    relocated=Path(temp)/"relocated app with spaces"
    shutil.copytree(PACKAGE,relocated)
    exe=relocated/"llrp.exe"
    result=subprocess.run([str(exe),"--help"],cwd=cwd,capture_output=True,text=True,timeout=10)
    assert result.returncode==0 and "Default: SDK mode" in result.stdout
    missing=Path(temp)/"missing host";missing.mkdir()
    shutil.copy2(exe,missing/"llrp.exe")
    result=subprocess.run([str(missing/"llrp.exe")],cwd=cwd,capture_output=True,text=True,timeout=10)
    assert result.returncode!=0 and "Bundled Host not found" in result.stderr
    for args in (["--help","--lang","zh-CN"],["--lang","zh-CN","-h"]):
        output=subprocess.check_output([str(exe),*args],cwd=cwd,encoding="utf-8",timeout=10)
        assert "不自动连接读卡器" in output and "--host <path>" in output
    for args,reason in [([], "配套 Host"),(["--sim","--sdk"],"只能选择一种模式"),
                        (["--host"],"需指定路径"),(["--bad"],"未知选项: --bad")]:
        result=subprocess.run([str(missing/"llrp.exe"),"--lang","zh-CN",*args],cwd=cwd,capture_output=True,encoding="utf-8",timeout=10)
        assert result.returncode!=0 and reason in result.stderr,result.stderr
    print("PASS: help and actionable missing-Host error",flush=True)
    run(exe,cwd,False)
    run(exe,cwd,False,zh=True)
    run(exe,cwd,True)
    run(exe,cwd,True,abrupt=True)
