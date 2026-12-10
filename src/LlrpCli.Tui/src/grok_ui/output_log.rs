//! Bounded plain-text corpus and block adapter for Grok scrollback search.
//! Each history emission is one block; line IDs remain stable for regex search.
use std::collections::VecDeque;
pub type EntryId=u64;
const MAX_LINES:usize=2000;
const MAX_BYTES:usize=1024*1024;
#[derive(Clone,Debug)]
struct Entry { id:EntryId, block:EntryId, text:String, clipped:bool }
#[derive(Clone,Debug,Default)]
pub struct OutputLog {
    rows:VecDeque<Entry>,
    next:EntryId,
    bytes:usize,
    generation:u64,
}
impl OutputLog {
    pub fn push(&mut self,text:&str){
        let block=self.next+1;
        for line in text.lines(){
            let mut end=line.len().min(16384);
            while !line.is_char_boundary(end){end-=1;}
            self.next+=1;
            self.bytes+=end;
            self.rows.push_back(Entry{id:self.next,block,text:line[..end].to_owned(),clipped:end<line.len()});
            while self.rows.len()>MAX_LINES||self.bytes>MAX_BYTES{
                if let Some(e)=self.rows.pop_front(){self.bytes-=e.text.len();}
            }
        }
        self.generation+=1;
    }
    pub fn content_generation(&self)->u64{self.generation}
    pub fn iter_entries(&self)->impl Iterator<Item=(EntryId,&str)> {
        self.rows.iter().map(|e|(e.id,e.text.as_str()))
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
        Some((Self{rows,next:self.next,bytes,generation:self.generation},selected,clipped))
    }
}
#[cfg(test)]
mod tests {
    use super::*;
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
