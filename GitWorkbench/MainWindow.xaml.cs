using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace GitWorkbench;

public partial class MainWindow : Window
{
    private sealed record Preferences(string? GitPath, string[] Recent, bool LightTheme = false, bool SidebarCollapsed = false);
    private sealed record StashEntry(string Hash, string Label);
    private sealed record WorkspaceRepo(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/', '\\')) + " · " + Path;
    }
    private sealed record WorkspaceState(string Draft, string Remote, int Page, int Diff, int HistoryScope, string Query,
        string? File, string? Commit);
    private readonly string settingsFile;
    private readonly GitClient git;
    private readonly List<string> recent = [];
    private readonly Dictionary<string, WorkspaceState> workspaceStates = new(StringComparer.OrdinalIgnoreCase);
    private bool syncingWorkspaces;
    private CancellationTokenSource? job;
    private CancellationTokenSource? preview;
    private CancellationTokenSource? historyPreview;
    private bool ShowHistoryDetailsPending { get; set; } = true;
    private string? repo;
    private RepoStatus? status;
    private bool updating;
    private bool lightTheme;
    private bool sidebarCollapsed;
    private HistoryRow[] historyRows = [];

    public MainWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitWorkbench", "settings.json"), checkGitOnLoad: true) { }

    internal MainWindow(string preferencesFile, bool checkGitOnLoad)
    {
        settingsFile = preferencesFile;
        InitializeComponent();
        git = new GitClient(Log);
        ReadPreferences();
        SyncWorkspaces();
        ApplyTheme();
        ApplySidebar();
        UpdateNavigation();
        if (checkGitOnLoad) Loaded += async (_, _) => await RunJob("Git 확인", CheckGit);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (job is not null)
        {
            e.Cancel = true;
            job.Cancel();
            StatusLine.Text = "작업을 취소하는 중입니다. 완료 후 창을 닫으세요.";
        }
        else
        {
            preview?.Cancel();
            historyPreview?.Cancel();
        }
        base.OnClosing(e);
    }

    private void Caption_Minimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Caption_Close(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void Caption_MaximizeRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Caption_StateChanged(object? sender, EventArgs e)
    {
        if (CaptionSizeGlyph is null) return;
        bool maximized = WindowState == WindowState.Maximized;
        CaptionSizeGlyph.Data = Geometry.Parse(maximized
            ? "M3.5,3.5 V1.5 H10.5 V8.5 H8.5 M1.5,3.5 H8.5 V10.5 H1.5 Z"
            : "M1.5,1.5 H10.5 V10.5 H1.5 Z");
        string label = maximized ? "이전 크기로 복원" : "최대화";
        CaptionSizeButton.ToolTip = label;
        AutomationProperties.SetName(CaptionSizeButton, label);
    }

    private void Caption_SystemMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        Point origin = button.PointToScreen(new Point(0, button.ActualHeight));
        SystemCommands.ShowSystemMenu(this, target.TransformFromDevice.Transform(origin));
    }

    private void ReadPreferences()
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(settingsFile));
            if (saved?.GitPath is { } path && File.Exists(path)) git.Executable = path;
            if (saved?.Recent is { } paths) recent.AddRange(paths.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase));
            lightTheme = saved?.LightTheme == true;
            sidebarCollapsed = saved?.SidebarCollapsed == true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Log("앱 설정을 읽을 수 없습니다.");
        }
    }

    private void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllText(settingsFile, JsonSerializer.Serialize(
                new Preferences(git.Executable, recent.ToArray(), lightTheme, sidebarCollapsed)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log("앱 설정을 저장할 수 없습니다.");
        }
    }

    private void Log(string line)
    {
        if (CommandLog.Text.Length > 24_000) CommandLog.Text = CommandLog.Text[^16_000..];
        CommandLog.AppendText($"{DateTime.Now:HH:mm:ss}  {line}{Environment.NewLine}");
        CommandLog.ScrollToEnd();
    }

    private async Task<string> Git(string? folder, CancellationToken token, params string[] args)
    {
        var result = await git.Run(folder, token, args);
        if (result.Code != 0)
            throw new InvalidOperationException(GitClient.SafeError(result.Error) is { Length: > 0 } error
                ? error : $"Git 실행 실패 (종료 코드 {result.Code})");
        return result.Output.TrimEnd('\r', '\n');
    }

    private async Task RunJob(string label, Func<CancellationToken, Task> operation, bool needsRepo = false)
    {
        if (job is not null) return;
        if (needsRepo && repo is null) { StatusLine.Text = "먼저 저장소를 열어 주세요."; return; }
        if (preview is { } activePreview)
        {
            activePreview.Cancel();
            preview = null;
        }
        if (historyPreview is { } activeHistoryPreview)
        {
            activeHistoryPreview.Cancel();
            ShowHistoryDetailsPending = true;
        }
        using var cancellation = new CancellationTokenSource();
        job = cancellation;
        UpdateActionButtons();
        CancelButton.IsEnabled = true;
        StatusLine.Text = $"{label} 중…";
        string result;
        try { await operation(cancellation.Token); result = $"{label} 완료"; }
        catch (OperationCanceledException)
        {
            result = $"{label} 취소됨 · 저장소 상태를 다시 확인했습니다.";
            if (repo is not null)
            {
                try { await Refresh(CancellationToken.None); }
                catch (Exception error) { result = $"취소 후 새로고침 실패 · {error.Message}"; }
            }
            else result = $"{label} 취소됨";
        }
        catch (Exception error)
        {
            result = $"{label} 실패 · {error.Message.ReplaceLineEndings(" ")}";
            MessageBox.Show(this, error.Message, label + " 실패", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { job = null; CancelButton.IsEnabled = false; UpdateActionButtons(); }
        StatusLine.Text = result;
        if (Views.SelectedIndex == 1) await LoadDiff();
        if (Views.SelectedIndex == 2 && ShowHistoryDetailsPending) await LoadCommitDetails();
    }

    private async Task CheckGit(CancellationToken token)
    {
        GitPath.Text = git.Executable.Length == 0 ? "Git 실행 파일을 선택하세요." : git.Executable;
        string version = await Git(null, token, "--version");
        GitPath.Text += Environment.NewLine + version;
    }

    private async Task OpenRepo(string folder, CancellationToken token)
    {
        string root = await Git(folder, token, "rev-parse", "--show-toplevel");
        root = Path.GetFullPath(root);
        var nextStatus = await GetStatus(root, token);
        bool different = !string.Equals(root, repo, StringComparison.OrdinalIgnoreCase);
        WorkspaceState? state = null;
        if (different)
        {
            SaveWorkspaceState();
            workspaceStates.TryGetValue(root, out state);
            updating = true;
            CommitMessage.Text = state?.Draft ?? "";
            RemoteName.Text = state?.Remote ?? "origin";
            DiffMode.SelectedIndex = state?.Diff ?? 0;
            HistoryScope.SelectedIndex = state?.HistoryScope ?? 0;
            HistorySearch.Text = state?.Query ?? "";
            NewBranch.Clear();
            Files.ItemsSource = null;
            History.ItemsSource = null;
            updating = false;
        }
        repo = root;
        ApplyStatus(nextStatus);
        recent.RemoveAll(path => string.Equals(path, root, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, root);
        SyncWorkspaces();
        SavePreferences();
        await LoadRepositoryDetails(token);
        if (different)
        {
            updating = true;
            try
            {
                if (state?.File is { } file && nextStatus.Files.FirstOrDefault(item => item.Path == file) is { } changed)
                    Files.SelectedItem = changed;
                if (state?.Commit is { } hash &&
                    History.Items.OfType<HistoryRow>().FirstOrDefault(item => item.Commit.Hash == hash) is { } row)
                    History.SelectedItem = row;
            }
            finally { updating = false; }
            Views.SelectedIndex = state?.Page ?? 0;
        }
    }

    private void SaveWorkspaceState()
    {
        if (repo is null) return;
        workspaceStates[repo] = new(CommitMessage.Text, RemoteName.Text, Views.SelectedIndex, DiffMode.SelectedIndex,
            HistoryScope.SelectedIndex, HistorySearch.Text, (Files.SelectedItem as ChangedFile)?.Path,
            (History.SelectedItem as HistoryRow)?.Commit.Hash);
    }

    private void SyncWorkspaces()
    {
        syncingWorkspaces = true;
        try
        {
            RecentRepos.ItemsSource = recent.ToArray();
            RecentRepos.SelectedItem = repo;
            var entries = recent.Select(path => new WorkspaceRepo(path)).ToArray();
            WorkspaceRepos.ItemsSource = entries;
            WorkspaceRepos.SelectedItem = entries.FirstOrDefault(item => item.Path.Equals(repo, StringComparison.OrdinalIgnoreCase));
        }
        finally { syncingWorkspaces = false; }
        UpdateActionButtons();
    }

    private async void Workspace_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (syncingWorkspaces || job is not null || WorkspaceRepos.SelectedItem is not WorkspaceRepo selected ||
            selected.Path.Equals(repo, StringComparison.OrdinalIgnoreCase)) return;
        await RunJob("저장소 전환", ct => OpenRepo(selected.Path, ct));
        SyncWorkspaces();
    }

    private void ForgetRepo_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || repo is null) return;
        if (MessageBox.Show(this, "현재 저장소를 GITIX 목록에서 빼시겠습니까? 디스크의 파일과 Git 기록은 그대로 유지됩니다.",
            "저장소 등록 해제", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (CommitMessage.Text.Length > 0)
        {
            if (MessageBox.Show(this, "앱에 입력해 둔 커밋 메시지도 지워집니다. 계속하시겠습니까?",
                "커밋 초안", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        preview?.Cancel();
        historyPreview?.Cancel();
        workspaceStates.Remove(repo);
        recent.RemoveAll(path => path.Equals(repo, StringComparison.OrdinalIgnoreCase));
        repo = null;
        status = null;
        updating = true;
        Files.ItemsSource = History.ItemsSource = Stashes.ItemsSource = Branches.ItemsSource = null;
        historyRows = [];
        ClearCommitDetails();
        CommitMessage.Clear();
        HistorySearch.Clear();
        RemoteName.Text = "origin";
        RemoteUrl.Clear();
        AuthorName.Clear();
        AuthorEmail.Clear();
        updating = false;
        RepoTitle.Text = "저장소를 선택하세요";
        RepoPath.Text = "로컬 Git 작업 공간";
        StatusBranch.Text = "";
        HomeBranch.Text = "저장소 선택";
        HomeTracking.Text = "로컬 폴더를 열어 Git 작업을 시작하세요.";
        ChangedCount.Text = AheadCount.Text = "—";
        StageCount.Text = "스테이징 —";
        BehindCount.Text = "추적 브랜치 기준";
        HistoryBranch.Text = "저장소를 선택하면 현재 브랜치가 표시됩니다.";
        HistoryUpstream.Text = "원격 미연결";
        ChangesSummary.Text = "저장소를 열어 파일 변경을 확인하세요.";
        Views.SelectedIndex = 0;
        SyncWorkspaces();
        SavePreferences();
        StatusLine.Text = "저장소 등록을 해제했습니다.";
    }

    private async Task<RepoStatus> GetStatus(string folder, CancellationToken token) =>
        RepoStatus.Parse(await Git(folder, token, "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all"));

    private async Task Refresh(CancellationToken token)
    {
        if (repo is null) return;
        ApplyStatus(await GetStatus(repo, token));
        await LoadRepositoryDetails(token);
    }

    private void ApplyStatus(RepoStatus value)
    {
        status = value;
        RepoTitle.Text = Path.GetFileName(repo) + "  ·  " + value.Branch;
        RepoPath.Text = repo;
        StatusBranch.Text = value.Branch == "(detached)" ? "분리된 HEAD" : value.Branch;
        HomeBranch.Text = value.Branch == "(detached)" ? "분리된 HEAD" : value.Branch;
        HomeTracking.Text = value.Upstream is { } upstream ? $"추적 브랜치 {upstream}"
            : value.Initial ? "첫 커밋을 만들 수 있습니다." : "추적 브랜치가 연결되어 있지 않습니다.";
        HistoryBranch.Text = $"현재 브랜치   {HomeBranch.Text}";
        HistoryUpstream.Text = value.Upstream is { } remote
            ? $"{remote}   ·   ↑ {value.Ahead}   ↓ {value.Behind}" : "추적 브랜치 없음";
        ChangedCount.Text = value.Files.Count.ToString();
        StageCount.Text = $"스테이징 {value.Files.Count(file => file.Staged)}개";
        ChangesSummary.Text = value.Files.Count == 0 ? "작업 폴더가 깨끗합니다." :
            $"변경 파일 {value.Files.Count}개  ·  커밋에 포함 {value.Files.Count(file => file.Staged)}개";
        AheadCount.Text = value.Upstream is null ? "—" : $"↑ {value.Ahead}";
        BehindCount.Text = value.Upstream is null ? "첫 Push에서 연결" : $"↓ {value.Behind}개 가져오기 대기";
        string? selected = (Files.SelectedItem as ChangedFile)?.Path;
        updating = true;
        Files.ItemsSource = value.Files;
        Files.SelectedItem = value.Files.FirstOrDefault(file => file.Path == selected) ?? value.Files.FirstOrDefault();
        updating = false;
        UpdateActionButtons();
    }

    private async Task LoadRepositoryDetails(CancellationToken token)
    {
        var branches = await Git(repo, token, "for-each-ref", "--format=%(refname:short)", "refs/heads");
        Branches.ItemsSource = branches.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
        Branches.SelectedItem = status?.Branch;
        await LoadHistory(token);
        AuthorName.Text = await Optional(token, "config", "--get", "user.name");
        AuthorEmail.Text = await Optional(token, "config", "--get", "user.email");
        RemoteUrl.Text = string.IsNullOrWhiteSpace(RemoteName.Text) ? ""
            : await Optional(token, "remote", "get-url", "--", RemoteName.Text.Trim());
        var stashes = await Git(repo, token, "stash", "list", "--format=%H%x09%gd   %gs");
        string? selectedStash = (Stashes.SelectedItem as StashEntry)?.Hash;
        var entries = stashes.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\t', 2)).Where(parts => parts.Length == 2)
            .Select(parts => new StashEntry(parts[0], parts[1])).ToArray();
        Stashes.ItemsSource = entries;
        Stashes.SelectedItem = entries.FirstOrDefault(entry => entry.Hash == selectedStash) ?? entries.FirstOrDefault();
    }

    private async Task LoadHistory(CancellationToken token)
    {
        bool all = HistoryScope.SelectedIndex == 1;
        string[] refs = all ? (status?.Initial == false ? ["--branches", "--remotes", "--tags", "HEAD"] : ["--branches", "--remotes", "--tags"]) : ["HEAD"];
        string history = all || status?.Initial == false
            ? await Git(repo, token, ["log", "--topo-order", "-z", "-n", "300", "--format=%H%x00%P%x00%an%x00%ad%x00%s", "--date=short", .. refs])
            : "";
        var commits = HistoryEntry.Parse(history);
        string refOutput = await Git(repo, token, "for-each-ref", "--format=%(objectname)%09%(*objectname)%09%(refname)",
            "refs/heads", "refs/remotes", "refs/tags");
        string head = status?.Branch == "(detached)" ? await Git(repo, token, "rev-parse", "HEAD") : "";
        historyRows = HistoryGraph.Build(commits, HistoryGraph.RefLabels(refOutput, status?.Branch ?? "", head));
        ApplyHistoryFilter();
    }

    private void ApplyHistoryFilter()
    {
        string query = HistorySearch.Text.Trim();
        var previous = (History.SelectedItem as HistoryRow)?.Commit.Hash;
        var matches = query.Length == 0 ? historyRows : historyRows.Where(row => HistoryGraph.Matches(row, query)).ToArray();
        updating = true;
        History.Tag = query.Length == 0;
        History.ItemsSource = matches;
        History.SelectedItem = matches.FirstOrDefault(row => row.Commit.Hash == previous) ?? matches.FirstOrDefault();
        ClearCommitDetails();
        ShowHistoryDetailsPending = true;
        updating = false;
        HistorySearchStatus.Text = $"최근 최대 300개 · {matches.Length}개" + (query.Length > 0 ? " · 검색 중 연결선 숨김" : "");
    }

    private async void HistoryScope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (repo is not null && !updating) await RunJob("이력 범위 변경", LoadHistory, true);
    }

    private async void HistorySearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (updating || History is null) return;
        historyPreview?.Cancel();
        ApplyHistoryFilter();
        await LoadCommitDetails();
    }

    private async Task<string> Optional(CancellationToken token, params string[] args)
    {
        var result = await git.Run(repo, token, args);
        return result.Code == 0 ? result.Output.TrimEnd('\r', '\n') : "";
    }

    private async Task LoadDiff()
    {
        if (job is not null || updating || repo is null) return;
        preview?.Cancel();
        if (Files.SelectedItem is not ChangedFile file) { PresentDiff("변경 파일을 선택하세요."); return; }
        using var request = new CancellationTokenSource();
        preview = request;
        try
        {
            bool staged = DiffMode.SelectedIndex == 1;
            if (staged && !file.Staged)
            {
                PresentDiff("스테이징된 변경이 없습니다.");
                return;
            }
            string[] arguments = file.Untracked
                ? ["diff", "--no-index", "--no-color", "--no-ext-diff", "--no-textconv", "--", "NUL", file.Path]
                : ["diff", "--no-color", "--no-ext-diff", "--no-textconv", .. staged ? new[] { "--cached" } : Array.Empty<string>(), "--", .. file.Paths];
            var result = await git.Run(repo, request.Token, arguments);
            if (!request.IsCancellationRequested)
                PresentDiff(result.Code == 0 || (file.Untracked && result.Code == 1)
                    ? result.Output : GitClient.SafeError(result.Error));
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!request.IsCancellationRequested) PresentDiff(error.Message); }
        finally { if (ReferenceEquals(preview, request)) preview = null; }
    }

    private void PresentDiff(string text) => PresentDiff(DiffText, text);

    private static void PresentDiff(RichTextBox destination, string text)
    {
        var document = new FlowDocument { PagePadding = new Thickness(10) };
        var block = new Paragraph { Margin = new Thickness(0) };
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Take(2000))
        {
            var run = new Run(line + "\n");
            if (line.StartsWith("+++ ") || line.StartsWith("--- ") || line.StartsWith("diff --git "))
                run.SetResourceReference(TextElement.ForegroundProperty, "Gitix.TextSecondaryBrush");
            else if (line.StartsWith('+')) run.SetResourceReference(TextElement.ForegroundProperty, "Gitix.SuccessBrush");
            else if (line.StartsWith('-')) run.SetResourceReference(TextElement.ForegroundProperty, "Gitix.DangerBrush");
            else if (line.StartsWith("@@")) run.SetResourceReference(TextElement.ForegroundProperty, "Gitix.InfoBrush");
            block.Inlines.Add(run);
        }
        if (text.Count(c => c == '\n') >= 2000) block.Inlines.Add(new Run("… 처음 2,000줄만 표시합니다."));
        document.Blocks.Add(block);
        destination.Document = document;
    }

    private string? ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "저장소 폴더 선택" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private string? AskText(string title, string label)
    {
        var box = new TextBox { Margin = new Thickness(0, 9, 0, 13) };
        var button = new Button { Content = "계속", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(button);
        var dialog = new Window { Owner = this, Title = title, Width = 480, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
            FontFamily = FontFamily, FontSize = FontSize };
        dialog.SetResourceReference(BackgroundProperty, "Gitix.SurfaceBrush");
        dialog.SetResourceReference(ForegroundProperty, "Gitix.TextBrush");
        box.SetResourceReference(Control.BackgroundProperty, "Gitix.WindowBrush");
        box.SetResourceReference(Control.ForegroundProperty, "Gitix.TextBrush");
        button.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => box.Focus();
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    private async void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string page })
        {
            Views.SelectedIndex = int.Parse(page);
            if (Views.SelectedIndex == 1) await LoadDiff();
        }
    }
    private async void View_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Views)) return;
        UpdateNavigation();
        if (Views.SelectedIndex == 2 && ShowHistoryDetailsPending) await LoadCommitDetails();
    }

    private void UpdateNavigation()
    {
        if (Views is null || Navigation is null) return;
        foreach (var button in Navigation.Children.OfType<Button>())
        {
            if (Equals(button.Tag, Views.SelectedIndex.ToString()))
                button.SetResourceReference(BackgroundProperty, "Gitix.SelectedBrush");
            else button.ClearValue(BackgroundProperty);
        }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        lightTheme = !lightTheme;
        ApplyTheme();
        SavePreferences();
    }

    private void ApplyTheme()
    {
        string theme = lightTheme ? "Light" : "Dark";
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/GITIX;component/Themes/Gitix.{theme}.xaml")
        };
        ThemeButton.Content = lightTheme ? "다크 모드" : "라이트 모드";
        UpdateIcons(this);
    }

    private void UpdateIcons(DependencyObject element)
    {
        if (element is Image { Tag: string icon } image)
        {
            bool accentBackground = icon == "push-accent";
            string variant = lightTheme != accentBackground ? "Light" : "Dark";
            string asset = accentBackground ? "push" : icon;
            image.Source = new BitmapImage(new Uri(
                $"pack://application:,,,/GITIX;component/Assets/Icons/{variant}/{asset}-20.png"));
        }
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            UpdateIcons(child);
    }

    private void Sidebar_Click(object sender, RoutedEventArgs e)
    {
        sidebarCollapsed = !sidebarCollapsed;
        ApplySidebar();
        SavePreferences();
    }

    private void ApplySidebar()
    {
        Sidebar.Width = sidebarCollapsed ? 36 : 248;
        SidebarBody.Visibility = SidebarBrand.Visibility = sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarGlyph.Tag = sidebarCollapsed ? "panel-expand" : "panel-collapse";
        string label = sidebarCollapsed ? "탐색 패널 펼치기" : "탐색 패널 접기";
        SidebarToggle.ToolTip = label;
        AutomationProperties.SetName(SidebarToggle, label);
        UpdateIcons(SidebarGlyph);
    }

    private void UpdateActionButtons()
    {
        if (DiscardButton is null || StashQuick is null || StashNew is null || StashApply is null ||
            Stashes is null || UndoCommitButton is null) return;
        bool ready = job is null && repo is not null;
        HistoryScope.IsEnabled = ready;
        WorkspaceRepos.IsEnabled = job is null;
        ForgetRepo.IsEnabled = ready;
        UndoCommitButton.IsEnabled = ready && status is { Initial: false, Branch: not "(detached)" };
        DiscardButton.IsEnabled = ready && Files.SelectedItem is ChangedFile { CanDiscard: true };
        StashQuick.IsEnabled = StashNew.IsEnabled = ready && status is { Initial: false } &&
            status.Files.Count > 0 && status.Files.All(file => !file.Conflicted);
        StashApply.IsEnabled = ready && Stashes.SelectedItem is StashEntry;
    }

    private void StashSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private async void StashSave_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || repo is null) return;
        var include = MessageBox.Show(this,
            "스테이징된 변경과 작업 폴더 변경을 임시 보관합니다. 아직 Git에 추가하지 않은 새 파일도 함께 보관할까요?\n\n예: 새 파일 포함   아니요: 추적 중인 파일만",
            "현재 변경 임시 보관", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (include is not (MessageBoxResult.Yes or MessageBoxResult.No)) return;
        string? description = AskText("임시 보관", "나중에 알아볼 수 있도록 이름을 입력하세요. 비워도 됩니다.");
        if (description is null) return;
        await RunJob("임시 보관", async ct =>
        {
            var fresh = await GetStatus(repo, ct);
            if (fresh.Initial) throw new InvalidOperationException("첫 커밋을 만든 후 임시 보관을 사용할 수 있습니다.");
            if (fresh.Files.Any(file => file.Conflicted)) throw new InvalidOperationException("충돌을 해결한 후 임시 보관하세요.");
            if (!fresh.Files.Any(file => !file.Submodule && (include == MessageBoxResult.Yes || !file.Untracked)))
                throw new InvalidOperationException("보관할 변경이 없습니다.");
            var args = new List<string> { "stash", "push" };
            if (include == MessageBoxResult.Yes) args.Add("--include-untracked");
            if (description.Length > 0) args.AddRange(["-m", description]);
            await Git(repo, ct, args.ToArray());
            Views.SelectedIndex = 5;
            await Refresh(ct);
        }, true);
    }

    private async void StashApply_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || Stashes.SelectedItem is not StashEntry entry) return;
        if (MessageBox.Show(this, $"{entry.Label}\n\n현재 브랜치에 보관한 변경을 다시 적용합니다. 보관 항목은 목록에 남습니다.",
            "임시 보관 다시 적용", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await RunJob("임시 보관 적용", async ct =>
        {
            var result = await git.Run(repo, ct, "stash", "apply", "--index", entry.Hash);
            await Refresh(ct);
            if (result.Code != 0)
                throw new InvalidOperationException("보관 항목을 적용하는 중 문제가 생겼습니다. 변경 사항 화면에서 적용된 파일과 충돌을 확인하세요.\n\n"
                    + GitClient.SafeError(result.Error));
            Views.SelectedIndex = 1;
        }, true);
    }

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || repo is null || Files.SelectedItem is not ChangedFile { CanDiscard: true } file) return;
        const string impact = "이 파일의 스테이징되지 않은 변경을 폐기하고 스테이징 영역의 내용으로 돌립니다. 이미 포함한 변경은 그대로 남습니다. 폐기한 수정은 Git으로 복구할 수 없습니다.";
        if (MessageBox.Show(this, $"{file.Path}\n\n{impact}", "선택 파일 변경 폐기",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        await RunJob("선택 파일 변경 폐기", async ct =>
        {
            var fresh = await GetStatus(repo, ct);
            if (!fresh.Files.Contains(file)) throw new InvalidOperationException("파일의 상태가 바뀌었습니다. 새로고침 후 다시 확인하세요.");
            await Git(repo, ct, "restore", "--worktree", "--", file.Path);
            await Refresh(ct);
        }, true);
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => job?.Cancel();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunJob("새로고침", Refresh, true);
    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (job is null && ChooseFolder() is { } folder) await RunJob("저장소 열기", ct => OpenRepo(folder, ct));
    }
    private async void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (RecentRepos.SelectedItem is string folder) await RunJob("저장소 열기", ct => OpenRepo(folder, ct));
    }
    private async void Init_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || ChooseFolder() is not { } folder) return;
        if (MessageBox.Show(this, $"이 폴더에 Git 저장소를 초기화할까요?\n{folder}", "저장소 초기화",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await RunJob("저장소 초기화", async ct =>
        {
            await Git(folder, ct, "init");
            await OpenRepo(folder, ct);
        });
    }
    private async void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || AskText("저장소 Clone", "원격 저장소 URL") is not { Length: > 0 } url ||
            ChooseFolder() is not { } folder) return;
        await RunJob("Clone", async ct =>
        {
            await Git(folder, ct, "clone", "--", url, ".");
            await OpenRepo(folder, ct);
        });
    }
    private async void File_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateActionButtons();
        if (DiffText is not null) await LoadDiff();
    }
    private async void Stage_Click(object sender, RoutedEventArgs e)
    {
        if (Files.SelectedItem is ChangedFile file) await ChangeFiles("스테이징", ["add", "--", .. file.Paths]);
    }
    private async void StageAll_Click(object sender, RoutedEventArgs e) => await ChangeFiles("모두 스테이징", ["add", "-A"]);
    private async void Unstage_Click(object sender, RoutedEventArgs e)
    {
        if (Files.SelectedItem is not ChangedFile { Staged: true } file) return;
        await ChangeFiles("스테이징 해제", status?.Initial == true
            ? ["rm", "--cached", "--", .. file.Paths] : ["restore", "--staged", "--", .. file.Paths]);
    }
    private Task ChangeFiles(string label, string[] args) => RunJob(label, async ct =>
    {
        await Git(repo, ct, args);
        await Refresh(ct);
    }, true);

    private async void Commit_Click(object sender, RoutedEventArgs e)
    {
        string message = CommitMessage.Text.Trim();
        await RunJob("커밋", async ct =>
        {
            var fresh = await GetStatus(repo!, ct);
            if (fresh.Files.Any(file => file.Conflicted)) throw new InvalidOperationException("충돌을 해결한 뒤 커밋하세요.");
            if (!fresh.Files.Any(file => file.Staged) || message.Length == 0)
                throw new InvalidOperationException("커밋할 변경을 스테이징하고 메시지를 입력하세요.");
            await Git(repo, ct, "commit", "-m", message);
            if (CommitMessage.Text.Trim() == message) CommitMessage.Clear();
            string hash = await Git(repo, ct, "rev-parse", "--short", "HEAD");
            Log("커밋 " + hash);
            await Refresh(ct);
        }, true);
    }
    private async void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (Branches.SelectedItem is string branch && ConfirmSwitch())
            await ChangeFiles("브랜치 전환", ["switch", "--", branch]);
    }
    private async void Branch_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || NewBranch.Text.Trim() is not { Length: > 0 } branch || !ConfirmSwitch()) return;
        await RunJob("브랜치 생성", async ct =>
        {
            await Git(repo, ct, "check-ref-format", "--branch", branch);
            await Git(repo, ct, "switch", "-c", branch);
            NewBranch.Clear();
            await Refresh(ct);
        }, true);
    }
    private bool ConfirmSwitch() => job is null && (status?.Files.Count is null or 0 ||
        MessageBox.Show(this, "커밋하지 않은 변경이 있습니다. 변경을 유지하면서 전환을 시도할까요?",
            "브랜치 전환", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK);

    private async void History_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        ShowHistoryDetailsPending = true;
        await LoadCommitDetails();
    }

    private void ClearCommitDetails()
    {
        CommitTitle.Text = "커밋 상세";
        CommitMeta.Text = "위 목록에서 커밋을 선택하세요.";
        CommitFileCount.Text = "변경 파일";
        CommitDiffTitle.Text = "선택 파일 비교";
        CommitFiles.ItemsSource = null;
        PresentDiff(CommitDiff, "파일을 선택하면 추가·삭제된 줄이 표시됩니다.");
    }

    private async Task LoadCommitDetails()
    {
        if (job is not null || updating || repo is not { } directory) return;
        ShowHistoryDetailsPending = false;
        historyPreview?.Cancel();
        ClearCommitDetails();
        if (History.SelectedItem is not HistoryRow { Commit: var entry }) return;
        CommitTitle.Text = entry.Subject.Length == 0 ? "(제목 없음)" : entry.Subject;
        string comparison = entry.Parents.Contains(' ') ? "첫 번째 부모와 비교" : entry.FirstParent is null ? "첫 커밋" : "이전 커밋과 비교";
        CommitMeta.Text = $"{entry.ShortHash}  ·  {entry.Author}  ·  {entry.Date}  ·  {comparison}";
        CommitFileCount.Text = "변경 파일을 불러오는 중…";
        await PreviewHistory(async token =>
        {
            var output = await Git(directory, token, entry.DiffArguments(stats: true));
            if (token.IsCancellationRequested) return;
            var files = CommitFile.Parse(output);
            int added = files.Sum(file => file.Added ?? 0), removed = files.Sum(file => file.Removed ?? 0);
            CommitFileCount.Text = $"변경 파일 {files.Length}개  ·  +{added}  −{removed}";
            updating = true;
            try
            {
                CommitFiles.ItemsSource = files;
                CommitFiles.SelectedIndex = files.Length > 0 ? 0 : -1;
            }
            finally { updating = false; }
            if (files.Length == 0) PresentDiff(CommitDiff, "이 커밋에는 파일 변경이 없습니다.");
            else await ShowCommitFile(directory, entry, files[0], token);
        });
    }

    private async void CommitFile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (updating || job is not null || repo is not { } directory ||
            History.SelectedItem is not HistoryRow { Commit: var entry } || CommitFiles.SelectedItem is not CommitFile file) return;
        await PreviewHistory(token => ShowCommitFile(directory, entry, file, token));
    }

    private async Task ShowCommitFile(string directory, HistoryEntry entry, CommitFile file, CancellationToken token)
    {
        CommitDiffTitle.Text = file.Tooltip;
        CommitDiffTitle.ToolTip = file.Tooltip;
        PresentDiff(CommitDiff, "변경 내용을 불러오는 중…");
        var diff = await Git(directory, token, entry.DiffArguments(stats: false, file.Paths));
        if (!token.IsCancellationRequested)
        {
            var lines = diff.ReplaceLineEndings("\n").Split('\n');
            int firstHunk = Array.FindIndex(lines, line => line.StartsWith("@@ ", StringComparison.Ordinal));
            string content = file.Added is null ? "바이너리 파일의 내용은 줄 단위로 비교할 수 없습니다." :
                firstHunk >= 0 ? string.Join('\n', lines.Skip(firstHunk)) :
                file.OldPath is not null ? "파일 이름 또는 위치만 바뀌었습니다." :
                "줄 단위 변경이 없습니다. 파일 상태나 속성만 바뀐 경우일 수 있습니다.";
            PresentDiff(CommitDiff, content);
        }
    }

    private async Task PreviewHistory(Func<CancellationToken, Task> load)
    {
        historyPreview?.Cancel();
        using var request = new CancellationTokenSource();
        historyPreview = request;
        try { await load(request.Token); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                if (CommitFiles.Items.Count == 0) CommitFileCount.Text = "변경 파일을 불러오지 못했습니다.";
                PresentDiff(CommitDiff, error.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(historyPreview, request)) historyPreview = null;
        }
    }

    private async void UndoCommit_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null || repo is not { } directory) return;
        bool cancelled = false;
        await RunJob("마지막 로컬 커밋 취소", async ct =>
        {
            var target = await git.InspectCommitUndo(directory, ct);
            string branch = target.Branch["refs/heads/".Length..];
            string message = $"브랜치: {branch}\n마지막 커밋: {target.Head[..7]}  {target.Summary}\n\n"
                + "커밋을 취소하고 파일 내용은 스테이징에 남깁니다.\n"
                + "공유한 적이 있는 커밋이라면 취소하지 마세요. 원격 포함 여부는 마지막 Fetch 기준입니다.";
            if (MessageBox.Show(this, message, "마지막 로컬 커밋 취소",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            {
                cancelled = true;
                return;
            }
            await git.UndoLastCommit(directory, target, ct);
            if (string.IsNullOrWhiteSpace(CommitMessage.Text)) CommitMessage.Text = target.Summary;
            await Refresh(ct);
            Views.SelectedIndex = 1;
        }, true);
        if (cancelled) StatusLine.Text = "커밋 취소를 하지 않았습니다.";
    }
    private async void Fetch_Click(object sender, RoutedEventArgs e) => await ChangeFiles("Fetch", ["fetch"]);
    private async void Pull_Click(object sender, RoutedEventArgs e) => await ChangeFiles("Pull (fast-forward)", ["pull", "--ff-only"]);
    private async void Push_Click(object sender, RoutedEventArgs e)
    {
        if (job is not null) return;
        if (repo is null) { StatusLine.Text = "먼저 저장소를 열어 주세요."; return; }
        await RunJob("Push", async ct =>
        {
            var fresh = await GetStatus(repo, ct);
            if (fresh.Initial || fresh.Branch is "" or "(detached)")
                throw new InvalidOperationException("커밋과 현재 브랜치가 있는 상태에서 Push하세요.");
            string remote = fresh.Upstream is null ? RemoteName.Text.Trim()
                : await Git(repo, ct, "config", "--get", $"branch.{fresh.Branch}.remote");
            string target = fresh.Upstream is null ? $"refs/heads/{fresh.Branch}"
                : await Git(repo, ct, "config", "--get", $"branch.{fresh.Branch}.merge");
            if (remote.Length == 0 || remote == "." || !target.StartsWith("refs/heads/", StringComparison.Ordinal))
                throw new InvalidOperationException("원격 이름과 추적 브랜치 설정을 확인하세요.");
            await Git(repo, ct, "remote", "get-url", "--", remote);
            if (MessageBox.Show(this, $"{fresh.Branch} → {remote}/{target[11..]}\n이 대상으로 Push할까요?", "Push 대상",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                throw new OperationCanceledException();
            string mapping = $"refs/heads/{fresh.Branch}:{target}";
            string[] arguments = fresh.Upstream is null
                ? ["push", "--set-upstream", "--", remote, mapping] : ["push", "--", remote, mapping];
            await Git(repo, ct, arguments);
            await Refresh(ct);
        }, true);
    }
    private async void SaveRemote_Click(object sender, RoutedEventArgs e)
    {
        string name = RemoteName.Text.Trim(), url = RemoteUrl.Text.Trim();
        await RunJob("원격 설정", async ct =>
        {
            if (name.Length == 0 || name.StartsWith('-') || url.Length == 0)
                throw new InvalidOperationException("원격 이름과 URL을 입력하세요.");
            var remotes = await Git(repo, ct, "remote");
            bool exists = remotes.Split('\n').Any(item => item.TrimEnd('\r') == name);
            await Git(repo, ct, "remote", exists ? "set-url" : "add", "--", name, url);
            await Refresh(ct);
        }, true);
    }
    private async void Author_Click(object sender, RoutedEventArgs e)
    {
        string name = AuthorName.Text.Trim(), email = AuthorEmail.Text.Trim();
        await RunJob("작성자 저장", async ct =>
        {
            if (name.Length == 0 || email.Length == 0) throw new InvalidOperationException("이름과 이메일을 입력하세요.");
            await Git(repo, ct, "config", "--local", "--", "user.name", name);
            await Git(repo, ct, "config", "--local", "--", "user.email", email);
            await Refresh(ct);
        }, true);
    }
    private async void GitPath_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Git 실행 파일|git.exe", CheckFileExists = true };
        if (job is not null || dialog.ShowDialog(this) != true) return;
        await RunJob("Git 환경 확인", async ct =>
        {
            string previous = git.Executable;
            git.Executable = dialog.FileName;
            try { await CheckGit(ct); }
            catch { git.Executable = previous; GitPath.Text = previous; throw; }
            SavePreferences();
        });
    }
    private void Bash_Click(object sender, RoutedEventArgs e)
    {
        if (repo is null || git.Executable.Length == 0) return;
        var folder = new FileInfo(git.Executable).Directory;
        while (folder is not null)
        {
            string executable = Path.Combine(folder.FullName, "git-bash.exe");
            if (File.Exists(executable)) { Launch(executable, "--cd=" + repo); return; }
            folder = folder.Parent;
        }
        StatusLine.Text = "선택한 Git 설치 위치에서 Git Bash를 찾지 못했습니다.";
    }
    private void Explorer_Click(object sender, RoutedEventArgs e) { if (repo is not null) Launch(repo); }
    private void Launch(string target, string? argument = null)
    {
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = repo! };
            if (argument is not null) info.ArgumentList.Add(argument);
            Process.Start(info);
        }
        catch (Exception error) { StatusLine.Text = error.Message; }
    }
}
