use crate::protocol::{CommandMetadata,ResultData};
use std::{collections::{BTreeMap,BTreeSet},time::{Duration,Instant}};
const CACHE_TTL:Duration=Duration::from_secs(30);
const CACHE_VALUES:usize=256;
pub const CANDIDATE_LIMIT:usize=128;

#[derive(Default)]
pub struct ParameterCompletion{
    pub operations:Vec<CommandMetadata>,
    pub simulated:bool,
    connected:bool,
    cache:BTreeMap<String,(Instant,Vec<String>)>,
}
impl ParameterCompletion{
    pub fn connection(&mut self,connected:bool){
        self.connected=connected;
        self.cache.clear();
    }
    /// Resolve only catalog tokens. Never include argument values in recovery hints.
    pub fn command_path(&self, draft:&str)->Option<&str>{
        self.operations.iter().flat_map(|op| {
            std::iter::once(&op.path).chain(&op.aliases).map(move |path|(op,path))
        }).filter(|(_,path)|{
            let mut words=draft.split_whitespace();
            path.split_whitespace().all(|part|words.next().is_some_and(|w|w.eq_ignore_ascii_case(part)))
        }).max_by_key(|(_,path)|path.split_whitespace().count()).map(|(op,_)|op.path.as_str())
    }
    pub fn annotate_hints(&self,base:&BTreeMap<String,String>)->BTreeMap<String,String>{
        let mut hints=base.clone();
        if crate::locale::chinese(){
            for (path,hint) in &mut hints{
                let label=if path.starts_with('/'){crate::locale::description(path)}
                    else if self.simulated{crate::locale::simulation_description(path)}else{None};
                if let Some(zh)=label{*hint=zh.into();}
            }
        }
        for op in &self.operations{
            let unavailable=op.requires_connection&&!self.connected;
            let risk=match op.risk_policy.as_str(){"review"=>msg!(ReviewRisk),"strong"=>msg!(StrongRisk),"dynamic"=>msg!(ContextRisk),_=>""};
            for path in std::iter::once(&op.path).chain(op.aliases.iter()){
                if let Some(hint)=hints.get_mut(path){
                    if crate::locale::chinese(){
                        if let Some(zh)=crate::locale::description(&op.path){
                            let usage=if op.usage.is_empty(){hint.split_once("; ").map(|(usage,_)|usage)}else{Some(op.usage.as_str())};
                            *hint=usage.map_or_else(||zh.into(),|syntax|format!("{syntax} · {zh}"));
                        }
                    }
                    *hint=format!("{}{}{}",if unavailable{msg!(ConnectFirst)}else{""},risk,hint);
                }
            }
        }
        hints
    }
    pub fn observe(&mut self,data:&ResultData){
        for (source,values) in data.completion_sources(){
            self.store(source,values);
        }
    }
    fn store(&mut self,source:&str,values:Vec<String>){
        // Local plan and definition trees are valid even without a reader.
        // All device observations remain connection scoped.
        if !self.connected&&!matches!(source,"plan-path"|"rospec-draft-path"|"accessspec-draft-path"){return;}
        let mut seen=BTreeSet::new();
        let values=values.into_iter().filter(|v|!v.is_empty()&&v.len()<=1024
            &&!v.chars().any(|c|c.is_control()||c.is_whitespace()||matches!(c,'"'|'\''))
            &&seen.insert(v.to_ascii_lowercase())).take(CACHE_VALUES).collect();
        self.cache.insert(source.into(),(Instant::now(),values));
    }
    pub fn expire(&mut self)->bool{
        let before=self.cache.len();
        self.cache.retain(|_,(at,_)|at.elapsed()<CACHE_TTL);
        self.cache.len()!=before
    }
    pub fn dispatched(&mut self){
        // Conservative: observations of mutable resource state are no longer current after dispatch.
        for source in ["rospec-id","accessspec-id","gpo-port","tag-selector","plan-path","rospec-draft-path","accessspec-draft-path"]{self.cache.remove(source);}
    }
    #[cfg(test)]
    pub fn candidates(&self,text:&str)->Vec<(String,String)>{self.candidates_with_suffix(text,"")}
    pub fn candidates_with_suffix(&self,text:&str,suffix:&str)->Vec<(String,String)>{
        self.completion_context(text,suffix).1
    }
    pub fn question(&self,text:&str)->Option<crate::grok_ui::question::Question>{
        if !text.ends_with(char::is_whitespace)||text.chars().any(char::is_control)
            ||text.split_whitespace().any(|t|matches!(t.to_ascii_lowercase().as_str(),"--confirm"|"--authorize"|"--yes")){return None;}
        let (parameter,_)=self.completion_context(text,"");
        crate::grok_ui::question::Question::new(text,parameter?,self.command_path(text)?)
    }
    fn completion_context(&self,text:&str,suffix:&str)->(Option<crate::protocol::ParameterMetadata>,Vec<(String,String)>){
        if text.contains(['"','\'','\n','\r']){return (None,vec![]);}
        let lower=text.to_ascii_lowercase();
        let Some((op,path))=self.operations.iter().flat_map(|op|std::iter::once(&op.path).chain(op.aliases.iter()).map(move |p|(op,p)))
            .filter(|(_,p)|lower.starts_with(&format!("{} ",p.to_ascii_lowercase()))).max_by_key(|(_,p)|p.len()) else{return (None,vec![]);};
        if op.requires_connection&&!self.connected{return (None,vec![]);}
        let rest=&text[path.len()+1..];
        let start=rest.rfind(char::is_whitespace).map_or(0,|i|i+1);
        let before=&rest[..start];
        let prefix=&rest[start..];
        let mut seen=BTreeSet::new();
        let mut positional=0;
        let mut first=None;
        let mut waiting=None;
        for token in before.split_whitespace(){
            if waiting.take().is_some(){if token.starts_with("--"){return (None,vec![]);}continue;}
            if token.starts_with("--"){
                let Some(parameter)=op.parameters.iter().find(|p|p.position.is_none()&&p.name.eq_ignore_ascii_case(token)) else{return (None,vec![]);};
                seen.insert(parameter.name.as_str());
                if parameter.takes_value{waiting=Some(parameter);}
            }else{if positional==0{first=Some(token);}positional+=1;}
        }
        if waiting.is_some()&&prefix.starts_with("--"){return (None,vec![]);}
        let mut skip_value=false;
        for token in suffix.split_whitespace(){
            if skip_value{skip_value=false;continue;}
            if let Some(p)=op.parameters.iter().find(|p|p.position.is_none()&&p.name.eq_ignore_ascii_case(token)){
                seen.insert(p.name.as_str());skip_value=p.takes_value;
            }
        }
        let applies=|p:&crate::protocol::ParameterMetadata|p.when_first.as_ref().is_none_or(|names|
            first.is_some_and(|f|names.iter().any(|name|name.eq_ignore_ascii_case(f))));
        let mut values=Vec::<(String,String)>::new();
        let parameter=waiting.filter(|p|applies(p)).or_else(||(!prefix.starts_with("--")).then(||op.parameters.iter().find(|p|p.position==Some(positional)&&applies(p))).flatten());
        if let Some(p)=parameter{
            let desc=crate::locale::parameters::hint(&op.path,p);
            values.extend(p.choices.iter().map(|v|(v.clone(),desc.clone())));
            if let Some((captured,items))=p.completion_source.as_ref().and_then(|source|self.cache.get(source)){
                if captured.elapsed()<CACHE_TTL{
                    values.extend(items.iter().map(|v|(v.clone(),msg!(Cached,desc))));
                }
            }
        }else{
            values.extend(op.parameters.iter().filter(|p|p.position.is_none()&&applies(p)&&(p.repeatable||!seen.contains(p.name.as_str())))
                .map(|p|(p.name.clone(),crate::locale::parameters::hint(&op.path,p))));
        }
        let mut unique=BTreeSet::new();
        let base=&text[..path.len()+1+start];
        let candidates=values.into_iter().filter(|(v,_)|v.to_ascii_lowercase().starts_with(&prefix.to_ascii_lowercase())&&!v.eq_ignore_ascii_case(prefix)
            && !v.chars().any(|c|c.is_control()||c.is_whitespace()||c=='"'||c==char::from(39))&&unique.insert(v.to_ascii_lowercase())).take(CANDIDATE_LIMIT)
            .map(|(v,desc)|(format!("{base}{v}"),desc)).collect();
        (parameter.cloned(),candidates)
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    fn fixture()->ParameterCompletion{
        let mut c=ParameterCompletion::default();
        c.operations=serde_json::from_str(r#"[{"path":"inventory set","aliases":["iset"],"requiresConnection":true,"parameters":[{"name":"--session","kind":"choice","position":null,"takesValue":true,"choices":["0","1","2","3"],"completionSource":null,"repeatable":false,"unit":null},{"name":"--mode","kind":"uint16","position":null,"takesValue":true,"choices":[],"completionSource":"rf-mode","repeatable":false,"unit":null}]},{"path":"protocol encode","aliases":["encode"],"requiresConnection":false,"parameters":[{"name":"message","kind":"choice","position":0,"takesValue":true,"choices":["get-rospecs","get-reader-config"],"completionSource":null,"repeatable":false,"unit":null}]}]"#).unwrap();
        c
    }
    #[test]fn usage_resolves_only_complete_catalog_tokens(){
        let c=fixture();
        assert_eq!(c.command_path("  INVENTORY  set --session 9"),Some("inventory set"));
        assert_eq!(c.command_path("iset --confirm SECRET"),Some("inventory set"));
        assert_eq!(c.command_path("encode"),Some("protocol encode"));
        assert_eq!(c.command_path("isetup"),None);
        assert_eq!(c.command_path("inventory"),None);
    }
    #[test]fn question_is_explicit_single_value_and_connection_scoped(){
        let mut c=fixture();
        assert!(c.question("iset --session ").is_none());
        c.connection(true);
        assert!(c.question("iset --session ").is_some());
        assert!(c.question("iset --mode ").is_some());
        assert!(c.question("iset --").is_none());
        assert!(c.question("iset --session 2 ").is_none());
        assert!(c.question("iset --confirm TOKEN --session ").is_none());
        assert!(c.question("encode ").is_some());
    }
    #[test]fn trailing_options_and_missing_values_are_conservative(){
        let mut c=fixture();c.connection(true);
        let values=c.candidates_with_suffix("iset --"," --session 2");
        assert_eq!(values.len(),1);
        assert_eq!(values[0].0,"iset --mode");
        assert!(c.candidates("iset --session --mode ").is_empty());
        assert!(c.candidates("iset --session --").is_empty());
    }
    #[test]fn local_cache_works_offline_and_is_bounded(){
        let mut c=fixture();
        c.store("rf-mode",vec!["1000".into()]);
        assert!(!c.cache.contains_key("rf-mode"));
        c.store("plan-path",(0..400).map(|i|format!("field{i}")).collect());
        assert_eq!(c.cache["plan-path"].1.len(),CACHE_VALUES);
        c.store("plan-path",vec!["field".into(),"FIELD".into(),"bad value".into(),"".into()]);
        assert_eq!(c.cache["plan-path"].1,vec!["field"]);
        c.dispatched();
        assert!(!c.cache.contains_key("plan-path"));
    }
    #[test]fn metadata_choices_preserve_prefix_and_omit_used_options(){
        let mut c=fixture();
        assert!(c.candidates("inventory set --").is_empty());
        c.connection(true);
        let values=c.candidates("iset --session ");
        assert_eq!(values.len(),4);
        assert_eq!(values[2].0,"iset --session 2");
        assert_eq!(c.candidates("inventory set --session 2 --")[0].0,"inventory set --session 2 --mode");
        assert!(c.candidates("inventory set --unrecognized ").is_empty());
        assert_eq!(c.candidates("encode get-r").len(),2);
    }
    #[test]fn availability_hints_are_advisory_and_recomputed_from_original(){
        let mut c=fixture();
        c.operations[0].risk_policy="dynamic".into();
        let base=BTreeMap::from([("inventory set".into(),"Edit intent".into()),("iset".into(),"Edit intent".into()),("encode".into(),"Encode".into())]);
        assert_eq!(c.annotate_hints(&base)["iset"],"[Connect first] [Context-dependent] Edit intent");
        c.connection(true);
        assert_eq!(c.annotate_hints(&base)["iset"],"[Context-dependent] Edit intent");
        assert_eq!(c.annotate_hints(&base)["encode"],"Encode");
    }
    #[test]fn cache_is_advisory_bounded_and_connection_scoped(){
        let mut c=fixture();c.connection(true);
        c.cache.insert("rf-mode".into(),(Instant::now(),vec!["1000".into(),"1001".into()]));
        assert_eq!(c.candidates("inventory set --mode 100").len(),2);
        c.cache.get_mut("rf-mode").unwrap().0=Instant::now()-Duration::from_secs(31);
        assert!(c.candidates("inventory set --mode ").is_empty());
        c.connection(false);
        assert!(c.cache.is_empty());
        assert_eq!(c.candidates("encode ").len(),2);
    }
}
