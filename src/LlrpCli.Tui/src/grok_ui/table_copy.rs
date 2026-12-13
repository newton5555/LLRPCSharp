//! Clipboard formats for a retained table. Never parse rendered borders or wrapped cells.
use crate::result_layout::{diff_headers,Section};

#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Format { Tsv, Markdown, Csv, Html }
impl Format {
    pub fn copy(self,text:&str)->bool{
        #[cfg(windows)]
        if matches!(self,Self::Html|Self::Tsv){
            if cfg!(test)||std::env::var_os("LLRP_TUI_NO_SYSTEM_CLIPBOARD").is_some(){return false;}
            let markup=if self==Self::Html{text.to_owned()}else{
                let mut html=String::from("<table>");
                for line in text.lines(){
                    html.push_str(&Self::Html.line(&line.split('\t').map(str::to_owned).collect::<Vec<_>>()));
                }
                html+"</table>"
            };
            return publish(text,Some(&html_clipboard(&markup)));
        }
        super::block_viewer::copy_system(text)
    }
    pub fn name(self)->&'static str {
        match self { Self::Tsv=>"TSV",Self::Markdown=>"Markdown",Self::Csv=>"CSV",Self::Html=>"HTML" }
    }
    fn cell(self, value:&str)->String {
        match self {
            Self::Html=>value.replace('&',"&amp;").replace('<',"&lt;").replace('>',"&gt;").replace('"',"&quot;").replace(['\r','\n'],"<br>"),
            Self::Markdown=>value.replace('\\',"\\\\").replace('|',"\\|").replace(['\r','\n'],"<br>"),
            Self::Tsv|Self::Csv=>{
                let mut s=value.to_string();
                // Reader-supplied strings must not become spreadsheet formulas.
                if s.trim_start().starts_with(['=','+','-','@']) && s.parse::<f64>().is_err(){
                    s.insert(0,'\'');
                }
                if matches!(self,Self::Tsv){s.replace(['\t','\r','\n']," ")}
                else if s.contains([',','"','\r','\n']){format!("\"{}\"",s.replace('"',"\"\""))}
                else{s}
            }
        }
    }
    fn line(self,row:&[String])->String{
        let fields=row.iter().map(|s|self.cell(s)).collect::<Vec<_>>();
        match self {
            Self::Html=>format!("<tr><td>{}</td></tr>",fields.join("</td><td>")),
            Self::Markdown=>format!("| {} |",fields.join(" | ")),
            Self::Tsv=>fields.join("\t"),
            Self::Csv=>fields.join(","),
        }
    }
    pub fn export(self,section:&Section)->Option<(String,usize)>{
        let diff;
        let (headers,rows)=match section{
            Section::Table{headers,rows,..}=>(headers,rows),
            Section::Diff{rows}=>{diff=diff_headers();(&diff,rows)},
            _=>return None,
        };
        if matches!(self,Self::Html){
            let heads=headers.iter().map(|h|self.cell(h)).collect::<Vec<_>>().join("</th><th>");
            let body=rows.iter().map(|row|self.line(row)).collect::<String>();
            return Some((format!("<table><thead><tr><th>{heads}</th></tr></thead><tbody>{body}</tbody></table>"),rows.len()));
        }
        let mut lines=vec![self.line(headers)];
        if matches!(self,Self::Markdown){lines.push(self.line(&vec!["---".into();headers.len()]));}
        lines.extend(rows.iter().map(|row|self.line(row)));
        Some((lines.join("\r\n"),rows.len()))
    }
}
// CF_HTML offsets count UTF-8 bytes from the start of the complete payload.
fn html_clipboard(table:&str)->String{
    let head=|a,b,c,d|format!("Version:1.0\r\nStartHTML:{a:010}\r\nEndHTML:{b:010}\r\nStartFragment:{c:010}\r\nEndFragment:{d:010}\r\n");
    let prefix="<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
    let suffix="<!--EndFragment--></body></html>";
    // Protect identifiers and long decimal strings from Excel auto-conversion.
    let table=table.replace("<td>",r#"<td style='mso-number-format:"\@"'>"#);
    let start=head(0,0,0,0).len();
    let first=start+prefix.len();
    let end=first+table.len();
    format!("{}{prefix}{table}{suffix}",head(start,end+suffix.len(),first,end))
}

#[cfg(any(windows,test))]
fn unicode_text(text:&str)->Vec<u8>{
    // CF_UNICODETEXT is terminated UTF-16LE. A byte order mark would become data.
    text.encode_utf16().chain(std::iter::once(0)).flat_map(u16::to_le_bytes).collect()
}

#[cfg(windows)]
pub(crate) fn publish(text:&str,html:Option<&str>)->bool{
    if cfg!(test)||std::env::var_os("LLRP_TUI_NO_SYSTEM_CLIPBOARD").is_some()||text.contains('\0'){return false;}
    use winapi::um::{winbase::*,wincon::GetConsoleWindow,winuser::*};
    use std::{iter::once,ptr};
    fn allocate(bytes:&[u8])->winapi::shared::minwindef::HGLOBAL{
        // SAFETY: both callers supply non-empty, terminated buffers. GlobalAlloc
        // reserves exactly the bytes copied. A failed lock retains ownership.
        unsafe{
            let h=GlobalAlloc(GMEM_MOVEABLE,bytes.len());
            if h.is_null(){return h;}
            let dest=GlobalLock(h);
            if dest.is_null(){GlobalFree(h);return ptr::null_mut();}
            ptr::copy_nonoverlapping(bytes.as_ptr(),dest.cast(),bytes.len());
            GlobalUnlock(h);
            h
        }
    }
    let name:Vec<_>="HTML Format".encode_utf16().chain(once(0)).collect();
    let plain=unicode_text(text);
    let rich=html.map(|markup|markup.bytes().chain(once(0)).collect::<Vec<_>>());
    // SAFETY: allocate requested formats before clearing. Only successful SetClipboardData
    // calls transfer ownership to Windows. Close exactly once after a successful open.
    unsafe{
        let owner=GetConsoleWindow();
        let fmt=if rich.is_some(){RegisterClipboardFormatW(name.as_ptr())}else{CF_UNICODETEXT};
        if owner.is_null()||fmt==0{return false;}
        let a=allocate(&plain);
        let b=rich.as_deref().map_or(ptr::null_mut(),allocate);
        let mut plain_ok=false;
        let mut rich_ok=rich.is_none();
        if !a.is_null()&&(rich.is_none()||!b.is_null())&&OpenClipboard(owner)!=0{
            if EmptyClipboard()!=0{
                if rich.is_some(){rich_ok=!SetClipboardData(fmt,b).is_null();}
                plain_ok=!SetClipboardData(CF_UNICODETEXT,a).is_null();
            }
            CloseClipboard();
        }
        if !plain_ok&&!a.is_null(){GlobalFree(a);}
        if !rich_ok&&!b.is_null(){GlobalFree(b);}
        plain_ok&&rich_ok
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]
    fn plain_clipboard_preserves_exact_utf16_without_injecting_a_prefix(){
        for text in ["0000ABCD","EPC,读取次数\r\n0001,2","| EPC |","标签🧪",""]{
            let bytes=unicode_text(text);
            let mut units=bytes.chunks_exact(2).map(|b|u16::from_le_bytes([b[0],b[1]])).collect::<Vec<_>>();
            assert_eq!(units.pop(),Some(0));
            assert_eq!(String::from_utf16(&units).unwrap(),text);
        }
    }
    #[test]
    fn html_fragment_offsets_include_mixed_width_text(){
        let payload=html_clipboard("<table><tr><td>标签001</td></tr></table>");
        let bounds=payload.lines().skip(1).take(4).map(|l|l.split_once(':').unwrap().1.parse::<usize>().unwrap()).collect::<Vec<_>>();
        assert_eq!(bounds[1],payload.len());
        assert!(payload[bounds[0]..].starts_with("<html>"));
        let part=&payload[bounds[2]..bounds[3]];
        assert!(part.starts_with("<table>")&&part.ends_with("</table>")&&part.contains("标签001"));
    }
    #[test]
    fn export_escapes_cells_and_keeps_identifiers(){
        let table=Section::Table{columns:&[],headers:vec!["ID".into(),"Value".into()],rows:vec![
            vec!["001".into(),"a|b,\"c\"".into()],vec!["-42".into(),"=1+1".into()]]};
        let (md,n)=Format::Markdown.export(&table).unwrap();
        assert_eq!(n,2);
        assert_eq!(Format::Html.cell("<a&b>"),"&lt;a&amp;b&gt;");
        assert!(Format::Html.export(&table).unwrap().0.contains("<td>001</td>"));
        assert!(md.contains("| --- | --- |\r\n| 001 | a\\|b,"));
        assert!(Format::Csv.export(&table).unwrap().0.contains("001,\"a|b,\"\"c\"\"\""));
        assert!(Format::Tsv.export(&table).unwrap().0.ends_with("-42\t'=1+1"));
    }
}
