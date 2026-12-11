//! Activity presentation adapted from Grok views/turn_status.rs and glyphs.rs.
//! The command lifecycle and serialization are supplied by the LLRP host.
use std::time::Instant;
use ratatui::{buffer::Buffer, layout::Rect, style::Style};
use unicode_width::UnicodeWidthStr;
use super::{Theme, truncate_str};

#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Phase { AwaitingHost, Executing, CancelRequested, WaitingForSafeCompletion }
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Outcome { Completed, ReviewRequired, CancelledOrTimedOut, Rejected, Failed, Unknown }
impl Outcome {
    pub fn from_result(code:&crate::protocol::ResultCode,review:bool)->Self{
        use crate::protocol::ResultCode;
        match code{
            ResultCode::Ok if review=>Self::ReviewRequired,
            ResultCode::Ok=>Self::Completed,
            ResultCode::Cancelled=>Self::CancelledOrTimedOut,
            ResultCode::Busy|ResultCode::InvalidCommand=>Self::Rejected,
            ResultCode::Failed=>Self::Failed,
        }
    }
    pub fn label(self)->&'static str{
        match self{
            Self::Completed=>"Request completed",
            Self::ReviewRequired=>"Review required; operation not approved",
            Self::CancelledOrTimedOut=>"Cancelled or timed out",
            Self::Rejected=>"Request rejected",
            Self::Failed=>"Request failed",
            Self::Unknown=>"Outcome unknown; no final Host result",
        }
    }
}
pub struct Activity {
    pub id:u64,
    // The authoritative original draft is needed for confirmation binding.
    pub command:String,
    pub started:Instant,
    phase:Phase,
    phase_started:Instant,
    cancellable:bool,
}
impl Activity {
    pub fn new(id:u64,command:String,cancellable:bool)->Self{
        let now=Instant::now();
        Self{id,command,started:now,phase:if cancellable{Phase::Executing}else{Phase::AwaitingHost},phase_started:now,cancellable}
    }
    fn transition(&mut self,phase:Phase){
        if self.phase!=phase{self.phase=phase;self.phase_started=Instant::now();}
    }
    pub fn host_started(&mut self,cancellable:bool){
        self.cancellable=cancellable;
        if self.phase==Phase::AwaitingHost{self.transition(Phase::Executing);}
    }
    pub fn can_cancel(&self)->bool{self.phase==Phase::Executing&&self.cancellable}
    pub fn cancel_requested(&mut self){if self.can_cancel(){self.transition(Phase::CancelRequested);}}
    pub fn cancel_unavailable(&mut self){
        if self.phase==Phase::Executing&&!self.cancellable{self.transition(Phase::WaitingForSafeCompletion);}
    }
    pub fn cancel_hint(&self)->&'static str{
        match self.phase{
            Phase::AwaitingHost=>"Waiting for Host acknowledgement",
            Phase::CancelRequested=>"Cancel requested | Waiting for final Host result",
            Phase::WaitingForSafeCompletion=>"Waiting for device operation to finish safely",
            Phase::Executing if self.cancellable=>"Press Ctrl+C to cancel",
            Phase::Executing=>"Waiting for device operation to finish safely",
        }
    }
    pub fn editing_hint(&self)->&'static str{
        match self.phase{
            Phase::AwaitingHost=>"Editing available | Waiting for Host acknowledgement",
            Phase::CancelRequested=>"Editing available | Cancel requested; waiting for final Host result",
            Phase::WaitingForSafeCompletion=>"Editing available | Waiting for device operation to finish safely",
            Phase::Executing if self.cancellable=>"Editing available | Enter after current operation | Ctrl+C cancel when safe",
            Phase::Executing=>"Editing available | Enter after current operation | Not cancellable",
        }
    }
    pub fn phase_label(&self)->&'static str{
        match self.phase{
            Phase::AwaitingHost=>"Waiting for Host",
            Phase::Executing=>"Run",
            Phase::CancelRequested=>"Cancel requested",
            Phase::WaitingForSafeCompletion=>"Waiting for device",
        }
    }
    fn safe_command(&self)->String{
        // Do not repeat confirmation/authorization material in the activity row.
        // Never use this shortened display label for actual dispatch.
        let head=self.command.split_whitespace().take_while(|s|!matches!(s.to_ascii_lowercase().as_str(),"--confirm"|"--authorize"|"--yes")).collect::<Vec<_>>().join(" ");
        crate::clean_paste(&head)
    }
    pub fn summary(&self,outcome:Outcome)->String{
        format!("{} | {:.1}s",outcome.label(),self.started.elapsed().as_secs_f64())
    }
}
pub fn draw(buf:&mut Buffer,area:Rect,activity:&Activity,theme:&Theme,mouse:bool)->Option<Rect>{
    if area.width<8 || area.height==0 {return None;}
    // Original Grok braille sequence, ~7.5 frames/s.
    const FANCY:&[&str]=&["\u{280b}","\u{2819}","\u{2839}","\u{2838}","\u{283c}","\u{2834}","\u{2826}","\u{2827}"];
    const FALLBACK:&[&str]=&["|","/","-","\\"];
    let frames=if super::prompt_arrow()=="> " {FALLBACK}else{FANCY};
    let elapsed=activity.started.elapsed();
    let spinner=frames[(elapsed.as_millis()/133) as usize%frames.len()];
    let timer=format!("{:.1}s",elapsed.as_secs_f64());
    let button=if mouse&&activity.can_cancel()&&area.width>=36 {" [stop]"}else{""};
    let right=format!("{timer}{button}");
    let rw=right.width() as u16;
    let phase_time=if area.width>=80&&activity.phase!=Phase::AwaitingHost{
        format!(" {:.1}s",activity.phase_started.elapsed().as_secs_f64())
    }else{String::new()};
    let label=format!("{}{} | {}",activity.phase_label(),phase_time,activity.safe_command());
    let left=truncate_str(&format!("{spinner} {label}"),area.width.saturating_sub(rw+1) as usize);
    buf.set_style(area,theme.muted());
    buf.set_string(area.x,area.y,left,Style::default().fg(if matches!(activity.phase,Phase::CancelRequested|Phase::WaitingForSafeCompletion){theme.warning}else{theme.accent_user}));
    if rw<=area.width{buf.set_string(area.right()-rw,area.y,&right,theme.muted());}
    if !button.is_empty(){Some(Rect::new(area.right()-6,area.y,6,1))}else{None}
}


#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn cancellation_waits_for_authoritative_result(){
        let mut a=Activity::new(7,"connect 127.0.0.1".into(),false);
        assert_eq!(a.phase,Phase::AwaitingHost);assert!(!a.can_cancel());
        a.cancel_unavailable();assert_eq!(a.phase,Phase::AwaitingHost);
        a.host_started(true);assert!(a.can_cancel());
        a.cancel_requested();assert_eq!(a.phase,Phase::CancelRequested);assert!(!a.can_cancel());assert!(a.editing_hint().contains("waiting for final Host result"));
        a.host_started(true);a.cancel_unavailable();assert_eq!(a.phase,Phase::CancelRequested);
        assert_eq!(Outcome::from_result(&crate::protocol::ResultCode::Cancelled,false),Outcome::CancelledOrTimedOut);
        assert_eq!(Outcome::from_result(&crate::protocol::ResultCode::Ok,false),Outcome::Completed);
        assert_eq!(Outcome::from_result(&crate::protocol::ResultCode::Ok,true),Outcome::ReviewRequired);
    }
    #[test]fn noncancellable_wait_has_no_stop_and_no_token_in_label(){
        let mut a=Activity::new(1,"gpo set 1 on --confirm SECRET".into(),false);
        a.host_started(false);a.cancel_unavailable();
        assert_eq!(a.phase,Phase::WaitingForSafeCompletion);
        assert!(!a.safe_command().contains("SECRET"));
        let area=Rect::new(0,0,100,1);let mut buf=Buffer::empty(area);
        assert!(draw(&mut buf,area,&a,&Theme::groknight(),true).is_none());
        a.host_started(false);assert_eq!(a.phase,Phase::WaitingForSafeCompletion);
        let a=Activity::new(2,"diagnostic".into(),true);
        assert!(draw(&mut buf,area,&a,&Theme::groknight(),false).is_none());
        assert!(draw(&mut buf,area,&a,&Theme::groknight(),true).is_some());
    }
}
