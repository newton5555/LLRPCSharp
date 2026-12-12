//! Launch the private Host beside the frontend, never from the working directory.
use std::{ffi::OsString,io,path::{Path,PathBuf},process::Command};
use crate::locale::Language;

pub const USAGE:&str="Usage: llrp [--sim | --sdk] [--host <path>] [--lang en-US|zh-CN]\nDefault: SDK mode, no automatic reader connection.\n--sim: simulated reader, no device access.\n--host: developer override (Host executable or DLL).\n--lang: UI language (en-US or zh-CN); overrides LLRP_TUI_LANG.";

#[derive(Debug,PartialEq,Eq)]
pub struct Options {pub sdk:bool,pub host:Option<PathBuf>,pub language:Option<Language>}

pub fn parse(args:impl IntoIterator<Item=OsString>)->Result<Option<Options>,String>{
    let mut args=args.into_iter();
    let mut mode=None;
    let mut host=None;
    let mut language=None;
    let mut legacy=false;
    while let Some(arg)=args.next(){
        match arg.to_str(){
            Some("--help"|"-h")=>return Ok(None),
            Some("--sdk"|"--sim")=>{
                if mode.is_some(){return Err("Specify only one mode".into());}
                mode=Some(arg=="--sdk");
            }
            Some("--host")=>{
                if host.is_some(){return Err("Specify only one Host path".into());}
                host=Some(PathBuf::from(args.next().ok_or("--host requires a path")?));
            }
            Some("--lang")=>{
                if language.is_some(){return Err("Specify only one language".into());}
                let arg=args.next().ok_or("--lang requires en-US or zh-CN")?;
                language=Some(arg.to_str().and_then(Language::parse).ok_or("Unsupported language; use en-US or zh-CN")?);
            }
            Some(s) if s.starts_with('-')=>return Err(format!("Unknown option: {s}")),
            _=>{
                if host.is_some(){return Err("Unexpected argument".into());}
                // Compatibility with the original development/test CLI:
                // llrp-tui <dll> [--sdk] defaults to simulation.
                legacy=true;
                host=Some(PathBuf::from(arg));
            }
        }
    }
    Ok(Some(Options{sdk:mode.unwrap_or(!legacy),host,language}))
}

pub fn resolve_host(exe:&Path,explicit:Option<&Path>)->io::Result<PathBuf>{
    if let Some(path)=explicit{
        if path.is_file(){return path.canonicalize();}
        return Err(io::Error::new(io::ErrorKind::NotFound,format!("Host not found: {}",path.display())));
    }
    let dir=exe.parent().ok_or_else(||io::Error::other("Frontend executable has no directory"))?;
    let name=if cfg!(windows){"LlrpCli.Host.exe"}else{"LlrpCli.Host"};
    let candidate=dir.join("host").join(name);
    if candidate.is_file(){return candidate.canonicalize();}
    let dll=dir.join("host").join("LlrpCli.Host.dll");
    if dll.is_file(){return dll.canonicalize();}
    Err(io::Error::new(io::ErrorKind::NotFound,
        format!("Bundled Host not found beside {}. Keep the host directory with llrp, or use --host <path>.",exe.display())))
}

pub fn command(path:&Path,sdk:bool)->Command{
    let mut cmd=if path.extension().is_some_and(|e|e.eq_ignore_ascii_case("dll")){
        let mut c=Command::new("dotnet");c.arg(path);c
    }else{Command::new(path)};
    if sdk{cmd.arg("--sdk");}
    #[cfg(windows)]{
        use std::os::windows::process::CommandExt;
        // Host has redirected stdio, and must not create a second console.
        cmd.creation_flags(0x08000000);
    }
    cmd
}

#[cfg(test)]
mod tests{
    use super::*;
    fn args(xs:&[&str])->Vec<OsString>{xs.iter().map(OsString::from).collect()}
    #[test]fn modes_and_developer_compatibility(){
        assert!(parse(args(&[])).unwrap().unwrap().sdk);
        assert!(!parse(args(&["--sim"])).unwrap().unwrap().sdk);
        assert!(parse(args(&["--host","a b.dll"])).unwrap().unwrap().sdk);
        assert!(!parse(args(&["a b.dll"])).unwrap().unwrap().sdk);
        assert!(parse(args(&["a b.dll","--sdk"])).unwrap().unwrap().sdk);
        assert!(parse(args(&["--help"])).unwrap().is_none());
        for xs in [&["--sdk","--sim"][..],&["--host"][..],&["--bogus"][..],&["a","b"][..]]{
            assert!(parse(args(xs)).is_err());
        }
    }
    #[test]fn packaged_resolution_is_relative_to_executable(){
        let base=std::env::temp_dir().join(format!("llrp-launcher-{}-{}",std::process::id(),std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_nanos()));
        let dir=base.join("host");std::fs::create_dir_all(&dir).unwrap();
        let exe=base.join("llrp");
        assert!(resolve_host(&exe,None).is_err());
        let dll=dir.join("LlrpCli.Host.dll");std::fs::write(&dll,b"").unwrap();
        assert_eq!(resolve_host(&exe,None).unwrap(),dll.canonicalize().unwrap());
        let app=dir.join(if cfg!(windows){"LlrpCli.Host.exe"}else{"LlrpCli.Host"});
        std::fs::write(&app,b"").unwrap();
        assert_eq!(resolve_host(&exe,None).unwrap(),app.canonicalize().unwrap());
        assert_eq!(resolve_host(&exe,Some(&dll)).unwrap(),dll.canonicalize().unwrap());
        std::fs::remove_dir_all(base).unwrap();
    }
}
