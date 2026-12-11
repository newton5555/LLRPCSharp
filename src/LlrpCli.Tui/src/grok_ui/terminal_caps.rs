//! Conservative terminal capability policy. Environment detection is a hint,
//! not a guarantee of emulator support; explicit opt-outs always win.
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub struct TerminalCaps {
    pub alternate:bool,
    pub mouse:bool,
    pub ascii:bool,
}
impl TerminalCaps {
    pub fn detect()->Self {
        Self::from_env(|k|std::env::var(k).ok(),cfg!(windows))
    }
    fn from_env(env:impl Fn(&str)->Option<String>,windows:bool)->Self {
        let term=env("TERM").unwrap_or_default().to_ascii_lowercase();
        let dumb=term=="dumb"||term=="unknown";
        let legacy=windows&&env("WT_SESSION").is_none()&&env("TERM_PROGRAM").is_none()&&term.is_empty();
        Self{
            alternate:!dumb&&env("LLRP_TUI_NO_ALT_SCREEN").is_none(),
            mouse:!dumb&&env("LLRP_TUI_NO_MOUSE").is_none(),
            ascii:dumb||legacy||env("LLRP_TUI_ASCII").is_some(),
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]fn modern_terminal_and_overrides(){
        let modern=TerminalCaps::from_env(|k|(k=="WT_SESSION").then(String::new),true);
        assert_eq!(modern,TerminalCaps{alternate:true,mouse:true,ascii:false});
        let off=TerminalCaps::from_env(|k|matches!(k,"WT_SESSION"|"LLRP_TUI_NO_MOUSE"|"LLRP_TUI_NO_ALT_SCREEN"|"LLRP_TUI_ASCII").then(String::new),true);
        assert_eq!(off,TerminalCaps{alternate:false,mouse:false,ascii:true});
    }
    #[test]fn dumb_and_legacy_are_conservative(){
        let dumb=TerminalCaps::from_env(|k|(k=="TERM").then(||"dumb".into()),false);
        assert_eq!(dumb,TerminalCaps{alternate:false,mouse:false,ascii:true});
        assert!(TerminalCaps::from_env(|_|None,true).ascii);
        assert!(!TerminalCaps::from_env(|k|(k=="TERM").then(||"xterm-256color".into()),false).ascii);
    }
}
