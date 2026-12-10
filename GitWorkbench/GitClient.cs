using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GitWorkbench;

internal sealed record GitResult(int Code, string Output, string Error);
internal sealed record CommitUndo(string Branch, string Head, string Parent, string Summary);
internal sealed record ChangedFile(string Path, string? PreviousPath, string State, bool Submodule = false)
{
    public bool Untracked => State == "??";
    public bool Conflicted => State.Contains('U') || State is "AA" or "DD";
    public bool Staged => !Untracked && !Conflicted && State[0] != '.';
    public bool Unstaged => Untracked || Conflicted || State[1] != '.';
    public string Label => $"{State}   {Path}" + (PreviousPath is null ? "" : $"  ←  {PreviousPath}");
    public string Name => System.IO.Path.GetFileName(Path);
    public string? Folder => System.IO.Path.GetDirectoryName(Path);
    public string[] Paths => PreviousPath is null ? [Path] : [Path, PreviousPath];
    public bool CanDiscard => !Submodule && !Conflicted && !Untracked && State[1] is 'M' or 'D' or 'T';
    public string Badge => Conflicted ? "충돌" : Untracked ? "새 파일" :
        Staged && Unstaged ? "포함 + 수정" : Staged ? "포함됨" : State[1] switch
        {
            'D' => "삭제", 'R' => "이름 변경", 'T' => "유형 변경", _ => "수정"
        };
}

internal sealed record RepoStatus(string Branch, string? Upstream, int Ahead, int Behind, bool Initial, IReadOnlyList<ChangedFile> Files)
{
    public static RepoStatus Parse(string output)
    {
        string branch = "", oid = "";
        string? upstream = null;
        int ahead = 0, behind = 0;
        var files = new List<ChangedFile>();
        var records = output.Split('\0');
        for (int i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.StartsWith("# branch.head ")) branch = record[14..];
            else if (record.StartsWith("# branch.oid ")) oid = record[13..];
            else if (record.StartsWith("# branch.upstream ")) upstream = record[18..];
            else if (record.StartsWith("# branch.ab "))
            {
                var counts = record[12..].Split(' ');
                int.TryParse(counts[0].TrimStart('+'), out ahead);
                if (counts.Length > 1) int.TryParse(counts[1].TrimStart('-'), out behind);
            }
            else if (record.StartsWith("? ")) files.Add(new(record[2..], null, "??"));
            else if (record.Length > 2 && record[0] is '1' or '2' or 'u')
            {
                int fields = record[0] switch { '1' => 9, '2' => 10, _ => 11 };
                var parts = record.Split(' ', fields);
                if (parts.Length != fields) continue;
                string? oldPath = record[0] == '2' && i + 1 < records.Length ? records[++i] : null;
                files.Add(new(parts[^1], oldPath, parts[1], parts[2].StartsWith('S')));
            }
        }
        return new(branch, upstream, ahead, behind, oid == "(initial)", files);
    }
}

internal sealed class GitClient(Action<string> log)
{
    public string Executable { get; set; } = Locate();
    private static string Locate()
    {
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Where(path => System.IO.Path.IsPathFullyQualified(path))
            .Select(path => Path.Combine(path, "git.exe"))
            .Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
                .Select(path => Path.Combine(path, "Git", "cmd", "git.exe")));
        return candidates.FirstOrDefault(File.Exists) ?? "";
    }

    public Task<GitResult> Run(string? directory, CancellationToken token, params string[] args) =>
        RunCore(directory, token, keepCommitMessage: false, args);

    public Task<GitResult> RunWithExistingMessage(string directory, CancellationToken token, params string[] args) =>
        RunCore(directory, token, keepCommitMessage: true, args);

    private async Task<GitResult> RunCore(string? directory, CancellationToken token, bool keepCommitMessage, string[] args)
    {
        using var process = StartGit(directory, keepCommitMessage, args);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            await Stop(process);
            log("취소됨");
            throw;
        }
        string output = await stdout, error = await stderr;
        log($"종료 코드 {process.ExitCode}");
        return new(process.ExitCode, output, error);
    }

    public async Task<byte[]?> ReadBlob(string directory, string objectName, int byteLimit, CancellationToken token)
    {
        using var process = StartGit(directory, keepCommitMessage: false, ["cat-file", "blob", objectName]);
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            var bytes = await ReadLimited(process.StandardOutput.BaseStream, byteLimit, token);
            await process.WaitForExitAsync(token);
            await stderr;
            log($"종료 코드 {process.ExitCode}");
            return process.ExitCode == 0 ? bytes : null;
        }
        catch (OperationCanceledException)
        {
            await Stop(process);
            throw;
        }
        catch (PreviewLimitException)
        {
            await Stop(process);
            throw;
        }
    }

    internal static async Task<byte[]> ReadLimited(Stream stream, int byteLimit, CancellationToken token)
    {
        using var result = new MemoryStream();
        var buffer = new byte[65536];
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            if (result.Length + count > byteLimit) throw new PreviewLimitException();
            result.Write(buffer, 0, count);
        }
        return result.ToArray();
    }

    private static async Task Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        await process.WaitForExitAsync();
    }

    private Process StartGit(string? directory, bool keepCommitMessage, string[] args)
    {
        if (!Path.IsPathFullyQualified(Executable) || !File.Exists(Executable))
            throw new InvalidOperationException("설정에서 설치된 git.exe의 경로를 선택하세요.");
        var info = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = directory ?? Environment.SystemDirectory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("--no-pager");
        // Limit literal path handling to commands receiving file paths from the UI.
        // Stash runs its own Git commands and needs normal pathspec behavior.
        if (args[0] is "add" or "diff" or "diff-tree" or "restore" or "rm" or "status")
            info.ArgumentList.Add("--literal-pathspecs");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        foreach (string key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_NAMESPACE" })
            info.Environment.Remove(key);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        if (keepCommitMessage) info.Environment["GIT_EDITOR"] = ":";
        // Avoid logging commit messages, config values, remote URLs, and tool output.
        log("$ git " + args[0]);
        return Process.Start(info) ?? throw new InvalidOperationException("Git을 시작하지 못했습니다.");
    }

    public static string SafeError(string error) =>
        Regex.Replace(error.Trim(), @"(?:https?|ssh)://[^\s'""<>]+", "[원격 주소]");

    public async Task<CommitUndo> InspectCommitUndo(string directory, CancellationToken token)
    {
        async Task<string> Read(params string[] args)
        {
            var result = await Run(directory, token, args);
            if (result.Code != 0) throw new InvalidOperationException(SafeError(result.Error));
            return result.Output.TrimEnd('\r', '\n');
        }

        var branch = await Run(directory, token, "symbolic-ref", "--quiet", "HEAD");
        if (branch.Code != 0) throw new InvalidOperationException("브랜치를 선택한 상태에서 커밋을 취소하세요.");
        var operationPaths = await Read("rev-parse", "--path-format=absolute",
            "--git-path", "MERGE_HEAD", "--git-path", "CHERRY_PICK_HEAD", "--git-path", "REVERT_HEAD",
            "--git-path", "rebase-merge", "--git-path", "rebase-apply", "--git-path", "sequencer", "--git-path", "BISECT_START");
        if (operationPaths.Split('\n').Select(path => path.TrimEnd('\r'))
            .Any(path => File.Exists(path) || Directory.Exists(path)))
            throw new InvalidOperationException("진행 중인 Git 작업을 먼저 완료하거나 중단하세요.");

        var status = RepoStatus.Parse(await Read("status", "--porcelain=v2", "--branch", "-z", "--untracked-files=no"));
        if (status.Initial) throw new InvalidOperationException("취소할 커밋이 없습니다.");
        if (status.Files.Any(file => file.Conflicted)) throw new InvalidOperationException("충돌 상태에서는 커밋을 취소할 수 없습니다.");
        var commit = (await Read("log", "-1", "--format=%H%x09%P%x09%s", "HEAD")).Split('\t', 3);
        if (commit.Length != 3 || commit[1].Length == 0)
            throw new InvalidOperationException("첫 커밋은 이 기능으로 취소할 수 없습니다.");
        if (commit[1].Contains(' '))
            throw new InvalidOperationException("병합 커밋은 이 기능으로 취소할 수 없습니다.");
        var knownRemotes = await Read("for-each-ref", "--format=%(refname:short)", "--contains", commit[0], "refs/remotes");
        if (knownRemotes.Length > 0)
            throw new InvalidOperationException("원격 추적 브랜치에 포함된 커밋입니다. 이력을 유지하려면 Revert를 사용하세요.");
        return new(branch.Output.TrimEnd('\r', '\n'), commit[0], commit[1], commit[2]);
    }

    public async Task UndoLastCommit(string directory, CommitUndo expected, CancellationToken token)
    {
        if (await InspectCommitUndo(directory, token) != expected)
            throw new InvalidOperationException("현재 브랜치 또는 마지막 커밋이 바뀌었습니다. 다시 확인하세요.");
        var result = await Run(directory, token, "reset", "--soft", expected.Parent);
        if (result.Code != 0) throw new InvalidOperationException(SafeError(result.Error));
    }
}

internal sealed class PreviewLimitException : IOException { }
