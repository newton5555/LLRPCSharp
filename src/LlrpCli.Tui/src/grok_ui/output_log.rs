//! Bounded plain-text corpus and block adapter for Grok scrollback search.
//! Each history emission is one block; line IDs remain stable for regex search.
use std::{collections::{VecDeque,BTreeMap},sync::Arc};
use crate::capture::Wire;
use crate::result_layout::{OutputBlock,DetailRow,Role};
use ratatui::style::Color;
pub type EntryId=u64;
const MAX_LINES:usize=2000;
const MAX_BYTES:usize=1024*1024;
const MAX_SEMANTIC_BYTES:usize=512*1024;
const MAX_SEMANTIC_BLOCKS:usize=128;
#[derive(Clone,Debug)]
struct Entry { wire:Option<Wire>, recorded:Option<u64>, id:EntryId, block:EntryId, text:String, clipped:bool, role:Role, color:Color, command:bool }
#[derive(Clone,Debug,Default)]
pub struct OutputLog {
    rows:VecDeque<Entry>,
    next:EntryId,
    bytes:usize,
    generation:u64,
    semantic:BTreeMap<EntryId,Arc<OutputBlock>>,
    semantic_bytes:usize,
}
impl OutputLog {
    /// Receipt time on this machine, independent of any reader clock.
    pub fn push_event(&mut self,source:&str,text:&str){
        let received=std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).ok()
            .map(|d|d.as_secs()).map(|t|format!("{:02}:{:02}:{:02} UTC ",t/3600%24,t/60%60,t%60)).unwrap_or_default();
        self.push(&format!("{received}[{source}] {text}"));
    }
    pub fn push(&mut self,text:&str){self.push_block(text,None);}
    pub fn push_block(&mut self,text:&str,semantic:Option<OutputBlock>){
        self.push_presented(text,semantic,None,Color::Reset,false);
    }
    pub fn push_presented(&mut self,text:&str,semantic:Option<OutputBlock>,roles:Option<&[DetailRow]>,color:Color,command:bool){
        let block=self.next+1;
        for (i,line) in text.lines().enumerate(){
            let mut end=line.len().min(16384);
            while !line.is_char_boundary(end){end-=1;}
            self.next+=1;
            self.bytes+=end;
            self.rows.push_back(Entry{wire:None,recorded:if command&&i==0{std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).ok().map(|d|d.as_secs())}else{None},id:self.next,block,text:line[..end].to_owned(),clipped:end<line.len(),
                role:roles.and_then(|r|r.get(i)).map_or(Role::Plain,|r|r.role),color,command});
            while self.rows.len()>MAX_LINES||self.bytes>MAX_BYTES{
                if let Some(e)=self.rows.pop_front(){self.bytes-=e.text.len();}
            }
        }
        // Never keep a semantic sidecar for an evicted or partial text block.
        let first=self.rows.front().map_or(self.next+1,|r|r.id);
        while self.semantic.first_key_value().is_some_and(|(&id,_)|id<first){self.evict_semantic();}
        if let Some(snapshot)=semantic{
            let cost=snapshot.retained_bytes();
            let complete=self.rows.back().is_some_and(|r|r.block==block)&&first<=block
                &&!self.rows.iter().rev().take_while(|r|r.block==block).any(|r|r.clipped);
            if complete&&cost<=MAX_SEMANTIC_BYTES{
                while self.semantic.len()>=MAX_SEMANTIC_BLOCKS||self.semantic_bytes.saturating_add(cost)>MAX_SEMANTIC_BYTES{self.evict_semantic();}
                self.semantic.insert(block,Arc::new(snapshot));self.semantic_bytes+=cost;
            }
        }
        self.generation+=1;
    }
    fn evict_semantic(&mut self){
        if let Some((_,b))=self.semantic.pop_first(){self.semantic_bytes=self.semantic_bytes.saturating_sub(b.retained_bytes());}
    }
    pub fn has_results(&self)->bool{!self.semantic.is_empty()}
    pub fn semantic_at(&self,index:usize)->Option<Arc<OutputBlock>>{
        self.semantic.get(&self.rows.get(index)?.block).cloned()
    }
    pub(crate) fn push_wire(&mut self,wire:Wire,text:&str){
        self.push(text);
        if let Some(entry)=self.rows.back_mut().filter(|e|!e.clipped && e.text==text){
            entry.wire=Some(wire);
        }
    }
    /// Borrow retained text, including large hex payloads, instead of cloning the log per paint.
    pub(crate) fn matching(&self,query:&str)->Vec<(EntryId,&str,Option<Wire>)>{
        let lower=query.to_lowercase();
        let terms=lower.split_whitespace().collect::<Vec<_>>();
        let structured=terms.iter().any(|t|matches!(*t,"tx"|"rx") || t.starts_with("type=") ||
            t.starts_with("id=") || t.starts_with("link="));
        self.rows.iter().filter(|e|{
            if terms.is_empty(){return true;}
            let Some(w)=e.wire else{return !structured && e.text.to_lowercase().contains(&lower);};
            let mut text=None;
            terms.iter().all(|&term|{
                if term=="tx"{return w.tx;}
                if term=="rx"{return !w.tx;}
                if let Some(id)=term.strip_prefix("id="){return w.id.is_some_and(|v|Ok(v)==id.parse());}
                if let Some(kind)=term.strip_prefix("type="){return w.kind.is_some_and(|v|Ok(v)==kind.parse());}
                if term.starts_with("link="){return w.link().as_deref()==Some(term);}
                text.get_or_insert_with(||e.text.to_lowercase()).contains(term)
            })
        }).map(|e|(e.id,e.text.as_str(),e.wire)).collect()
    }
    pub fn content_generation(&self)->u64{self.generation}
    pub fn iter_entries(&self)->impl Iterator<Item=(EntryId,&str)> {
        self.rows.iter().map(|e|(e.id,e.text.as_str()))
    }
    pub fn presented_entries(&self)->impl Iterator<Item=(EntryId,&str,Role,Color,bool,bool)> {
        self.rows.iter().map(|e|(e.id,e.text.as_str(),e.role,e.color,e.command,e.clipped))
    }
    /// Keep block identity available to presentation without changing the
    /// stable searchable line IDs or copying the semantic snapshots.
    pub fn presentation_blocks(&self)->impl Iterator<Item=(EntryId,EntryId,&str,Role,Color,bool,bool,Option<u64>,Option<&OutputBlock>)>{
        self.rows.iter().map(|e|(e.id,e.block,e.text.as_str(),e.role,e.color,e.command,e.clipped,e.recorded,
            if e.id==e.block{self.semantic.get(&e.block).map(Arc::as_ref)}else{None}))
    }
    pub fn len(&self)->usize{self.rows.len()}
    pub fn index_of(&self,id:EntryId)->Option<usize>{self.rows.iter().position(|e|e.id==id)}
    pub fn row(&self,index:usize)->Option<&str>{self.rows.get(index).map(|e|e.text.as_str())}
    pub fn block_at(&self,index:usize)->Option<(Self,usize,bool)>{
        let block=self.rows.get(index)?.block;
        let rows:VecDeque<_>=self.rows.iter().filter(|e|e.block==block).cloned().collect();
        let first=rows.front()?;
        let clipped=first.id!=block || rows.iter().any(|e|e.clipped);
        let selected=self.rows[index].id.saturating_sub(first.id) as usize;
        let bytes=rows.iter().map(|e|e.text.len()).sum();
        let mut semantic=BTreeMap::new();
        if !clipped{if let Some(b)=self.semantic.get(&block){semantic.insert(block,b.clone());}}
        let semantic_bytes=semantic.values().map(|b|b.retained_bytes()).sum();
        Some((Self{rows,next:self.next,bytes,generation:self.generation,semantic,semantic_bytes},selected,clipped))
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]fn tree_counts_against_existing_semantic_budget(){
        let mut b=OutputBlock::default();b.text("tree result");
        b.attach_tree(crate::protocol::TreeSnapshot{title:"Plan".into(),fields:vec![("root".into(),"x".repeat(MAX_SEMANTIC_BYTES))],truncated:false});
        let mut log=OutputLog::default();log.push_block(&b.render(80),Some(b));
        assert!(log.semantic_at(0).is_none());
        assert_eq!(log.row(0),Some("tree result"));
    }
    #[test]fn semantic_sidecars_preserve_ids_and_evict_with_text(){
        let mut b=OutputBlock::default();b.table(&["ID","Value"],vec![vec!["1".into(),"ABC".into()]]);
        let mut log=OutputLog::default();
        log.push("command");
        log.push_block(&b.render(80),Some(b.clone()));
        assert_eq!(log.index_of(2),Some(1));
        assert_eq!(*log.semantic_at(2).unwrap(),b);
        let (copy,_,clipped)=log.block_at(2).unwrap();
        assert!(!clipped);assert!(copy.semantic_at(0).is_some());
        for _ in 0..2000{log.push("later");}
        assert!(log.semantic.is_empty());assert_eq!(log.semantic_bytes,0);
        assert!(copy.semantic_at(0).is_some());
    }
    #[test]fn semantic_budget_and_partial_blocks_fall_back_to_text(){
        let mut log=OutputLog::default();
        for i in 0..140{
            let mut b=OutputBlock::default();b.text(format!("value {i}"));
            log.push_block(&b.render(80),Some(b));
        }
        assert_eq!(log.semantic.len(),MAX_SEMANTIC_BLOCKS);
        assert!(log.semantic_at(0).is_none());
        assert!(log.semantic_at(139).is_some());
        let mut b=OutputBlock::default();b.text("x".repeat(MAX_SEMANTIC_BYTES+1));
        log.push_block("large",Some(b));
        assert!(log.semantic_at(140).is_none());
        let mut b=OutputBlock::default();b.text("x");
        log.push_block(&"x".repeat(17000),Some(b));
        assert!(log.semantic_at(141).is_none());
        assert!(log.semantic_bytes<=MAX_SEMANTIC_BYTES);
    }
    #[test]fn bounded_corpus(){let mut log=OutputLog::default();for i in 0..2100{log.push(&i.to_string());}assert_eq!(log.len(),2000);assert_eq!(log.row(0),Some("100"));assert_eq!(log.index_of(101),Some(0));}
    #[test]fn block_boundaries_and_search_ids(){
        let mut log=OutputLog::default();log.push("command");log.push("header\npayload\nend");log.push("next");
        let (b,selected,clipped)=log.block_at(2).unwrap();assert_eq!(selected,1);assert!(!clipped);
        assert_eq!(b.iter_entries().collect::<Vec<_>>(),vec![(2,"header"),(3,"payload"),(4,"end")]);
    }
    #[test]fn evicted_head_and_long_line_marked(){
        let mut log=OutputLog::default();log.push(&("line\n".repeat(2001)));
        assert!(log.block_at(0).unwrap().2);
        log.push(&"a".repeat(17000));assert!(log.block_at(log.len()-1).unwrap().2);
    }
}
