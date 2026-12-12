//! A display order is valid for exactly one published inventory cut and query.
//! Sorting operates on indexes. Allocate string cells only for the viewport or an explicit export.
use super::{Sort,TagRow};

type OrderKey = (Option<(u64,u64)>, Sort, bool, String);

pub(super) struct TagOrder {
    pub key:OrderKey,
    pub indices:Vec<usize>,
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
        Self{key,indices}
    }
}

pub(super) fn tag_values(t:&TagRow)->Vec<String>{
    vec![t.epc.clone(),t.antenna.map_or("-".into(),|a|a.to_string()),t.reads.to_string(),t.rssi.map_or("-".into(),|r|r.to_string())]
}
