//! Presentation state for one reader session. Never issues device commands.
use super::{Value,TelemetryStatus,grok_ui::telemetry::RateTrend};
use std::time::Instant;
pub(crate) const MAX_TAG_SAMPLE: usize = 32;

#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct TagRow {
    pub epc: String,
    pub antenna: Option<u64>,
    pub reads: u64,
    pub rssi: Option<i64>,
}
pub(crate) fn tag_rows(value: &Value) -> Vec<TagRow> {
    value.as_array().into_iter().flatten().filter_map(|row| {
        let epc = row["epc"].as_str()?;
        if epc.is_empty() || epc.len() > 128 || !epc.bytes().all(|b| b.is_ascii_hexdigit()) { return None; }
        Some(TagRow {
            epc: epc.to_owned(),
            antenna: row["antenna"].as_u64(),
            reads: row["reads"].as_u64()?,
            rssi: row["rssi"].as_i64(),
        })
    }).take(MAX_TAG_SAMPLE).collect()
}

#[derive(Default)]
pub(crate) struct InventoryView{
    pub sample:Vec<TagRow>,
    pub running:bool,
    pub status:Option<TelemetryStatus>,
    pub trend:RateTrend,
}
impl InventoryView{
    /// A run transition or counter rollback invalidates operation targets.
    pub fn update(&mut self,mut status:TelemetryStatus,rows:&Value,now:Instant)->bool{
        let reset=self.status.is_some_and(|p|p.running!=status.running||status.reads<p.reads);
        self.sample=tag_rows(rows);
        self.running=status.running;
        status.sample=self.sample.len();
        self.trend.observe(status,now);
        self.status=Some(status);
        reset
    }
}
