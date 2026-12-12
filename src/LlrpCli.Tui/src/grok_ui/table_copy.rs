//! Clipboard formats for a retained table. Never parse rendered borders or wrapped cells.
use crate::result_layout::{diff_headers,Section};

#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Format { Tsv, Markdown, Csv, Html }
impl Format {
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
            Section::Table{headers,rows}=>(headers,rows),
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
#[cfg(test)]
mod tests{
    use super::*;
    #[test]
    fn export_escapes_cells_and_keeps_identifiers(){
        let table=Section::Table{headers:vec!["ID".into(),"Value".into()],rows:vec![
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
