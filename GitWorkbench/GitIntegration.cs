using System.IO;

namespace GitWorkbench;

internal enum IntegrationKind { None, Merge, Rebase, Other }

internal sealed class GitIntegration(GitClient git)
{
    public async Task<IntegrationKind> Inspect(string directory, CancellationToken token)
    {
        var result = await git.Run(directory, token, "rev-parse", "--path-format=absolute",
            "--git-path", "MERGE_HEAD", "--git-path", "rebase-merge", "--git-path", "rebase-apply",
            "--git-path", "CHERRY_PICK_HEAD", "--git-path", "REVERT_HEAD", "--git-path", "sequencer", "--git-path", "BISECT_START");
        if (result.Code != 0) throw new InvalidOperationException(GitClient.SafeError(result.Error));
        var paths = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimEnd('\r')).ToArray();
        if (paths.Length != 7) throw new InvalidOperationException("진행 중인 Git 작업을 확인할 수 없습니다.");
        if (Directory.Exists(paths[1]) || Directory.Exists(paths[2]))
        {
            // git am also uses rebase-apply, but has no rebase continuation.
            return File.Exists(Path.Combine(paths[2], "applying")) ? IntegrationKind.Other : IntegrationKind.Rebase;
        }
        if (File.Exists(paths[0])) return IntegrationKind.Merge;
        if (paths.Skip(3).Any(path => File.Exists(path) || Directory.Exists(path))) return IntegrationKind.Other;
        return IntegrationKind.None;
    }

    public async Task<GitResult> Start(string directory, IntegrationKind kind, string branch, CancellationToken token,
        string? expectedCurrentBranch = null)
    {
        if (kind is not (IntegrationKind.Merge or IntegrationKind.Rebase))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (await Inspect(directory, token) != IntegrationKind.None)
            throw new InvalidOperationException("진행 중인 Git 작업을 먼저 완료하거나 중단하세요.");
        var result = await git.Run(directory, token, "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all");
        if (result.Code != 0) throw new InvalidOperationException(GitClient.SafeError(result.Error));
        var status = RepoStatus.Parse(result.Output);
        if (expectedCurrentBranch is not null && status.Branch != expectedCurrentBranch)
            throw new InvalidOperationException("현재 브랜치가 바뀌었습니다. 새로고침 후 작업 대상을 다시 확인하세요.");
        if (status.Initial || status.Branch is "" or "(detached)" || status.Files.Count > 0)
            throw new InvalidOperationException("커밋이 있는 로컬 브랜치에서 작업 폴더를 정리한 후 시작하세요. 변경은 커밋하거나 Stash에 보관할 수 있습니다.");
        if (status.Branch == branch)
            throw new InvalidOperationException("현재 브랜치와 다른 브랜치를 선택하세요.");
        string target = "refs/heads/" + branch;
        var reference = await git.Run(directory, token, "show-ref", "--verify", "--hash", target);
        if (reference.Code != 0) throw new InvalidOperationException("선택한 로컬 브랜치가 없습니다. 새로고침한 뒤 다시 선택하세요.");
        // Use the verified object id rather than passing arbitrary user input.
        string hash = reference.Output.Trim();
        return kind == IntegrationKind.Merge
            ? await git.Run(directory, token, "merge", "--no-autostash", "--no-edit", "--", hash)
            : await git.RunWithExistingMessage(directory, token, "rebase", "--no-autostash", "--no-update-refs", "--", hash);
    }

    public async Task<GitResult> Finish(string directory, IntegrationKind kind, bool abort, CancellationToken token)
    {
        if (kind is not (IntegrationKind.Merge or IntegrationKind.Rebase) || await Inspect(directory, token) != kind)
            throw new InvalidOperationException("진행 중인 병합 또는 리베이스 상태가 바뀌었습니다. 새로고침하세요.");
        string command = kind == IntegrationKind.Merge ? "merge" : "rebase";
        if (!abort)
        {
            var state = await git.Run(directory, token, "status", "--porcelain=v2", "-z");
            if (state.Code != 0) throw new InvalidOperationException(GitClient.SafeError(state.Error));
            if (RepoStatus.Parse(state.Output).Files.Any(file => file.Conflicted))
                throw new InvalidOperationException("남은 충돌을 모두 해결한 뒤 계속하세요.");
        }
        return await git.RunWithExistingMessage(directory, token, command, abort ? "--abort" : "--continue");
    }

    public async Task<GitResult> Resolve(string directory, string path, CancellationToken token)
    {
        if (await Inspect(directory, token) is not (IntegrationKind.Merge or IntegrationKind.Rebase))
            throw new InvalidOperationException("진행 중인 병합 또는 리베이스가 없습니다.");
        var result = await git.Run(directory, token, "status", "--porcelain=v2", "-z", "--", path);
        if (result.Code != 0) throw new InvalidOperationException(GitClient.SafeError(result.Error));
        if (!RepoStatus.Parse(result.Output).Files.Any(file => file.Path == path && file.Conflicted))
            throw new InvalidOperationException("선택한 파일은 이미 해결되었거나 충돌 목록에 없습니다.");
        return await git.Run(directory, token, "add", "-A", "--", path);
    }
}
