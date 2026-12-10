//! Typed v2 NDJSON boundary. No SDK or terminal rendering dependencies.
use serde::Deserialize;
use std::{collections::BTreeMap,io::{self,BufRead,Read}};

pub const VERSION:u32=2;
const MAX_EVENT_BYTES:u64=1024*1024;

#[derive(Debug,Deserialize,PartialEq,Eq)]
#[serde(rename_all="snake_case")]
pub enum ResultCode{Ok,Cancelled,Busy,InvalidCommand,Failed}

#[derive(Debug,Deserialize)]
#[serde(tag="kind",rename_all="snake_case")]
pub enum ResultData{
    Status{
        simulated:bool,connected:bool,endpoint:String,inventory:String,frames:bool,
    }
}
impl ResultData{
    // Status is deliberately rendered from data, not inferred from Host text.
    pub fn status_text(&self)->String{
        match self{
            Self::Status{simulated:true,inventory,frames,..}=>{
                format!("SIMULATED host; inventory={}; frames={}",if inventory=="running"{"True"}else{"False"},if *frames{"True"}else{"False"})
            },
            Self::Status{connected:false,..}=>"SDK disconnected".into(),
            Self::Status{endpoint,inventory,..}=>format!("SDK connected=True; endpoint={endpoint}; inventory={inventory}"),
        }
    }
}
#[derive(Debug,Deserialize)]
#[serde(tag="type",rename_all="snake_case")]
pub enum HostEvent{
    Hello{protocol:u32,simulated:bool,commands:Vec<String>,hints:BTreeMap<String,String>},
    Inventory{running:bool,total:u64,unique:u64,rate:i64,tags:serde_json::Value,
        #[serde(default)] untracked:u64, #[serde(default)] dropped:u64},
    Connection{connected:bool,endpoint:String},
    Monitor{frames:bool},
    Started{id:u64,text:String,cancellable:bool},
    Result{id:u64,code:ResultCode,text:String,data:Option<ResultData>},
    Notice{text:String},
    Frame{text:String},
    Error{text:String},
    ProtocolError{text:String},
}
pub fn read_event(reader:&mut impl BufRead)->io::Result<Option<HostEvent>>{
    let mut line=Vec::new();
    let len=reader.take(MAX_EVENT_BYTES+1).read_until(b'\n',&mut line)?;
    if len==0{return Ok(None);}
    if len as u64>MAX_EVENT_BYTES || line.last()!=Some(&b'\n'){
        return Err(io::Error::new(io::ErrorKind::InvalidData,"Host event exceeds limit or is not newline terminated"));
    }
    serde_json::from_slice(&line).map(Some).map_err(|_|io::Error::new(io::ErrorKind::InvalidData,"Invalid v2 host event"))
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn explicit_result_code_and_structured_status(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"wrong display","data":{"kind":"status","simulated":true,"connected":false,"endpoint":"","inventory":"running","frames":false}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        match event{HostEvent::Result{code:ResultCode::Ok,data:Some(data),..}=>assert_eq!(data.status_text(),"SIMULATED host; inventory=True; frames=False"),_=>panic!("unexpected event")}
    }
    #[test]fn rejects_missing_or_invalid_required_fields(){
        for s in [r#"{"type":"result","id":1,"ok":true,"text":"old"}"#,r#"{"type":"result","id":1,"code":"maybe","text":"x"}"#,r#"{"type":"inventory","running":true,"total":-1,"unique":2,"rate":0,"tags":[]}"#]{
            assert!(serde_json::from_str::<HostEvent>(s).is_err());
        }
    }
    #[test]fn bounded_line_and_eof(){
        let mut input=io::Cursor::new(b"{\"type\":\"notice\",\"text\":\"ok\"}\n");
        assert!(matches!(read_event(&mut input).unwrap(),Some(HostEvent::Notice{..})));
        assert!(read_event(&mut input).unwrap().is_none());
        let mut large=io::Cursor::new(vec![b'x';MAX_EVENT_BYTES as usize+2]);
        assert!(read_event(&mut large).is_err());
        let mut partial=io::Cursor::new(b"{\"type\":\"notice\",\"text\":\"ok\"}");
        assert!(read_event(&mut partial).is_err());
    }
}
