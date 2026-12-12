//! Keys come from typed results. Never translate by matching Host prose.
pub(crate) fn summary<'a>(key: &str, original: &'a str) -> &'a str {
    if !super::chinese() { return original; }
    match key {
        "plan.compile" => "已在本地编译盘点计划",
        "plan.show" => "盘点计划定义",
        "plan.validate" => "本地结构与编解码往返校验通过，尚未验证设备是否接受",
        "plan.set" => "已在本地更新计划字段",
        "plan.edit" => "已在本地应用整组修改",
        "plan.import" => "已将计划导入本地",
        "plan.export" => "已导出计划",
        "plan.start" => "已启动计划",
        "plan.stop" => "已停止计划",
        "plan.release" => "已释放计划控制权，设备资源仍保留",
        "plan.clear" => "已清除计划",
        "draft.new" => "已在本地编译资源定义",
        "draft.import" => "已将资源定义导入本地",
        "draft.export" => "已导出资源定义",
        "session.run" => "已启动现有 ROSpec 的受控会话",
        "session.stop" => "已停止受控会话，保留资源定义",
        "session.attach" => "已开始观察，设备运行状态未改变",
        "session.detach" => "已停止观察，设备运行状态未改变",
        "resource.stale" => "设备已确认操作，请刷新资源以查看最新状态",
        "resource.ack" => "设备已确认操作",
        "configuration.unchanged" => "配置一致，未发送写入请求",
        "sequence.read" => "读取序列已完成",
        "frame.inspect" => "已核对报文头与长度，未解码载荷",
        "frame.unknown" => "未知报文，已保留原始字节，未进行语义校验",
        "frame.edit" => "已在本地编码新报文，原始输入保持不变",
        "frame.local" => "已在本地解码，尚未验证设备是否接受",
        "protocol.typed" => "响应匹配，LLRPStatus 成功。十六进制数据由响应重新编码生成。",
        "protocol.exact" => "已收到匹配的原始响应。LLRPStatus 成功无法证明资源归属。",
        _ => original,
    }
}

// Retain complete risk text and literal authorization phrases alongside the guidance.
pub(crate) fn review(key:&str,original:&str)->String {
    if !super::chinese(){return original.to_owned();}
    let hint=match key {
        "tag"=>"请核对目标和数据。位匹配无法保证唯一，请隔离目标标签后再确认。",
        "protocol"=>"请核对原始字节和预期响应类型。此操作可能改变设备状态。",
        "configuration"=>"请核对完整配置写入范围和下方变更。",
        "gpio"=>"请核对输出端口和目标电平。",
        "managed"=>"受管或保留资源的控制权可能失效。",
        "delete"=>"请核对目标及关联的 AccessSpec，设备可能级联删除资源。",
        "bulk"=>"将删除全部标准 ROSpec 和 AccessSpec，包括其他会话的资源。",
        "embedded"=>"请核对计划中的标签访问操作。",
        "clear"=>"请核对将要清理的资源范围。",
        _=>return original.to_owned(),
    };
    format!("{hint}\n{original}")
}
