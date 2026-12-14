//! Presentation state for one reader session. Never issues device commands.
use super::{Value,TelemetryStatus,grok_ui::telemetry::RateTrend};
use std::{time::{Instant,Duration},collections::{HashSet,HashMap}};
pub(crate) const MAX_TAG_SAMPLE: usize = 32;

pub(crate) fn epc_matches(epc:&str,query:&str)->bool{
    query.is_empty() || epc.as_bytes().windows(query.len()).any(|s|s.eq_ignore_ascii_case(query.as_bytes()))
}
pub(crate) fn valid_epc_filter(query:&str)->bool{
    query.len()<=128&&query.bytes().all(|b|b.is_ascii_hexdigit())
}

#[derive(Clone, Debug, PartialEq, Eq, serde::Deserialize)]
pub(crate) struct TagRow {
    pub epc: String,
    pub antenna: Option<u64>,
    pub reads: u64,
    pub rssi: Option<i64>,
}
pub(crate) fn tag_rows(value: &Value) -> Vec<TagRow> {
    value.as_array().into_iter().flatten().filter_map(|row| {
        let epc = row["epc"].as_str()?;
        if epc.is_empty() || epc.len() > 128 || !epc.bytes().all(|b| b.is_ascii_hexdigit()) { return None; }
        Some(TagRow {
            epc: epc.to_owned(),
            antenna: row["antenna"].as_u64(),
            reads: row["reads"].as_u64()?,
            rssi: row["rssi"].as_i64(),
        })
    }).take(MAX_TAG_SAMPLE).collect()
}

#[derive(Default)]
pub(crate) struct InventoryView{
    pub tracked:TrackedTags,
    pub sample:Vec<TagRow>,
    pub running:bool,
    pub status:Option<TelemetryStatus>,
    pub trend:RateTrend,
}
impl InventoryView{
    pub fn dashboard_rows(&self)->&[TagRow]{
        if self.tracked.enabled(){&self.tracked.rows}else{&self.sample}
    }
    /// A run transition or counter rollback invalidates operation targets.
    pub fn update(&mut self,mut status:TelemetryStatus,rows:&Value,now:Instant)->bool{
        let reset=self.status.is_some_and(|p|p.running!=status.running||status.reads<p.reads);
        self.sample=tag_rows(rows);
        self.running=status.running;
        status.sample=self.sample.len();
        self.trend.observe(status,now);
        self.status=Some(status);
        reset
    }
}

const MAX_TRACKED:usize=10_000;

#[derive(Debug,serde::Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagPage{
    epoch:u64, revision:u64, after:u64, offset:usize,
    last:bool, total_tracked:usize, rows:Vec<TagRow>,
}

#[derive(Default)]
struct Pending{
    rows:Vec<TagRow>,
    cut:Option<(u64,usize)>,
}

/// A single pull can span multiple NDJSON events. Do not expose a partially
/// received cut to filtering, row selection, drafts or clipboard export.
#[derive(Default)]
pub struct TrackedTags {
    epoch:u64,
    latest:u64,
    applied:u64,
    pending:Option<Pending>,
    last_poll:Option<Instant>,
    rows:Vec<TagRow>,
    index:HashMap<String,usize>,
}
impl TrackedTags {
    pub fn enabled(&self)->bool{self.epoch>0}
    pub fn revision(&self)->Option<(u64,u64)>{
        self.enabled().then_some((self.epoch,self.applied))
    }
    pub fn observe(&mut self,epoch:u64,revision:u64)->bool{
        let changed=epoch!=self.epoch;
        if changed{*self=Self{epoch,..Default::default()};}
        self.latest=self.latest.max(revision);
        changed
    }
    pub fn request(&mut self,now:Instant,running:bool)->Option<Value>{
        if !self.enabled()||self.pending.is_some()||self.latest<=self.applied{return None;}
        if running && self.last_poll.is_some_and(|at|now.duration_since(at)<Duration::from_millis(400)){return None;}
        self.pending=Some(Pending::default());
        self.last_poll=Some(now);
        Some(serde_json::json!({"view":"tags","epoch":self.epoch,"after":self.applied}))
    }
    pub fn receive(&mut self,page:TagPage)->Result<bool,&'static str>{
        if page.epoch!=self.epoch{return Ok(false);}
        let pending=self.pending.as_mut().ok_or("Unsolicited tag page")?;
        let cut=(page.revision,page.total_tracked);
        if page.after!=self.applied || page.revision<page.after ||
            page.total_tracked>MAX_TRACKED || page.offset!=pending.rows.len() ||
            pending.cut.is_some_and(|c|c!=cut) || page.rows.len()>48 ||
            page.rows.is_empty()&&!page.last || pending.rows.len()+page.rows.len()>page.total_tracked ||
            page.rows.iter().any(|r|r.epc.is_empty()||r.epc.len()>16384||!r.epc.bytes().all(|c|c.is_ascii_hexdigit())){
            return Err("Invalid tag view page");
        }
        pending.cut=Some(cut);
        pending.rows.extend(page.rows);
        if !page.last{return Ok(false);}
        let changes=self.pending.take().unwrap().rows;
        let distinct:HashSet<_>=changes.iter().map(|r|r.epc.as_str()).collect();
        let added=distinct.iter().filter(|epc|!self.index.contains_key(**epc)).count();
        if distinct.len()!=changes.len()||self.rows.len()+added!=page.total_tracked{
            return Err("Inconsistent tag view size");
        }
        for row in changes{
            if let Some(i)=self.index.get(&row.epc){self.rows[*i]=row;}
            else{self.index.insert(row.epc.clone(),self.rows.len());self.rows.push(row);}
        }
        self.applied=page.revision;
        Ok(true)
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    fn page(revision:u64,after:u64,offset:usize,last:bool,epc:&str)->TagPage{
        TagPage{epoch:1,revision,after,offset,last,total_tracked:2,rows:vec![
            TagRow{epc:epc.into(),antenna:None,reads:revision,rssi:None}
        ]}
    }
    #[test]fn complete_cuts_only_and_stopped_tail(){
        let mut tags=TrackedTags::default();
        let now=Instant::now();
        tags.observe(1,2);
        assert_eq!(tags.request(now,true).unwrap()["after"],0);
        assert!(!tags.receive(page(2,0,0,false,"AA")).unwrap());
        assert!(tags.rows.is_empty()&&tags.request(now,true).is_none());
        assert!(tags.receive(page(2,0,1,true,"BB")).unwrap());
        tags.observe(1,5);
        assert!(tags.request(now,true).is_none());
        assert_eq!(tags.request(now,false).unwrap()["after"],2);
        tags.receive(page(5,2,0,true,"AA")).unwrap();
        assert_eq!(tags.rows.iter().map(|t|t.reads).collect::<Vec<_>>(),[5,2]);
        tags.observe(2,0);
        assert!(!tags.receive(page(5,2,0,true,"BB")).unwrap());
        assert!(tags.rows.is_empty());
    }
    #[test]fn rejects_duplicate_and_skipped_pages(){
        let mut tags=TrackedTags::default();
        tags.observe(1,2);tags.request(Instant::now(),true);
        assert!(tags.receive(page(2,0,1,true,"BB")).is_err());
        tags.receive(page(2,0,0,false,"AA")).unwrap();
        assert!(tags.receive(page(2,0,1,true,"AA")).is_err());
        assert!(tags.rows.is_empty());
    }
}
