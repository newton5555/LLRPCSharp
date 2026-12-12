//! Keys come from typed results. Never translate by matching Host prose.
pub(crate) fn summary<'a>(key: &str, original: &'a str) -> &'a str {
    if !super::chinese() { return original; }
    match key {
        "review.clear" => "已刷新资源状态，没有待复核的专家操作",
        "review.pending" => "请检查当前资源。无法推断上次操作结果，检查后可使用 resources review --yes 确认已复核。",
        "review.ack" => "已确认复核，未修改设备资源",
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


/// Host-owned reasons are stable across language changes. Preserve the entire error below them.
pub(crate) fn session_failure(key: &str) -> Option<&'static str> {
    Some(match key {
        "session.busy" => "SDK 正在执行操作，请等待结果。",
        "expert.transition_uncertain" => "专家控制操作结果未确认，已关闭会话。重新连接后请检查设备资源。",
        "plan.transition_uncertain" => "上次计划操作未确认，重新连接后请检查远端资源。",
        "inventory.offline" => "读卡器离线，无法确认远端是否停止盘点。重新连接后请检查资源。",
        "connect.inventory" => "请先停止盘点或明确释放当前盘点，再切换连接。",
        "connect.tag_review" => "请先检查结果不确定的标签操作，或明确断开连接。",
        "connect.expert_review" => "请先复核结果不确定的资源操作，或明确断开连接。",
        "connect.draft" => "本地仍有资源草稿，请先清除草稿或明确断开连接以丢弃草稿。",
        "connect.plan" => "本地仍有计划，请先清除计划或明确断开连接以丢弃计划。",
        "connect.pending" => "存在未应用的盘点参数，请先应用或明确断开连接以丢弃修改。",
        "reader.no_previous" => "没有上次连接记录，请先使用 connect <host> [port] 连接读卡器。",
        "inventory.expert_stop" => "受控运行请使用 rospec stop <id>，仅观察时请使用 rospec detach <id>。",
        "inventory.plan_stop" => "自定义计划请使用 plan stop 停止。",
        "reader.required" => "请先使用 connect <host> [port] 连接读卡器。",
        "inventory.expert_restart" => "请先结束专家会话，再重启普通盘点。",
        "inventory.running" => "请先停止当前盘点会话。",
        "resource.add_pending" => "添加资源前，请先结束当前会话并完成计划复核。",
        "tag.unsynchronized" => "读卡器资源尚未同步，请检查资源后再确认标签复核。",
        "tag.pending" => "访问标签前，请完成计划复核或结束专家会话。",
        "bulk.pending" => "批量删除前，请连接空闲读卡器、停止本地会话并完成待处理的复核。",
        "expert.pending" => "打开专家会话前，请先结束当前会话并完成计划复核。",
        "expert.no_session" => "当前没有可分离的本地观察会话。",
        "expert.mismatch" => "会话模式或 ROSpec ID 与请求的操作不匹配。",
        "expert.mutation" => "修改资源前，请停止或分离当前会话并完成计划复核。",
        "plan.active" => "清除或释放计划前，请先停止盘点。",
        "plan.unknown" => "未知的计划操作。",
        "inventory.takeover" => "接管前，读卡器必须空闲且所有复核均已完成。",
        "inventory.expert_clear" => "清除普通盘点前，请先结束专家会话。",
        "inventory.prepare" => "准备下一轮盘点前，请先停止当前盘点。",
        "inventory.prepare_takeover" => "接管前，请先完成复核并确保当前会话没有持有的部署。",
        _ => return None,
    })
}
