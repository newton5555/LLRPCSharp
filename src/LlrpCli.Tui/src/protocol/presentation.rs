//! Presentation helpers consume typed Host data. Native output remains independently searchable.
use super::{json_properties, InventoryIntent, ProtocolFrameView};
use crate::result_layout::{OutputBlock, Role, Column::{Text as Txt,Number as Num}};
use serde_json::Value;

pub(super) fn hex(b: &mut OutputBlock, data: &str) {
    if data.is_empty() || data.len()%2 != 0 || !data.bytes().all(|c| c.is_ascii_hexdigit()) {
        b.styled(Role::Payload, if data.is_empty() {"-"} else {data});
        return;
    }
    for offset in (0..data.len()).step_by(16) {
        let bytes=(offset..data.len().min(offset+16)).step_by(2)
            .map(|i| &data[i..i+2]).collect::<Vec<_>>().join(" ");
        b.styled(Role::Payload,format!("{:04X}  {bytes}",offset/2));
    }
}

pub(super) fn frame_row(direction:&str, f:&ProtocolFrameView)->Vec<String>{
    vec![direction.into(),f.protocol_version.clone(),f.message_type.to_string(),
        f.message_id.to_string(),f.message_length.to_string(),f.model.clone().unwrap_or_else(||"-".into())]
}
pub(super) const FRAME_COLUMNS:&[&str]=&["Frame","Version","Type","ID","Bytes","Model"];

fn domain(key:&str)->&'static str{
    let k=key.to_ascii_lowercase();
    if k.contains("antenna") || k.starts_with("rf") {"Antenna and RF"}
    else if k.starts_with("gpi") || k.starts_with("gpo") {"GPIO"}
    else if k.contains("report") {"Reports"}
    else if k.contains("event") || k.contains("notification") {"Events"}
    else if k.contains("keepalive") || k.contains("reconnect") {"Connection"}
    else if k.contains("vendor") || k.contains("impinj") || k.contains("zebra") {"Vendor extensions"}
    else {"General"}
}

// Pivot uniform scalar records only. Heterogeneous objects keep all paths.
pub(super) fn records(b:&mut OutputBlock,items:&[Value])->bool{
    let Some(first)=items.first().and_then(Value::as_object) else{return false};
    if first.is_empty() || first.len()>10 || !items.iter().all(|item|
        item.as_object().is_some_and(|m|m.len()==first.len() && first.keys().all(|k|
            m.get(k).is_some_and(|v|!v.is_object() && !v.is_array())))){return false;}
    let mut keys=first.keys().map(String::as_str).collect::<Vec<_>>();
    keys.sort_by_key(|k|!matches!(*k,"antennaId"|"gpiPortNumber"|"gpoPortNumber"|"port"));
    let labels=keys.iter().map(|&k|match k{
        "antennaId"=>"Antenna","receiverSensitivityIndex"=>"Rx index","transmitPowerIndex"=>"Tx index",
        "hopTableId"=>"Hop table","channelIndex"=>"Channel","gpiPortNumber"|"gpoPortNumber"=>"Port",
        "isConnected"=>"Connected","gpoData"=>"State","debounceMilliseconds"=>"Debounce (ms)",_=>k,
    }).collect::<Vec<_>>();
    b.table(&labels,items.iter().map(|v|keys.iter().map(|&k|v[k].to_string()).collect()).collect());
    true
}

pub(super) fn settings(b:&mut OutputBlock, value:&Value){
    let mut groups=std::collections::BTreeMap::<String,Vec<_>>::new();
    let config=value.pointer("/settings/configuration").and_then(Value::as_object);
    let mut pivoted=std::collections::BTreeSet::new();
    if let Some(config)=config{
        for (key,title) in [("antennas","Antenna and RF"),("gpis","GPIO inputs"),("gpos","GPIO outputs")]{
            if let Some(items)=config.get(key).and_then(Value::as_array).filter(|a|!a.is_empty()){
                b.styled(Role::Heading,title);
                if records(b,items){pivoted.insert(key);}
                else{b.properties(json_properties(&config[key]));pivoted.insert(key);}
            }
        }
    }
    for mut row in json_properties(value){
        let nested=row[0].strip_prefix("settings.configuration.");
        let path=nested.unwrap_or(&row[0]);
        let root=path.split(['.','[']).next().unwrap_or_default();
        if nested.is_some() && pivoted.contains(root){continue;}
        let (title,label)=if let Some(ext)=path.strip_prefix("extensions."){
            if let Some((vendor,tail))=ext.split_once(".configuration.value."){
                (format!("Vendor / {vendor}"),tail)
            }else{("Vendor extensions".into(),path)}
        }else{(domain(root).to_owned(),path)};
        row[0]=label.to_owned();
        groups.entry(title).or_default().push(row);
    }
    for (title,rows) in groups{
        b.styled(Role::Heading,title);
        b.properties(rows);
    }
}

pub(super) fn advanced(b:&mut OutputBlock,rows:Vec<Vec<String>>){
    use crate::locale::{tr,Key};
    let mut groups=std::collections::BTreeMap::<_,Vec<_>>::new();
    for row in rows{
        let option=row[0].trim_start_matches('-');
        let group=if option.starts_with("report-") {"Report fields"}
            else if option.contains("trigger") {"Triggers"}
            else if option.contains("antenna") {"Antenna and RF"}
            else if option.contains("filter") || option.contains("state-aware") {"Tag selection"}
            else {"Other options"};
        groups.entry(group).or_default().push(row);
    }
    for (title,rows) in groups{
        b.styled(Role::Heading,title);
        b.table(&[tr(Key::Property),tr(Key::Current),tr(Key::Applied)],rows);
    }
}

pub(super) fn intent(b:&mut OutputBlock,i:&InventoryIntent){
    b.properties(vec![
        vec!["Antennas".into(),if i.antenna_ids==[0]{"all".into()}else{i.antenna_ids.iter().map(u16::to_string).collect::<Vec<_>>().join(", ")}],
        vec!["Session".into(),i.session.to_string()],
        vec!["Population".into(),i.tag_population_estimate.to_string()],
        vec!["RF Mode".into(),i.mode_index.to_string()],
        vec!["Tari".into(),i.tari.to_string()],
        vec!["Report every".into(),i.report_every_n_tags.to_string()],
        vec!["Priority".into(),i.priority.to_string()],
    ]);
    b.table(&["Option","Value","Unit"],i.advanced_parameters.iter().filter(|p|p.applicable)
        .map(|p|vec![p.option.clone(),p.value.to_string(),p.unit.clone().unwrap_or_default()]).collect());
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]
    fn real_envelope_groups_nested_paths_and_pivots_antennas(){
        let mut b=OutputBlock::default();
        settings(&mut b,&serde_json::json!({"settings":{"configuration":{
            "antennas":[{"antennaId":1,"transmitPowerIndex":81}],
            "events":{"readerExceptionEventEnabled":true},
            "extensions":{"impinj":{"configuration":{"value":{"foo":5}}}}
        }}}));
        let s=b.render(100);
        for expected in ["Antenna","Tx index","81","Events","Vendor / impinj","foo"]{
            assert!(s.contains(expected),"{s}");
        }
        assert!(!s.contains("settings.configuration."));
    }
    #[test]
    fn offsets_count_bytes_and_invalid_payloads_are_preserved(){
        let mut b=OutputBlock::default();
        hex(&mut b,"000102030405060708AB");
        hex(&mut b,"xyz");
        assert_eq!(b.render(80),"0000  00 01 02 03 04 05 06 07\n0008  08 AB\nxyz");
    }
    #[test]
    fn grouped_paths_keep_unknowns_arrays_and_null(){
        let mut b=OutputBlock::default();
        settings(&mut b,&serde_json::json!({"antennas":[{"id":1}],"unknown":null,"keepalive":300}));
        let s=b.render(100);
        for expected in ["Antenna and RF","antennas[0].id","Connection","keepalive","unknown","null"]{
            assert!(s.contains(expected),"{s}");
        }
    }
}
pub(super) fn radio(b:&mut OutputBlock,scope:&str,i:&InventoryIntent){
    let idx=|v:Option<u16>|v.map_or_else(||"-".into(),|n|n.to_string());
    if !i.antenna_configurations.is_empty(){
        b.styled(Role::Heading,format!("{scope} / Antenna RF"));
        b.typed_table(&[Num,Num,Num,Num,Num],&["Antenna","Rx index","Tx index","Hop table","Channel"],i.antenna_configurations.iter().map(|a|vec![
            if a.antenna_id==0{"all".into()}else{a.antenna_id.to_string()},
            idx(a.receiver_sensitivity_index),idx(a.transmit_power_index),idx(a.hop_table_id),idx(a.channel_index)]).collect());
    }
    if !i.filters.is_empty(){
        b.styled(Role::Heading,format!("{scope} / Ordered filters"));
        b.typed_table(&[Num,Txt,Num,Num,Txt,Txt,Txt,Txt],&["Index","Bank","Bit","Bits","Mask","Match","Miss","State action"],i.filters.iter().map(|f|vec![
            f.index.to_string(),f.memory_bank.to_string(),f.bit_pointer.to_string(),f.bit_length.to_string(),
            f.mask_hex.clone(),f.match_action.clone(),f.non_match_action.clone(),
            f.state_aware_action.as_ref().map_or_else(||"-".into(),|a|format!("{} / {}",a.target,a.action))]).collect());
    }
    if let Some(s)=&i.state_aware_singulation{
        b.styled(Role::Heading,format!("{scope} / Singulation"));
        b.table(&["Target","Selected flag"],vec![vec![s.target.clone(),s.selected_flag.clone()]]);
    }
    let mut limits=Vec::new();
    for p in &i.basic_parameters{
        if p.choice_source!="reader"{continue;}
        let ranges=p.ranges.iter().map(|r|format!("{}-{} (step {})",r.min,r.max,r.step)).collect::<Vec<_>>().join(", ");
        limits.push(vec![p.option.clone(),p.max_value.map_or_else(||"-".into(),|n|n.to_string()),
            p.choices.join(", "),ranges,if p.choices_complete{"yes"}else{"no"}.into()]);
    }
    if !limits.is_empty(){
        b.styled(Role::Heading,format!("{scope} / Reader limits"));
        b.table(&["Option","Max","Choices","Ranges","Complete"],limits);
    }
}
