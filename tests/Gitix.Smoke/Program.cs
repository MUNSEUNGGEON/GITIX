using GitWorkbench;

var git = new GitClient(_ => {});
var folder = Directory.CreateTempSubdirectory("gitix-smoke-").FullName;
try
{
    async Task<string> Run(params string[] args)
    {
        var result = await git.Run(folder, default, args);
        if (result.Code != 0) throw new Exception($"git {args[0]}: {result.Error}");
        return result.Output;
    }
    async Task Commit(string file, string summary)
    {
        File.WriteAllText(Path.Combine(folder, file), summary + "\n");
        await Run("add", "--", file);
        await Run("commit", "-m", summary);
    }
    await Run("init", "-b", "main");
    await Run("config", "--local", "user.name", "테스트 작성자");
    await Run("config", "--local", "user.email", "test@example.invalid");
    await Commit("한글 [파일].txt", "첫 커밋");
    await Run("switch", "-c", "feature");
    await Commit("feature.txt", "Feature change");
    await Run("switch", "--", "main");
    await Commit("main.txt", "Main change");
    await Run("merge", "--no-ff", "--no-edit", "feature");
    await Run("tag", "-a", "v1", "-m", "tag");
    string entries = await Run("log", "--topo-order", "-z", "-n", "300", "--format=%H%x00%P%x00%an%x00%ad%x00%s", "--date=short", "HEAD");
    string refs = await Run("for-each-ref", "--format=%(objectname)%09%(*objectname)%09%(refname)", "refs/heads", "refs/tags");
    var rows = HistoryGraph.Build(HistoryEntry.Parse(entries), HistoryGraph.RefLabels(refs, "main", ""));
    Require(rows.Length == 4 && rows[0].Out.Length == 2 && rows[0].Out.Select(edge => edge.To).Distinct().Count() == 2,
        "Merge fan-out connects two distinct parent lanes");
    Require(rows[0].Refs.Contains("현재 · main") && rows[0].Refs.Contains("태그 · v1"), "Branch and peeled annotated tag labels");
    Require(rows.Count(row => HistoryGraph.Matches(row, "FEATURE")) >= 1 &&
        rows.All(row => HistoryGraph.Matches(row, "테스트 작성자")) &&
        HistoryGraph.Matches(rows[0], rows[0].Commit.ShortHash) &&
        rows.All(row => !HistoryGraph.Matches(row, "no-such-result")), "Search by message, author and hash");
    var root = rows.Single(row => row.Commit.FirstParent is null).Commit;
    var files = CommitFile.Parse(await Run(root.DiffArguments(true)));
    Require(files.Single().Path == "한글 [파일].txt", "Root commit with literal Korean path");
    Console.WriteLine("History graph and search passed");

    var integration = new GitIntegration(git);
    const string conflict = "한글 [충돌].txt";
    await Commit(conflict, "base");
    await Run("switch", "-c", "other");
    await Commit(conflict, "other-side");
    await Run("switch", "--", "main");
    await Commit(conflict, "main-side");
    await Run("branch", "rebase-target");
    await Run("switch", "--", "other");
    string before = (await Run("rev-parse", "HEAD")).Trim();
    await Reject(() => integration.Start(folder, IntegrationKind.Merge, "rebase-target", default, "main"), "브랜치가 바뀌었습니다");
    string draft = Path.Combine(folder, "untracked.txt");
    File.WriteAllText(draft, "pending");
    await Reject(() => integration.Start(folder, IntegrationKind.Rebase, "rebase-target", default), "작업 폴더를 정리");
    Require(File.ReadAllText(draft) == "pending", "Rejected operations preserve local work");
    File.Delete(draft);
    foreach (var kind in new[] { IntegrationKind.Merge, IntegrationKind.Rebase })
    {
        var start = await integration.Start(folder, kind, "rebase-target", default);
        Require(start.Code != 0 && await integration.Inspect(folder, default) == kind, $"{kind} conflicts detected");
        try { await integration.Finish(folder, kind, false, default); throw new Exception("Unresolved conflicts accepted"); }
        catch (InvalidOperationException error) when (error.Message.Contains("충돌")) { }
        Require((await integration.Finish(folder, kind, true, default)).Code == 0 &&
            (await Run("rev-parse", "HEAD")).Trim() == before, $"{kind} abort restores branch");
    }
    // Use separate branches so the successful merge does not consume the rebase fixture.
    await Run("branch", "merge-continue");
    foreach (var kind in new[] { IntegrationKind.Merge, IntegrationKind.Rebase })
    {
        await Run("switch", "--", kind == IntegrationKind.Merge ? "merge-continue" : "other");
        Require((await integration.Start(folder, kind, "rebase-target", default)).Code != 0, $"{kind} started with conflict");
        File.WriteAllText(Path.Combine(folder, conflict), "resolved\n");
        var resolved = await integration.Resolve(folder, conflict, default);
        Require(resolved.Code == 0, $"Resolve literal path: {resolved.Error}");
        var finish = await integration.Finish(folder, kind, false, default);
        Require(finish.Code == 0 && await integration.Inspect(folder, default) == IntegrationKind.None, $"{kind} continues: {finish.Error}");
    }
    Console.WriteLine("Merge and rebase conflict detection, abort, resolution and continuation passed");
}
finally
{
    foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
    Directory.Delete(folder, recursive: true);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task Reject(Func<Task> action, string message)
{
    try { await action(); }
    catch (InvalidOperationException error) when (error.Message.Contains(message, StringComparison.Ordinal)) { return; }
    throw new InvalidOperationException($"Expected refusal: {message}");
}
