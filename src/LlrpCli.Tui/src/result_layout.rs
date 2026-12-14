//! Shared output layout: deterministic, plain-text, searchable, copyable.
use unicode_width::UnicodeWidthStr;


#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub enum Role{#[default] Plain,Heading,Metadata,Warning,Error,Before,After,Payload}
#[derive(Clone,Debug,PartialEq,Eq)]
pub struct DetailRow{pub text:String,pub role:Role}
/// Semantic roles are supplied by the producer, independent of display labels.
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Column { Text, Number, ResourceId, Epc, Reads }
impl Column {
    pub fn numeric(self)->bool{matches!(self,Self::Number|Self::ResourceId|Self::Reads)}
    fn sort_key(columns:&[Self])->Option<(usize,Self)>{
        [Self::Reads,Self::ResourceId,Self::Epc,Self::Number].into_iter()
            .find_map(|key|columns.iter().position(|c|*c==key).map(|i|(i,key)))
    }
}
// Compare decimal cells without losing precision on u64 counters. Leading
// zeros in EPCs remain significant. Missing values always follow measured ones.
fn decimal(value:&str)->Option<(bool,usize,&str,&str)>{
    let digits=value.strip_prefix('-').unwrap_or(value);
    let (whole,fraction)=digits.split_once('.').unwrap_or((digits,""));
    if whole.is_empty()||!whole.bytes().chain(fraction.bytes()).all(|b|b.is_ascii_digit()){return None;}
    let whole=whole.trim_start_matches('0');
    let fraction=fraction.trim_end_matches('0');
    let negative=value.starts_with('-')&&(!whole.is_empty()||!fraction.is_empty());
    Some((negative,whole.len(),whole,fraction))
}
fn compare_cells(key:Column,a:Option<&String>,b:Option<&String>)->std::cmp::Ordering{
    use std::cmp::Ordering::*;
    let value=|v:&String|!v.is_empty()&&v!="-"&&v!="—";
    let a=a.filter(|s|value(s));
    let b=b.filter(|s|value(s));
    if key==Column::Epc{return b.is_some().cmp(&a.is_some()).then(a.cmp(&b));}
    let x=a.and_then(|s|decimal(s));
    let y=b.and_then(|s|decimal(s));
    let (Some(x),Some(y))=(x,y) else{return y.is_some().cmp(&x.is_some());};
    let order=match (x.0,y.0){
        (true,false)=>Less,(false,true)=>Greater,
        (true,true)=>y.cmp(&x),(false,false)=>x.cmp(&y),
    };
    if key==Column::Reads{order.reverse()}else{order}
}
#[derive(Clone,Debug,PartialEq,Eq)]
pub enum Section{
    Text(String),
    Styled{role:Role,text:String},
    Diff{rows:Vec<Vec<String>>},
    Table{columns:&'static [Column],headers:Vec<String>,rows:Vec<Vec<String>>},
}
#[derive(Clone,Debug,Default,PartialEq,Eq)]
pub struct OutputBlock{pub(crate) preview_end:Option<usize>,pub(crate) sections:Vec<Section>,tree:Option<crate::protocol::TreeSnapshot>,original:Option<String>}
impl OutputBlock{
    pub fn attach_tree(&mut self,mut tree:crate::protocol::TreeSnapshot){
        tree.sanitize();
        self.tree=Some(tree);
    }
    pub fn tree(&self)->Option<&crate::protocol::TreeSnapshot>{self.tree.as_ref()}
    /// Preserve the original native/search transcript for families that
    /// previously emitted only text. UI rendering uses typed sections.
    pub fn preserve_original(&mut self,text:String){self.original=Some(text);}
    pub fn properties(&mut self,rows:Vec<Vec<String>>){
        use crate::locale::{tr,Key};
        self.table(&[tr(Key::Property),tr(Key::Value)],rows);
    }
    pub fn text(&mut self,text:impl Into<String>){self.sections.push(Section::Text(text.into()));}
    pub fn styled(&mut self,role:Role,text:impl Into<String>){
        let text=text.into();
        if let Some(original)=self.original.as_mut(){original.push('\n');original.push_str(&text);}
        self.sections.push(Section::Styled{role,text});
    }
    pub fn diff(&mut self,rows:Vec<Vec<String>>){if !rows.is_empty(){self.sections.push(Section::Diff{rows});}}
    pub fn table(&mut self,headers:&[&str],rows:Vec<Vec<String>>){
        self.typed_table(&[],headers,rows);
    }
    pub fn typed_table(&mut self,columns:&'static [Column],headers:&[&str],rows:Vec<Vec<String>>){
        debug_assert!(columns.is_empty()||columns.len()==headers.len());
        if !rows.is_empty(){self.sections.push(Section::Table{columns,headers:headers.iter().map(|s|s.to_string()).collect(),rows});}
    }
    pub fn prepend_text(&mut self,text:String){
        if let Some(original)=self.original.as_mut(){*original=format!("{text}\n{original}");}
        if let Some(end)=&mut self.preview_end{*end+=1;}
        self.sections.insert(0,Section::Styled{role:Role::Error,text});
    }
    /// Sanitize before retaining, not only when painting.
    pub fn sanitize(&mut self,token:Option<&str>){
        // An authorization preview must never leave a second tree copy.
        if token.is_some(){self.tree=None;}
        let clean=|s:&mut String|{
            if let Some(t)=token.filter(|t|!t.is_empty()){*s=s.replace(t,"[handled by console]");}
            *s=crate::clean_history(s);
        };
        if let Some(original)=self.original.as_mut(){clean(original);}
        for section in &mut self.sections{
            match section{
                Section::Text(s)|Section::Styled{text:s,..}=>clean(s),
                Section::Diff{rows}=>{for r in rows{for v in r{clean(v);}}},
                Section::Table{headers,rows,..}=>{
                    for h in headers{clean(h);}
                    for r in rows{for v in r{clean(v);}}
                }
            }
        }
    }
    /// Conservative allocation estimate, including nested vector storage.
    pub fn retained_bytes(&self)->usize{
        use std::mem::size_of;
        let mut bytes=self.sections.capacity().saturating_mul(size_of::<Section>());
        for section in &self.sections{
            bytes=bytes.saturating_add(match section{
                Section::Text(s)|Section::Styled{text:s,..}=>s.capacity(),
                Section::Diff{rows}=>row_bytes(rows),
                Section::Table{headers,rows,..}=>{
                    headers.capacity().saturating_mul(size_of::<String>())
                        .saturating_add(headers.iter().map(String::capacity).sum::<usize>())
                        .saturating_add(row_bytes(rows))
                }
            });
        }
        bytes.saturating_add(self.tree.as_ref().map_or(0,|t|t.retained_bytes())).saturating_add(self.original.as_ref().map_or(0,String::capacity))
    }
    pub fn render(&self,width:usize)->String{
        self.inline_rows(width).iter().map(|r|r.text.as_str()).collect::<Vec<_>>().join("\n")
    }
    /// Exactly the original transcript, with roles carried beside the text.
    pub fn inline_rows(&self,width:usize)->Vec<DetailRow>{
        if let Some(original)=&self.original{
            return original.split('\n').enumerate().map(|(i,s)|DetailRow{text:s.into(),role:if i==0{Role::Heading}else{Role::Plain}}).collect();
        }
        let mut out=Vec::new();
        for section in &self.sections{
            let (lines,role,tabular)=match section{
                Section::Text(text)=>(vec![text.clone()],Role::Plain,false),
                Section::Styled{role,text}=>(vec![text.clone()],*role,false),
                Section::Diff{rows}=>(table(&diff_headers(),rows,width),Role::Plain,true),
                Section::Table{headers,rows,..}=>(table(headers,rows,width),Role::Plain,true),
            };
            let aligned=tabular&&lines.get(1).is_some_and(|s|!s.is_empty()&&s.chars().all(|c|matches!(c,'-'|'+')));
            for (i,line) in lines.into_iter().enumerate(){
                let role=if aligned&&i<2{Role::Heading}else{role};
                out.extend(line.split('\n').map(|s|DetailRow{text:s.into(),role}));
            }
        }
        out
    }
    /// Extract one contiguous byte group from semantic payload rows. Reject
    /// missing offsets, non-byte payloads and metadata instead of copying fragments.
    pub fn hex_at(&self,index:usize)->Option<String>{
        let payload=|i:usize|matches!(self.sections.get(i),Some(Section::Styled{role:Role::Payload,..}));
        if !payload(index){return None;}
        let mut start=index;
        while start>0&&payload(start-1){start-=1;}
        let mut bytes=String::new();
        for section in &self.sections[start..]{
            let Section::Styled{role:Role::Payload,text}=section else{break};
            let (offset,data)=text.split_once("  ")?;
            if usize::from_str_radix(offset,16).ok()?!=bytes.len()/2{return None;}
            for pair in data.split(' '){
                if pair.len()!=2||!pair.bytes().all(|b|b.is_ascii_hexdigit()){return None;}
                bytes.push_str(pair);
            }
        }
        Some(bytes)
    }
    pub fn sortable(&self)->bool{
        self.sections.iter().any(|section|matches!(section,Section::Table{columns,rows,..}
            if rows.len()>1&&Column::sort_key(columns).is_some()))
    }
    /// Sort a temporary viewer projection. Never reorder the canonical corpus.
    pub fn sorted(&self)->Self{
        let mut view=self.clone();
        for section in &mut view.sections{
            let Section::Table{columns,rows,..}=section else{continue};
            let Some((i,key))=Column::sort_key(columns) else{continue};
            rows.sort_by(|a,b|compare_cells(key,a.get(i),b.get(i)));
        }
        view
    }
    pub fn prose(section:&Section)->Vec<DetailRow>{
        match section{
            Section::Table{..}=>Vec::new(),
                Section::Text(text)=>text.split('\n').map(|s|DetailRow{text:s.into(),role:Role::Plain}).collect(),
                Section::Styled{role,text}=>text.split('\n').map(|s|DetailRow{text:s.into(),role:*role}).collect(),
                Section::Diff{rows}=>{
                    let mut result=Vec::new();
                    for row in rows{
                        if row.len()!=3{for value in row{result.push(DetailRow{text:cell(value),role:Role::Plain});}continue;}
                        result.push(DetailRow{text:format!("{}: {}",msg!(Field),cell(&row[0])),role:Role::Heading});
                        result.push(DetailRow{text:msg!(BeforeRow,cell(&row[1])),role:Role::Before});
                        result.push(DetailRow{text:msg!(AfterRow,cell(&row[2])),role:Role::After});
                    }
                    result
                },
        }
    }
    /// Expanded semantic display, without altering the original transcript.
    /// All color roles come from typed sections, never from guessing text.
    pub fn detail_rows(&self,width:usize)->Vec<DetailRow>{
        self.indexed_detail(width).0
    }
    // Index display rows by source section, including header/rule and wrapped continuations.
    pub fn indexed_detail(&self,width:usize)->(Vec<DetailRow>,Vec<usize>){
        let mut out=Vec::new();
        let mut indices=Vec::new();
        for (index,section) in self.sections.iter().enumerate(){
        let mut push=|text:String,role:Role|{
            if text.is_empty(){out.push(DetailRow{text,role});}
            else{out.extend(text.split('\n').map(|line|DetailRow{text:line.into(),role}));}
        };

            match section{
                Section::Text(text)=>push(text.clone(),Role::Plain),
                Section::Styled{role,text}=>push(text.clone(),*role),
                Section::Table{headers,rows,columns}=>{
                    let ascii=crate::grok_ui::terminal_caps::TerminalCaps::detect().ascii;
                    for line in crate::grok_ui::cell_table::result(headers,rows,width,ascii,columns){
                        push(line.plain(),Role::Plain);
                    }
                },
                Section::Diff{rows} if width>=54 && rows.iter().all(|r|r.len()==3)=>{
                    let ascii=crate::grok_ui::terminal_caps::TerminalCaps::detect().ascii;
                    for line in crate::grok_ui::cell_table::grid(&diff_headers(),rows,width,ascii,false){
                        push(line.plain(),Role::Plain);
                    }
                },
                Section::Diff{rows}=>{
                    for r in rows{
                        if r.len()!=3{for v in r{push(cell(v),Role::Plain);}continue;}
                        push(format!("{}: {}",msg!(Field),cell(&r[0])),Role::Heading);
                        push(msg!(BeforeRow,cell(&r[1])),Role::Before);
                        push(msg!(AfterRow,cell(&r[2])),Role::After);
                        push(String::new(),Role::Plain);
                    }
                },
            }
            indices.resize(out.len(),index);
        }
        (out,indices)
    }

}
pub(crate) fn diff_headers()->Vec<String>{[msg!(Field),msg!(Before),msg!(After)].into_iter().map(str::to_owned).collect()}
fn row_bytes(rows:&Vec<Vec<String>>)->usize{
    use std::mem::size_of;
    rows.capacity().saturating_mul(size_of::<Vec<String>>())
        .saturating_add(rows.iter().map(|r|r.capacity().saturating_mul(size_of::<String>()).saturating_add(r.iter().map(String::capacity).sum::<usize>())).sum::<usize>())
}
fn cell(s:&str)->String{s.chars().map(|c|if c.is_control(){' '}else{c}).collect()}
fn table(headers:&[String],rows:&[Vec<String>],width:usize)->Vec<String>{
    let n=headers.len();
    if n==0{return vec![];}
    let mut sizes:Vec<usize>=headers.iter().map(|s|s.width()).collect();
    let values:Vec<Vec<String>>=rows.iter().map(|r|(0..n).map(|i|cell(r.get(i).map_or("",String::as_str))).collect()).collect();
    for row in &values{for (size,value) in sizes.iter_mut().zip(row){*size=(*size).max(value.width());}}
    let total=sizes.iter().sum::<usize>()+(n-1)*3;
    // Never truncate identifiers, paths, payloads, or other semantic values to fit.
    // A narrow terminal gets key/value records instead of a horizontally overflowing table.
    if total>width||sizes.iter().any(|w|*w>96){
        let mut out=Vec::new();
        for (i,row) in values.iter().enumerate(){
            if i>0{out.push(String::new());}
            for (h,v) in headers.iter().zip(row){out.push(format!("{h}: {v}"));}
        }
        return out;
    }
    let format_row=|row:&[String]|row.iter().enumerate().map(|(i,s)|
        if i+1==n{s.clone()}else{format!("{s}{}", " ".repeat(sizes[i].saturating_sub(s.width())))}
    ).collect::<Vec<_>>().join(" | ");
    let mut out=vec![format_row(headers),sizes.iter().map(|w|"-".repeat(*w)).collect::<Vec<_>>().join("-+-")];
    out.extend(values.iter().map(|r|format_row(r)));
    out
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn typed_sort_preserves_precision_and_places_unknowns_last(){
        for header in ["Power","功率"]{
            let mut b=OutputBlock::default();
            let values=["-","10.20","-2.05","2","-10","2.000","-2.5","0","-0.00","N/A"];
            b.typed_table(&[Column::Number],&[header],values.map(|x|vec![x.to_string()]).into());
            let view=b.sorted();
            let Section::Table{rows,..}=&view.sections[0] else{panic!()};
            assert_eq!(rows.iter().map(|r|r[0].as_str()).collect::<Vec<_>>(),["-10","-2.5","-2.05","0","-0.00","2","2.000","10.20","-","N/A"]);
            assert_ne!(view,b);
        }
        let mut b=OutputBlock::default();
        b.typed_table(&[Column::Reads],&["读取次数"],vec![vec![],vec!["18446744073709551614".into()],vec!["18446744073709551615".into()]]);
        let Section::Table{rows,..}=&b.sorted().sections[0] else{panic!()};
        assert_eq!(rows[0][0],u64::MAX.to_string());assert!(rows[2].is_empty());
    }
    #[test]fn hex_copy_stops_at_section_and_checks_offsets(){
        let mut b=OutputBlock::default();
        b.styled(Role::Payload,"0000  00 FF");
        b.styled(Role::Payload,"0002  AA");
        b.text("RX");
        b.styled(Role::Payload,"0010  BB");
        assert_eq!(b.hex_at(1).as_deref(),Some("00FFAA"));
        assert_eq!(b.hex_at(3),None);
    }
    #[test]fn console_multiline_cells_keep_columns_and_full_values(){
        let mut b=OutputBlock::default();
        b.table(&["Property","Value"],vec![vec!["endpoint".into(),"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".into()]]);
        let Section::Table{headers,rows,..}=&b.sections[0] else{panic!()};
        let lines=crate::grok_ui::cell_table::result(headers,rows,30,true,&[]);
        assert!(lines.iter().all(|l|l.cells.iter().all(|(x,v)|x+v.width()<=30)));
        let values=lines.iter().filter(|l|!l.rule&&!l.heading).map(|l|l.plain()).map(|s|s.split('|').nth(2).unwrap().trim().to_owned()).collect::<String>();
        assert_eq!(values,"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");
    }
    #[test]fn inline_roles_preserve_exact_transcript_and_blank_lines(){
        let mut b=OutputBlock::default();
        b.styled(Role::Heading,"Title");
        b.text("alpha\n\n");
        b.diff(vec![vec!["x".into(),"1".into(),"2".into()]]);
        let rows=b.inline_rows(80);
        assert_eq!(b.render(80),"Title\nalpha\n\n\nField | Before | After\n------+--------+------\nx     | 1      | 2");
        assert_eq!(rows[0].role,Role::Heading);
        assert_eq!(rows[4].role,Role::Heading);
        assert!(b.inline_rows(5).iter().any(|r|r.text=="Before: 1"));
    }
    #[test]fn tree_is_budgeted_sanitized_and_excluded_on_confirmation(){
        let mut b=OutputBlock::default();b.text("result");
        let cost=b.retained_bytes();
        b.attach_tree(crate::protocol::TreeSnapshot{title:"Plan".into(),fields:vec![("path".into(),"value\x1b".into())],truncated:true});
        assert!(b.retained_bytes()>cost);
        assert_eq!(b.tree().unwrap().fields[0].1,"value ");
        assert!(b.tree().unwrap().truncated);
        assert_eq!(b.render(80),"result");
        b.sanitize(Some("TOKEN"));
        assert!(b.tree().is_none());
    }
    #[test]fn typed_diff_preserves_native_table_and_marks_expanded_values(){
        let mut b=OutputBlock::default();
        b.diff(vec![vec!["keepalive".into(),"1000".into(),"5000".into()],vec!["optional".into(),"<missing>".into(),"null".into()]]);
        assert!(b.render(80).starts_with("Field"));
        let wide=b.detail_rows(100);
        assert!(wide.iter().any(|r|r.text.contains("keepalive")&&r.text.contains("5000")));
        let rows=b.detail_rows(20);
        assert!(rows.iter().any(|r|r.role==Role::Before&&r.text=="- Before: <missing>"));
        assert!(rows.iter().any(|r|r.role==Role::After&&r.text=="+ After: 5000"));
        assert!(rows.iter().any(|r|r.text=="+ After: null"));
    }
    #[test]fn role_sections_and_diff_are_sanitized(){
        let mut b=OutputBlock::default();
        b.styled(Role::Warning,"risk SECRET");
        b.diff(vec![vec!["x".into(),"SECRET".into(),"2".into()]]);
        b.sanitize(Some("SECRET"));
        assert!(!b.render(80).contains("SECRET"));
        assert!(b.detail_rows(40).iter().any(|r|r.role==Role::Warning));
        assert!(!b.detail_rows(40).iter().any(|r|r.text.contains("SECRET")));
    }
    #[test]fn semantic_redaction_covers_cells_and_text_before_retention(){
        let token="A".repeat(64);
        let mut b=OutputBlock::default();
        b.text(format!("preview {token}"));
        b.table(&["Value"],vec![vec![format!("{token}\x1b")]]);
        b.sanitize(Some(&token));
        let text=b.render(80);
        assert!(!text.contains(&token));assert!(!text.contains('\x1b'));
        assert!(text.contains("[handled by console]"));
    }
    #[test]fn typed_result_retains_table_until_render(){
        use crate::protocol::ResultData;
        let data=ResultData::TagTargets{total:0,candidates:vec![],live:false};
        let block=data.output_block();
        assert_eq!(block.render(80),data.display_text(80));
        assert_eq!(block.clone(),block);
        let mut b=OutputBlock::default();
        b.table(&["ID","Value"],vec![vec!["1".into(),"ABCD".into()]]);
        assert!(matches!(&b.sections[0],Section::Table{..}));
        assert!(b.render(80).contains("1  | ABCD"));
        assert!(b.render(5).contains("Value: ABCD"));
    }
    #[test]fn table_aligns_unicode_and_falls_back_without_losing_data(){
        let mut b=OutputBlock::default();
        b.text("Result");b.table(&["ID","Value"],vec![vec!["1".into(),"??".into()],vec!["20".into(),"ABCD".into()]]);
        assert!(b.render(80).contains("1  | ??"));
        let narrow=b.render(5);
        assert!(narrow.contains("ID: 1"));assert!(narrow.contains("Value: ??"));assert!(narrow.contains("Value: ABCD"));
    }
    #[test]fn cells_do_not_inject_terminal_controls_or_rows(){
        let mut b=OutputBlock::default();b.table(&["Value"],vec![vec!["A\nB\x1b".into()]]);
        assert!(!b.render(80).contains('\x1b'));assert!(b.render(80).contains("A B "));
    }
}
