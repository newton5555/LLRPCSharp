//! Presentation-only language resources. Canonical command/data values remain unchanged.
use std::{sync::atomic::{AtomicBool,Ordering},path::PathBuf,fs};
#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub enum Language{#[default] English,Chinese}
impl Language{
    pub fn parse(s:&str)->Option<Self>{match s{"en-US"=>Some(Self::English),"zh-CN"=>Some(Self::Chinese),_=>None}}
}
static CHINESE:AtomicBool=AtomicBool::new(false);
pub fn chinese()->bool{CHINESE.load(Ordering::Relaxed)}
pub fn current()->Language{if chinese(){Language::Chinese}else{Language::English}}
fn preference()->Option<PathBuf>{
    if let Some(root)=std::env::var_os("LLRP_TUI_CONFIG_DIR"){return Some(PathBuf::from(root).join("language"));}
    let root=std::env::var_os("APPDATA").or_else(||std::env::var_os("XDG_CONFIG_HOME")).map(PathBuf::from)
        .or_else(||std::env::var_os("HOME").map(|h|PathBuf::from(h).join(".config")))?;
    Some(root.join("LLRPCSharp").join("language"))
}
pub fn initialize(explicit:Option<Language>){
    let env=std::env::var("LLRP_TUI_LANG").ok().and_then(|s|Language::parse(&s));
    let saved=preference().and_then(|p|fs::read_to_string(p).ok()).and_then(|s|Language::parse(s.trim()));
    CHINESE.store(explicit.or(env).or(saved).unwrap_or_default()==Language::Chinese,Ordering::Relaxed);
}
pub fn switch(language:Language)->bool{
    CHINESE.store(language==Language::Chinese,Ordering::Relaxed);
    let Some(path)=preference() else{return false;};
    fs::create_dir_all(path.parent().unwrap()).and_then(|_|fs::write(path,if chinese(){"zh-CN"}else{"en-US"})).is_ok()
}
mod commands;
pub(crate) mod parameters;
pub(crate) mod outcomes;
pub use commands::{description,simulation_description,simulation_message};
#[derive(Clone,Copy,Debug)]
pub enum Key{LatestResult,Property,Value,OverviewTab,TagsTab,Unknown,Yes,No,None,CallerPlan,OrdinarySettings,InventoryStatus,PendingChanges,PendingChangesLabel,Operation,ResourceMode,Observation,ForeignResources,AppliedGraph,ObservedState,SessionState,Completed,DroppedReports,SessionMode,SessionRospec,CurrentIntent,AppliedIntent,NotInitialized,Tag,Success,Failed,Error,ReadTruncated,Target,Bank,Word,Count,RequestedAntenna,Antenna,WordsReturned,WordsShown,ReadData,Valid,Population,ReportEvery,Priority,Current,Applied,Unverified,AdvancedParameters}
pub fn tr(key:Key)->&'static str{text_for(current(),key)}
pub fn text_for(lang:Language,key:Key)->&'static str{
    let (en,zh)=match key{
        Key::LatestResult=>("F4 details","F4 最近结果"),
        Key::Property=>("Property","属性"),
        Key::Value=>("Value","值"),
        Key::OverviewTab=>(" Overview "," 概览 "),
        Key::TagsTab=>(" Tags "," 标签 "),
        Key::Unknown=>("unknown","未知"),
        Key::Yes=>("yes","是"),
        Key::No=>("no","否"),
        Key::None=>("none","无"),
        Key::CallerPlan=>("caller-authored plan","自定义盘点计划"),
        Key::OrdinarySettings=>("ordinary settings","普通盘点配置"),
        Key::InventoryStatus=>("Inventory status","盘点状态"),
        Key::PendingChanges=>("Pending changes","存在待应用修改"),
        Key::PendingChangesLabel=>("Pending changes","待应用修改"),
        Key::Operation=>("Operation","运行状态"),
        Key::ResourceMode=>("Resource mode","资源模式"),
        Key::Observation=>("Observation","观测状态"),
        Key::ForeignResources=>("Foreign resources","外部资源"),
        Key::AppliedGraph=>("Applied graph","已应用资源"),
        Key::ObservedState=>("Observed state","资源观测状态"),
        Key::SessionState=>("Local session","本地会话"),
        Key::Completed=>("Completed","已完成"),
        Key::DroppedReports=>("Dropped reports","报告丢弃数"),
        Key::SessionMode=>("Session mode","会话模式"),
        Key::SessionRospec=>("Session ROSpec","会话 ROSpec"),
        Key::CurrentIntent=>("Current intent","当前盘点参数"),
        Key::AppliedIntent=>("Applied intent","已应用盘点参数"),
        Key::NotInitialized=>("not initialized","未初始化"),
        Key::Tag=>("Tag","标签"),
        Key::Success=>("SUCCESS","成功"),
        Key::Failed=>("FAILED","失败"),
        Key::Error=>("Error","错误"),
        Key::ReadTruncated=>("Read result truncated.","读取结果已截断。"),
        Key::Target=>("Target","目标"),
        Key::Bank=>("Bank","存储区"),
        Key::Word=>("Word","字地址"),
        Key::Count=>("Count","请求字数"),
        Key::RequestedAntenna=>("Requested antenna","请求天线"),
        Key::Antenna=>("Antenna","天线"),
        Key::WordsReturned=>("Words returned","返回字数"),
        Key::WordsShown=>("Words shown","显示字数"),
        Key::ReadData=>("Read data","读取数据"),
        Key::Valid=>("Valid","有效"),
        Key::Population=>("Population","标签预估数量"),
        Key::ReportEvery=>("Report every","报告数量"),
        Key::Priority=>("Priority","优先级"),
        Key::Current=>("Current","当前值"),
        Key::Applied=>("Applied","已应用值"),
        Key::Unverified=>("unverified","未验证"),
        Key::AdvancedParameters=>("Advanced parameters","高级参数"),
    };
    match lang{Language::English=>en,Language::Chinese=>zh}
}
#[cfg(test)]
mod tests{
    use super::*;
    use unicode_width::UnicodeWidthStr;
    #[test]fn language_values_are_explicit(){
        assert_eq!(Language::parse("zh-CN"),Some(Language::Chinese));
        assert_eq!(Language::parse("en-US"),Some(Language::English));
        assert!(Language::parse("fr-FR").is_none());
        assert_eq!(text_for(Language::Chinese,Key::Property),"属性");
        assert_eq!(text_for(Language::Chinese,Key::OverviewTab).width(),6);
        assert_eq!(text_for(Language::English,Key::OverviewTab).width(),10);
    }
}

/// Only localize parameter metadata, never the token inserted by completion.
pub fn parameter(kind:&str)->&str{
    if !chinese(){return kind;}
    match kind{
        "authorization"=>"授权短语","boolean"=>"布尔值","choice"=>"选项","collection"=>"集合",
        "confirmation"=>"确认令牌","datetime"=>"日期时间","enum"=>"枚举","file"=>"文件",
        "flag"=>"开关","hex"=>"十六进制","host"=>"主机地址","multi-choice"=>"多选",
        "operation-spec"=>"操作规范","tag-selector"=>"标签选择器","tree-path"=>"参数树路径",
        "uint8"=>"8 位无符号整数","uint16"=>"16 位无符号整数","uint32"=>"32 位无符号整数",
        "uint64"=>"64 位无符号整数","value"=>"值",_=>kind
    }
}

/// Typed IPC state codes only. Never translate arbitrary field values or reader text.
pub fn access_risk(code:&str)->&str{
    if !chinese(){return code;}
    match code{
        "Review"=>"需复核","Strong"=>"强授权","Direct"=>"直接操作",_=>code,
    }
}
pub fn state(code:&str)->&str{
    if !chinese(){return code;}
    match code{
        "none"=>"无","RetainOnStop"=>"停止后保留","RemoveOnStop"=>"停止后移除",
        "response"=>"已响应","response_unverified"=>"响应未验证","error_response"=>"错误响应",
        "verified"=>"回读一致","stale"=>"预览已失效","unconfirmed"=>"未确认",
        "write_unconfirmed"=>"写入未确认","readback_mismatch"=>"回读不一致","readback_unavailable"=>"无法回读",
        "unchanged"=>"无变更","acknowledged"=>"已确认","reviewed"=>"已复核",
        "read_complete"=>"读取完成","incomplete"=>"未完成","review_required"=>"需要复核",
        "Idle"|"idle"=>"空闲","Starting"=>"启动中","Inventorying"|"running"=>"盘点中",
        "Stopping"=>"停止中","Accessing"=>"标签访问中","stopped"=>"已停止",
        "HighLevelConfigured"=>"已配置","HighLevelRunning"=>"运行中",
        "AttachedInventory"=>"已附加盘点","StateUnknown"|"Unknown"=>"未知",
        "Stale"=>"已过期","Synchronized"=>"已同步","Managed"=>"SDK 托管",
        "AttachedControl"=>"附加控制","ObservationOnly"=>"仅观察",
        "Enabled"=>"启用","Disabled"=>"停用","Active"=>"活动","Inactive"=>"未活动",
        "Running"=>"运行中","Stopped"=>"已停止","Completed"=>"已完成",
        "dry_run"=>"预演","preview"=>"预览","applied"=>"已应用",
        "success"|"succeeded"=>"成功","failed"=>"失败","cancelled"=>"已取消",
        "confirmed"=>"已确认","sent"=>"已发送","validated"=>"已校验",
        "Warning"=>"警告","Error"=>"错误","Info"=>"信息",_=>code,
    }
}
