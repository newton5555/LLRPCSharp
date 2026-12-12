//! A display order is valid for exactly one published inventory cut and query.
//! Sorting operates on indexes. Allocate string cells only for the viewport or an explicit export.
use super::{Sort,TagRow};

type OrderKey = (Option<(u64,u64)>, Sort, bool, String);

pub(super) struct TagOrder {
    pub key:OrderKey,
    pub indices:Vec<usize>,
    pub reads_width:usize,
}

impl TagOrder {
    pub fn build(tags:&[TagRow],key:OrderKey)->Self{
        let (_,sort,reverse,ref query)=key;
        let mut indices:Vec<_>=(0..tags.len()).filter(|&i|{
            query.is_empty() || tags[i].epc.as_bytes().windows(query.len()).any(|s|s.eq_ignore_ascii_case(query.as_bytes()))
        }).collect();
        indices.sort_unstable_by(|&i,&j|{
            let (a,b)=(&tags[i],&tags[j]);
            let order=match sort {
                Sort::Reads=>b.reads.cmp(&a.reads),
                Sort::Rssi=>b.rssi.cmp(&a.rssi),
                Sort::Ant=>a.antenna.cmp(&b.antenna),
                Sort::Epc=>std::cmp::Ordering::Equal,
            }.then_with(||a.epc.cmp(&b.epc));
            if reverse{order.reverse()}else{order}
        });
        let reads_width=indices.iter().map(|&i|tags[i].reads).max().unwrap_or(0).to_string().len().clamp(8,20);
        Self{key,indices,reads_width}
    }
}

pub(super) fn tag_values(t:&TagRow)->Vec<String>{
    vec![t.epc.clone(),t.antenna.map_or("-".into(),|a|a.to_string()),t.reads.to_string(),t.rssi.map_or("-".into(),|r|r.to_string())]
}

#[test]
fn ten_thousand_records_sort_and_filter_beyond_preview(){
    let tags:Vec<_>=(0..10_000).map(|reads|TagRow{epc:format!("AB{reads:04}"),reads,antenna:None,rssi:None}).collect();
    let all=TagOrder::build(&tags,(Some((1,1)),Sort::Reads,false,String::new()));
    assert_eq!(all.indices.len(),10_000);
    assert_eq!(all.indices[0],9999);
    let filtered=TagOrder::build(&tags,(Some((1,1)),Sort::Epc,true,"ab98".into()));
    assert_eq!(filtered.indices,(9800..9900).rev().collect::<Vec<_>>());
}
