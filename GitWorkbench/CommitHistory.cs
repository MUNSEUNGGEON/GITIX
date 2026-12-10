namespace GitWorkbench;

internal sealed record HistoryEntry(string Hash, string Parents, string Author, string Date, string Subject)
{
    public string ShortHash => Hash[..Math.Min(Hash.Length, 8)];
    public string? FirstParent => Parents.Length == 0 ? null : Parents.Split(' ', 2)[0];

    public static HistoryEntry[] Parse(string history)
    {
        var fields = history.Split('\0');
        var entries = new List<HistoryEntry>();
        for (int i = 0; i + 4 < fields.Length; i += 5)
            entries.Add(new(fields[i], fields[i + 1], fields[i + 2], fields[i + 3], fields[i + 4]));
        return entries.ToArray();
    }

    public string[] DiffArguments(bool stats, params string[] paths)
    {
        string[] format = stats ? ["--numstat", "-z"] : ["--patch"];
        string[] scope = FirstParent is { } parent
            ? ["diff", parent, Hash]
            : ["diff-tree", "--root", "-r", "--no-commit-id", Hash];
        return [.. scope, .. format, "--find-renames", "--no-color", "--no-ext-diff", "--no-textconv", "--", .. paths];
    }
}

internal sealed record CommitFile(string Path, string? OldPath, int? Added, int? Removed)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Tooltip => OldPath is null ? Path : $"{OldPath} → {Path}";
    public string Summary => Added is null ? "바이너리" :
        OldPath is not null && Added == 0 && Removed == 0 ? "이름 변경" : $"+{Added}  −{Removed}";
    public string[] Paths => OldPath is null ? [Path] : [OldPath, Path];

    public static CommitFile[] Parse(string output)
    {
        var records = output.Split('\0');
        var files = new List<CommitFile>();
        for (int i = 0; i < records.Length; i++)
        {
            var parts = records[i].Split('\t', 3);
            if (parts.Length != 3) continue;
            string path = parts[2];
            string? oldPath = null;
            if (path.Length == 0 && i + 2 < records.Length)
            {
                oldPath = records[++i];
                path = records[++i];
            }
            if (path.Length == 0) continue;
            files.Add(new(path, oldPath, int.TryParse(parts[0], out int added) ? added : null,
                int.TryParse(parts[1], out int removed) ? removed : null));
        }
        return files.ToArray();
    }
}
