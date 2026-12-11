//! Shared output layout: deterministic, plain-text, searchable, copyable.
use unicode_width::UnicodeWidthStr;
use unicode_segmentation::UnicodeSegmentation;

#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub enum Role{#[default] Plain,Heading,Warning,Error,Before,After,Payload}
#[derive(Clone,Debug,PartialEq,Eq)]
pub struct DetailRow{pub text:String,pub role:Role}
#[derive(Clone,Debug,PartialEq,Eq)]
pub enum Section{
    Text(String),
    Styled{role:Role,text:String},
    Diff{rows:Vec<Vec<String>>},
    Table{headers:Vec<String>,rows:Vec<Vec<String>>},
}
#[derive(Clone,Debug,Default,PartialEq,Eq)]
pub struct OutputBlock{sections:Vec<Section>,tree:Option<crate::protocol::TreeSnapshot>,original:Option<String>}
impl OutputBlock{
    pub fn attach_tree(&mut self,mut tree:crate::protocol::TreeSnapshot){
        tree.sanitize();
        self.tree=Some(tree);
    }
    pub fn tree(&self)->Option<&crate::protocol::TreeSnapshot>{self.tree.as_ref()}
    /// Preserve the original native/search transcript for families that
    /// previously emitted only text. UI rendering uses typed sections.
    pub fn preserve_original(&mut self,text:String){self.original=Some(text);}
    pub fn properties(&mut self,rows:Vec<Vec<String>>){self.table(&["Property","Value"],rows);}
    pub fn text(&mut self,text:impl Into<String>){self.sections.push(Section::Text(text.into()));}
    pub fn styled(&mut self,role:Role,text:impl Into<String>){
        let text=text.into();
        if let Some(original)=self.original.as_mut(){original.push('\n');original.push_str(&text);}
        self.sections.push(Section::Styled{role,text});
    }
    pub fn diff(&mut self,rows:Vec<Vec<String>>){if !rows.is_empty(){self.sections.push(Section::Diff{rows});}}
    pub fn table(&mut self,headers:&[&str],rows:Vec<Vec<String>>){
        if !rows.is_empty(){self.sections.push(Section::Table{headers:headers.iter().map(|s|s.to_string()).collect(),rows});}
    }
    pub fn prepend_text(&mut self,text:String){
        if let Some(original)=self.original.as_mut(){*original=format!("{text}\n{original}");}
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
                Section::Table{headers,rows}=>{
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
                Section::Table{headers,rows}=>{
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
                Section::Table{headers,rows}=>(table(headers,rows,width),Role::Plain,true),
            };
            let aligned=tabular&&lines.get(1).is_some_and(|s|!s.is_empty()&&s.chars().all(|c|matches!(c,'-'|'+')));
            for (i,line) in lines.into_iter().enumerate(){
                let role=if aligned&&i<2{Role::Heading}else{role};
                out.extend(line.split('\n').map(|s|DetailRow{text:s.into(),role}));
            }
        }
        out
    }
    /// Main-console display, independent of the width at which the original
    /// searchable transcript was captured. Keep the full values and use
    /// aligned columns when they fit; otherwise render labeled records.
    pub fn console_rows(&self,width:usize)->Vec<DetailRow>{
        let mut out=Vec::new();
        for section in &self.sections{
            let rows=match section{
                Section::Text(text)=>text.split('\n').map(|s|DetailRow{text:s.into(),role:Role::Plain}).collect(),
                Section::Styled{role,text}=>text.split('\n').map(|s|DetailRow{text:s.into(),role:*role}).collect(),
                Section::Table{headers,rows}=>console_table(headers,rows,width),
                Section::Diff{rows}=>{
                    let mut result=Vec::new();
                    for row in rows{
                        if row.len()!=3{for value in row{result.push(DetailRow{text:cell(value),role:Role::Plain});}continue;}
                        result.push(DetailRow{text:format!("Field: {}",cell(&row[0])),role:Role::Heading});
                        result.push(DetailRow{text:format!("- Before: {}",cell(&row[1])),role:Role::Before});
                        result.push(DetailRow{text:format!("+ After: {}",cell(&row[2])),role:Role::After});
                    }
                    result
                },
            };
            if !rows.is_empty(){
                if !out.is_empty()&&matches!(section,Section::Table{..}|Section::Diff{..})
                    && !out.last().is_some_and(|r:&DetailRow|r.text.is_empty()){
                    out.push(DetailRow{text:String::new(),role:Role::Plain});
                }
                out.extend(rows);
            }
        }
        out
    }
    /// Expanded semantic display, without altering the original transcript.
    /// All color roles come from typed sections, never from guessing text.
    pub fn detail_rows(&self,width:usize)->Vec<DetailRow>{
        let mut out=Vec::new();
        let mut push=|text:String,role:Role|{
            if text.is_empty(){out.push(DetailRow{text,role});}
            else{out.extend(text.split('\n').map(|line|DetailRow{text:line.into(),role}));}
        };
        for section in &self.sections{
            match section{
                Section::Text(text)=>push(text.clone(),Role::Plain),
                Section::Styled{role,text}=>push(text.clone(),*role),
                Section::Table{headers,rows}=>{
                    let lines=table(headers,rows,width);
                    let aligned=lines.get(1).is_some_and(|s|s.chars().all(|c|matches!(c,'-'|'+')));
                    for (i,line) in lines.into_iter().enumerate(){push(line,if aligned&&i<2{Role::Heading}else{Role::Plain});}
                },
                Section::Diff{rows}=>{
                    for r in rows{
                        if r.len()!=3{for v in r{push(cell(v),Role::Plain);}continue;}
                        push(format!("Field: {}",cell(&r[0])),Role::Heading);
                        push(format!("- Before: {}",cell(&r[1])),Role::Before);
                        push(format!("+ After: {}",cell(&r[2])),Role::After);
                        push(String::new(),Role::Plain);
                    }
                },
            }
        }
        out
    }

}
fn diff_headers()->Vec<String>{["Field","Before","After"].into_iter().map(str::to_owned).collect()}
fn row_bytes(rows:&Vec<Vec<String>>)->usize{
    use std::mem::size_of;
    rows.capacity().saturating_mul(size_of::<Vec<String>>())
        .saturating_add(rows.iter().map(|r|r.capacity().saturating_mul(size_of::<String>()).saturating_add(r.iter().map(String::capacity).sum::<usize>())).sum::<usize>())
}
fn cell(s:&str)->String{s.chars().map(|c|if c.is_control(){' '}else{c}).collect()}
/// Width-aware console table. Keep identifiers/text left-aligned, and only
/// explicitly numeric columns right-aligned (an all-digit EPC is still text).
fn console_table(headers:&[String],rows:&[Vec<String>],width:usize)->Vec<DetailRow>{
    let n=headers.len();
    if n==0{return vec![];}
    let values:Vec<Vec<String>>=rows.iter().map(|r|(0..n).map(|i|cell(r.get(i).map_or("",String::as_str))).collect()).collect();
    let clean_headers:Vec<String>=headers.iter().map(|h|cell(h)).collect();
    let mut sizes:Vec<usize>=clean_headers.iter().map(|h|h.width()).collect();
    for row in &values{for (size,v) in sizes.iter_mut().zip(row){*size=(*size).max(v.width());}}
    let numeric:Vec<bool>=clean_headers.iter().map(|h|matches!(h.to_ascii_lowercase().as_str(),
        "reads"|"count"|"antenna"|"ant"|"rssi"|"rate"|"reads/s"|"length"|"size"|"port"|"words"|"total"|"index"|"frequency (mhz)"|"power (dbm)"|"offset (db)"|"mode id"|"seen")).collect();
    // Allocate width before rendering. Wrap inside each cell, never across
    // column boundaries. Extremely narrow views use lossless records.
    let min:Vec<usize>=sizes.iter().map(|s|(*s).clamp(1,8)).collect();
    let separators=(n-1)*3;
    if min.iter().sum::<usize>()+separators>width{
        let mut result=Vec::new();
        for (i,row) in values.iter().enumerate(){
            if i>0{result.push(DetailRow{text:String::new(),role:Role::Plain});}
            for (h,v) in clean_headers.iter().zip(row){
                result.push(DetailRow{text:format!("{h}: {v}"),role:Role::Plain});
            }
        }
        return result;
    }
    for s in &mut sizes{*s=(*s).clamp(1,96);}
    let budget=width.saturating_sub(separators);
    // Reduce the widest excess first. Complexity is bounded by the 96-cell cap.
    let mut sum=sizes.iter().sum::<usize>();
    while sum>budget{
        let Some(i)=(0..n).filter(|i|sizes[*i]>min[*i]).max_by_key(|i|sizes[*i]-min[*i]) else{break;};
        sizes[i]-=1;sum-=1;
    }
    let render_row=|row:&[String],role:Role|{
        let cells:Vec<Vec<String>>=row.iter().zip(&sizes).map(|(s,&w)|wrap_cell(s,w)).collect();
        let lines=cells.iter().map(Vec::len).max().unwrap_or(1);
        (0..lines).map(|line|{
            let parts=(0..n).map(|i|{
                let s=cells[i].get(line).map_or("",String::as_str);
                let pad=" ".repeat(sizes[i].saturating_sub(s.width()));
                if numeric[i]{format!("{pad}{s}")}else if i+1==n{s.to_owned()}else{format!("{s}{pad}")}
            }).collect::<Vec<_>>();
            DetailRow{text:parts.join(" | "),role}
        }).collect::<Vec<_>>()
    };
    let mut out=render_row(&clean_headers,Role::Heading);
    out.push(DetailRow{text:sizes.iter().map(|s|"-".repeat(*s)).collect::<Vec<_>>().join("-+-"),role:Role::Heading});
    for row in &values{out.extend(render_row(row,Role::Plain));}
    out
}
fn wrap_cell(text:&str,width:usize)->Vec<String>{
    let mut lines=vec![];
    let mut current=String::new();
    let mut used=0;
    for g in text.graphemes(true){
        let w=g.width();
        if used+w>width&&!current.is_empty(){lines.push(std::mem::take(&mut current));used=0;}
        current.push_str(g);used+=w;
    }
    lines.push(current);lines
}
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
    #[test]fn console_table_adapts_to_width_without_altering_native_transcript(){
        let mut b=OutputBlock::default();
        b.table(&["EPC","Reads"],vec![vec!["001234567890".into(),"3".into()],vec!["000000000001".into(),"100".into()]]);
        let original=b.render(80);
        let wide=b.console_rows(80);
        assert!(wide.iter().any(|r|r.text=="001234567890 |     3"));
        let narrow=b.console_rows(12);
        assert!(narrow.iter().any(|r|r.text=="EPC: 001234567890"));
        assert!(narrow.iter().any(|r|r.text=="Reads: 100"));
        assert_eq!(original,b.render(80));
    }
    #[test]fn console_multiline_cells_keep_columns_and_full_values(){
        let mut b=OutputBlock::default();
        b.table(&["Property","Value"],vec![vec!["endpoint".into(),"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".into()]]);
        let rows=b.console_rows(30);
        assert!(rows.iter().all(|r|r.text.width()<=30));
        let values=rows.iter().filter(|r|r.role==Role::Plain).map(|r|r.text.split_once(" | ").unwrap().1).collect::<Vec<_>>().concat();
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
