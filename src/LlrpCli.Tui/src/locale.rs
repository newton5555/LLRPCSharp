//! Presentation-only language resources. Canonical command/data values remain unchanged.
use std::sync::OnceLock;
#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub enum Language{#[default] English,Chinese}
impl Language{
    pub fn parse(s:&str)->Option<Self>{match s{"en-US"=>Some(Self::English),"zh-CN"=>Some(Self::Chinese),_=>None}}
}
static LANGUAGE:OnceLock<Language>=OnceLock::new();
pub fn initialize(explicit:Option<Language>){
    let env=std::env::var("LLRP_TUI_LANG").ok().and_then(|s|Language::parse(&s));
    let _=LANGUAGE.set(explicit.or(env).unwrap_or_default());
}
#[derive(Clone,Copy,Debug)]
pub enum Key{LatestResult,Details,Property,Value,OverviewTab,TagsTab,Unknown,Yes,No,None,CallerPlan,OrdinarySettings,InventoryStatus,PendingChanges,PendingChangesLabel,Operation,ResourceMode,Observation,ForeignResources,AppliedGraph,ObservedState,SessionState,Completed,DroppedReports,SessionMode,SessionRospec,CurrentIntent,AppliedIntent,NotInitialized,Tag,Success,Failed,Error,ReadTruncated,Target,Bank,Word,Count,RequestedAntenna,Antenna,WordsReturned,WordsShown,ReadData,Valid,Population,ReportEvery,Priority,Current,Applied,Unverified,AdvancedParameters}
pub fn tr(key:Key)->&'static str{text_for(LANGUAGE.get().copied().unwrap_or_default(),key)}
pub fn text_for(lang:Language,key:Key)->&'static str{
    let (en,zh)=match key{
        Key::LatestResult=>("F4 latest result","F4 最近结果"),
        Key::Details=>("Details","详情"),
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
