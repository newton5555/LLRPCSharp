//! Present message IDs and command metadata without dispatching or reading terminal state.
use std::collections::BTreeMap;
use crate::{parameter_completion::ParameterCompletion,result_layout};

pub(crate) fn catalog_result(key:&str,raw:&str,version:Option<&str>,endpoint:&str,
    commands:&[String],hints:&BTreeMap<String,String>,catalog:&ParameterCompletion)->Option<result_layout::OutputBlock>{
    let zh=crate::locale::chinese();
    let mut block=result_layout::OutputBlock::default();
    match key{
        "sim.help" if catalog.simulated=>{
            let rows=commands.iter().filter(|path|!path.starts_with('/')).map(|path|{
                vec![path.clone(),hints.get(path).cloned().unwrap_or_default()]
            }).collect();
            block.styled(result_layout::Role::Heading,msg!(SimOnly));
            block.table(if zh{&["命令","说明"]}else{&["Command","Description"]},rows);
        },
        "sim.frames" if zh&&catalog.simulated=>{
            block.styled(result_layout::Role::Heading,"模拟报文详情");
            block.text(raw);
        },
        id if zh&&catalog.simulated=>block.text(crate::locale::simulation_message(id)?),
        "help" if !catalog.operations.is_empty()=>{
            let rows=catalog.operations.iter().map(|op|{
                vec![op.path.clone(),hints.get(&op.path).cloned().unwrap_or_default()]
            }).collect();
            block.table(if zh{&["命令","用法与说明"]}else{&["Command","Usage and description"]},rows);
            block.preview_end=Some(block.sections.len());
            let parameters=catalog.operations.iter().flat_map(|op|{
                op.parameters.iter().map(move |p|vec![op.path.clone(),p.name.clone(),
                    crate::locale::parameters::hint(&op.path,p),p.choices.join(" | ")])
            }).collect::<Vec<_>>();
            if !parameters.is_empty(){
                block.styled(result_layout::Role::Heading,if zh{"命令参数"}else{"Command parameters"});
                block.table(if zh{&["命令","参数","说明","候选值"]}else{&["Command","Parameter","Description","Choices"]},parameters);
            }
        },
        _ if !zh=>return None,
        "reader.connect"|"reader.reconnect"=>{
            let version=match version{
                Some("Version101")=>"1.0.1",Some("Version11")=>"1.1",Some("Version20")=>"2.0",
                Some(v)=>v,None=>return None,
            };
            block.text(format!("已连接读卡器 {} | LLRP {version}",endpoint));
        },
        "inventory.clear.empty"=>block.text("本会话没有持有的盘点部署，未删除任何资源。可使用 inventory start 检查默认资源冲突。"),
        "reader.status" if raw == "SDK disconnected"=>{
            block.text(msg!(SdkInactive));
            return Some(block);
        },
        "reader.disconnect"=>block.text("SDK 已断开连接"),
        "inventory.stop"=>block.text("已停止盘点"),
        "exit"=>block.text("SDK 会话已关闭"),
        _=>return None,
    }
    block.preserve_original(raw.into());
    Some(block)
}
