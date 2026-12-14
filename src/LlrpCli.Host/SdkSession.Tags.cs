using System.Diagnostics;

namespace LlrpCli.Host;

internal sealed partial class SdkSession
{
    private readonly object snapshotGate = new();
    private long tagEpoch = 1;
    private long tagRevision;

    // Called only under tagsGate. Revisions are per inventory, including stops.
    private void ResetTrackedTags()
    {
        tags.Clear();
        tagEpoch++;
        tagRevision = 0;
    }

    private void Snapshot()
    {
        // Order the final stopped frame after any in-flight running frame.
        // Keep sorting, serialization and pipe backpressure off the report lock.
        lock (snapshotGate)
        {
            KeyValuePair<string, Observation>[] entries;
            long epoch, revision, reads, rate, missed, lost;
            bool active;
            lock (tagsGate)
            {
                long now = Stopwatch.GetTimestamp();
                double elapsed = Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds;
                active = Volatile.Read(ref running);
                reads = total;
                rate = active && elapsed > 0 ? (long)Math.Round((reads - lastTotal) / elapsed) : 0;
                lastTotal = reads;
                lastTick = now;
                epoch = tagEpoch;
                revision = tagRevision;
                missed = untracked;
                lost = inventory?.DroppedReportCount ?? 0;
                entries = tags.ToArray();
            }
            var sample = entries.OrderByDescending(pair => pair.Value.Reads)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(MaxTelemetrySample)
                .Select(pair => new { epc = pair.Key, pair.Value.Antenna, pair.Value.Reads, pair.Value.Rssi });
            Send(new { type = "inventory", running = active, total = reads, unique = entries.Length,
                rate, tags = sample, untracked = missed, dropped = lost, epoch, revision });
        }
    }

    // Pull-based backpressure. One immutable cut, at most 10k records, sent in
    // bounded NDJSON lines. No retained per-client change journal is necessary.
    private void SendTagView(HostProtocol.TagQuery query)
    {
        long epoch, revision, after;
        int totalTracked;
        KeyValuePair<string, Observation>[] changes;
        lock (tagsGate)
        {
            epoch = tagEpoch;
            revision = tagRevision;
            after = query.Epoch == epoch && query.After <= revision ? query.After : 0;
            totalTracked = tags.Count;
            changes = tags.Where(pair => pair.Value.Revision > after).ToArray();
        }
        // A maximal EPCData bit array needs 16,384 hex characters.
        const int page = 48;
        for (int offset = 0; ; offset += page)
        {
            int count = Math.Min(page, changes.Length - offset);
            bool last = offset + count == changes.Length;
            var rows = changes.Skip(offset).Take(count)
                .Select(pair => new { epc = pair.Key, pair.Value.Antenna, pair.Value.Reads, pair.Value.Rssi });
            Send(new { type = "tag_view", epoch, revision, after, offset, last, totalTracked, rows });
            if (last)
            {
                break;
            }
        }
    }
}
