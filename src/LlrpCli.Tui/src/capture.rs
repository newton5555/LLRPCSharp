//! Passive wire observation. Only explicit controls change Host capture state.
use serde::Deserialize;
use std::time::{Duration,Instant};
use crate::OutputLog;

#[derive(Debug,Deserialize)]
pub struct Batch{
    action:String,active:bool,dropped:u64,evicted:u64,pending:usize,frames:Vec<Frame>,
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct Frame{
    sequence:u64,session:u64,stream:i64,utc:String,direction:String,length:usize,
    version:Option<String>,message_type:Option<u16>,name:Option<String>,id:Option<u32>,declared:Option<u32>,hex:String,
}
/// Typed observer metadata remains separate from translated text and SDK notices.
#[derive(Clone,Copy,Debug)]
pub(crate) struct Wire {
    pub session:u64, pub stream:i64, pub id:Option<u32>, pub kind:Option<u16>,
    pub tx:bool, pub complete:bool,
}
impl Wire {
    pub fn link(self)->Option<String>{
        let id=self.id.filter(|id|*id!=0)?;
        Some(format!("link={}.{}:{id}",self.session,self.stream))
    }
}
#[derive(Default)]
pub struct Capture{
    pub available:bool,pub active:bool,dropped:u64,evicted:u64,pending:usize,
    requested:Option<&'static str>,waiting:bool,next:Option<Instant>,retired:u64,
}
impl Capture{
    pub fn summary(&self)->String{
        msg!(CaptureCounts,self.dropped,self.evicted,self.pending,self.retired)
    }
    pub fn control(&mut self,clear:bool){
        if self.available{
            self.requested=Some(if clear{"clear"}else if self.active{"stop"}else{"start"});
        }
    }
    pub fn request(&mut self,open:bool,now:Instant)->Option<serde_json::Value>{
        if !self.available||self.waiting{return None;}
        let action=if let Some(a)=self.requested.take(){a}
            else if open&&self.next.is_some_and(|t|now>=t){"poll"}else{return None;};
        self.waiting=true;
        Some(serde_json::json!({"view":"capture","action":action}))
    }
    pub fn apply(&mut self,b:Batch,log:&mut OutputLog)->Result<(),&'static str>{
        if !self.available||!self.waiting||b.frames.len()>16{return Err("Invalid capture response");}
        self.waiting=false;
        self.active=b.active;
        self.next=(b.active||b.pending>0).then(||Instant::now()+Duration::from_millis(if b.pending>0{40}else{200}));
        if b.action=="clear"{*log=Default::default();self.retired=0;}
        for f in b.frames{
            if f.hex.len()>8192||!f.hex.bytes().all(|v|v.is_ascii_hexdigit())||f.hex.len()!=2*f.length.min(4096)||
                !matches!(f.direction.as_str(),"TX"|"RX")||f.utc.len()>48||f.utc.chars().any(char::is_control){
                return Err("Invalid wire observation");
            }
            let wire=Wire{session:f.session,stream:f.stream,id:f.id,kind:f.message_type,tx:f.direction=="TX",
                complete:(10..=4096).contains(&f.length)&&f.declared==Some(f.length as u32)};
            let label=|v:Option<String>|v.map(|s|crate::clean_history(&s)).unwrap_or_else(||"?".into());
            let name=label(f.name);
            let version=label(f.version);
            let id=label(f.id.map(|n|n.to_string()));
            let kind=label(f.message_type.map(|n|n.to_string()));
            let truncated=if f.length>4096{msg!(PrefixOnly)}else{""};
            let malformed=if f.declared.map(|n|n as usize)!=Some(f.length){msg!(HeaderInvalid)}else{""};
            let clock=f.utc.get(11..19).unwrap_or("--:--:--");
            let before=log.len();
            log.push_wire(wire,&format!("{clock} UTC [{}] {name} type={kind} ID={id} {} B | link={}.{}:{id} | #{} {version} observed={}{}{} | hex={}",
                f.direction,f.length,f.session,f.stream,f.sequence,f.utc,malformed,truncated,f.hex));
            self.retired+=(before+1-log.len()) as u64;
        }
        self.dropped=b.dropped;self.evicted=b.evicted;self.pending=b.pending;
        Ok(())
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn link_scope_does_not_match_notice_text_prefixes_or_another_connection(){
        let mut log=OutputLog::default();
        log.push("notice ID=42 link=3.2:42 | hex=00");
        for (session,stream,id,tx) in [(3,2,42,true),(3,2,42,false),(3,2,420,true),(4,2,42,false),(3,3,42,true),(3,2,0,false)]{
            log.push_wire(Wire{session,stream,id:Some(id),kind:Some(if tx{26}else{36}),tx,complete:true},"报文");
        }
        assert_eq!(log.matching("link=3.2:42").len(),2);
        assert_eq!(log.matching("TX type=26 link=3.2:42")[0].0,2);
        assert_eq!(log.matching("id=42").len(),4);
        assert_eq!(log.matching("rx type=36 id=42").len(),2);
        assert!(log.matching("link=3.2:0").is_empty());
        assert_eq!(log.matching("id=0").len(),1);
        assert_eq!(log.matching("报文").len(),6);
    }
    #[test]fn explicit_capture_and_exact_link_filters(){
        let mut state=Capture{available:true,..Default::default()};
        let now=Instant::now();
        assert!(state.request(true,now).is_none());
        state.control(false);
        assert_eq!(state.request(true,now).unwrap()["action"],"start");
        assert!(state.request(true,now).is_none());
        let mut log=OutputLog::default();
        let batch=serde_json::from_str(r#"{"action":"start","active":true,"dropped":1,"evicted":0,"pending":0,"frames":[{"sequence":1,"session":3,"stream":2,"utc":"2026-01-02T03:04:05Z","direction":"TX","length":10,"messageType":26,"id":42,"declared":10,"hex":"041A0000000A0000002A"}]}"#).unwrap();
        state.apply(batch,&mut log).unwrap();
        assert_eq!(log.matching("tx type=26 id=42 link=3.2:42").len(),1);
        assert_eq!(log.matching("id=4").len(),0);
        assert_eq!(log.matching("rx").len(),0);
        assert!(state.request(false,now+Duration::from_secs(1)).is_none());
        state.control(false);
        assert_eq!(state.request(false,now).unwrap()["action"],"stop");
    }
}

#[derive(Debug,Deserialize)]
pub struct Decoded {
    #[serde(default)]
    pub status:Option<String>,
    pub hex:String,
    pub fields:Vec<Field>,
    pub truncated:bool,
}
impl Decoded{
    pub fn empty_reason(&self)->&'static str{
        match self.status.as_deref(){
            Some("decoded")=>msg!(NoParameters),
            Some("invalid_header")=>msg!(InvalidWireHeader),
            Some("body_unavailable")=>msg!(WireBodyUnavailable),
            Some("projection_unavailable")=>msg!(WireProjectionUnavailable),
            _=>msg!(RawOnly),
        }
    }
}
#[derive(Debug,Deserialize)]
pub struct Field {
    pub path:String,
    #[serde(rename="type")]
    pub kind:String,
    pub value:Option<String>,
}
