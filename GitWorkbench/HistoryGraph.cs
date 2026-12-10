namespace GitWorkbench;

internal sealed record GraphEdge(int From, int To);
internal sealed record HistoryRow(HistoryEntry Commit, int Lane, GraphEdge[] In, GraphEdge[] Out, string Refs, int LaneCount = 1);

internal static class HistoryGraph
{
    public static HistoryRow[] Build(IReadOnlyList<HistoryEntry> entries, IReadOnlyDictionary<string, string> refs)
    {
        var lanes = new List<string?>();
        var rows = new List<HistoryRow>(entries.Count);
        foreach (var commit in entries)
        {
            int lane = lanes.IndexOf(commit.Hash);
            var incoming = new List<GraphEdge>();
            if (lane < 0) lane = Allocate(lanes, commit.Hash);
            else incoming.Add(new(lane, lane));
            for (int i = 0; i < lanes.Count; i++)
                if (i != lane && lanes[i] is not null) incoming.Add(new(i, i));

            lanes[lane] = null;
            var outgoing = incoming.Where(edge => edge.From != lane).ToList();
            var parents = commit.Parents.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parents.Length; i++)
            {
                int destination = lanes.IndexOf(parents[i]);
                if (destination < 0)
                {
                    if (i == 0) { lanes[lane] = parents[i]; destination = lane; }
                    else destination = Allocate(lanes, parents[i]);
                }
                outgoing.Add(new(lane, destination));
            }
            rows.Add(new(commit, lane, incoming.ToArray(), outgoing.ToArray(), refs.GetValueOrDefault(commit.Hash, "")));
        }
        return rows.Select(row => row with { LaneCount = lanes.Count }).ToArray();
    }

    private static int Allocate(List<string?> lanes, string hash)
    {
        int index = lanes.IndexOf(null);
        if (index >= 0) lanes[index] = hash;
        else { index = lanes.Count; lanes.Add(hash); }
        return index;
    }

    public static bool Matches(HistoryRow row, string query) =>
        row.Commit.Subject.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.Commit.Author.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.Commit.Hash.Contains(query, StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string> RefLabels(string output, string branch, string head)
    {
        var labels = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var record in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = record.TrimEnd('\r').Split('\t');
            if (parts.Length != 3) continue;
            var name = parts[2];
            string label = name.StartsWith("refs/heads/") ? (name[11..] == branch ? "현재 · " : "로컬 · ") + name[11..] :
                name.StartsWith("refs/remotes/") ? "원격 · " + name[13..] :
                name.StartsWith("refs/tags/") ? "태그 · " + name[10..] : "";
            if (label.Length == 0) continue;
            string hash = parts[1].Length > 0 ? parts[1] : parts[0];
            if (!labels.TryGetValue(hash, out var group)) labels[hash] = group = [];
            group.Add(label);
        }
        if (branch == "(detached)" && head.Length > 0)
        {
            if (!labels.TryGetValue(head, out var group)) labels[head] = group = [];
            group.Insert(0, "분리된 HEAD");
        }
        return labels.ToDictionary(item => item.Key, item => string.Join("  /  ", item.Value), StringComparer.Ordinal);
    }
}
