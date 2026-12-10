using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GitWorkbench;

static class Program
{
    [STAThread]
    static void Main()
    {
        var folder = Directory.CreateTempSubdirectory("gitix-desktop-").FullName;
        try
        {
            string first = MakeRepo(folder, "첫 저장소");
            string second = MakeRepo(folder, "다른 저장소");
            TestWorkspaces(folder, first, second);
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            Directory.Delete(folder, recursive: true);
        }
    }

    static void TestWorkspaces(string folder, string first, string second)
    {
        var app = new Application();
        const string prefix = "pack://application:,,,/GITIX;component/";
        foreach (string path in new[] { "Themes/Gitix.Dark.xaml", "Typography.xaml", "ScrollBars.xaml" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(prefix + path) });
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(MainWindow);
        var window = (MainWindow)type.GetConstructor(flags, null, [typeof(string), typeof(bool)], null)!
            .Invoke([Path.Combine(folder, "settings.json"), false]);
        window.Left = -16000;
        window.Top = -16000;
        window.ShowInTaskbar = false;
        window.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        T Control<T>(string name) where T : class => (T)window.FindName(name);
        Task Invoke(string method, params object[] args) => (Task)type.GetMethod(method, flags)!.Invoke(window, args)!;
        void Open(string path) => Wait(Invoke("OpenRepo", path, CancellationToken.None));
        Open(first);
        Control<TextBox>("CommitMessage").Text = "첫 저장소 초안";
        Control<TabControl>("Views").SelectedIndex = 1;
        Open(second);
        Require(Control<TextBox>("CommitMessage").Text.Length == 0, "Draft leaked to another repository");
        Control<TextBox>("CommitMessage").Text = "두 번째 초안";
        Open(first);
        Require(Control<TextBox>("CommitMessage").Text == "첫 저장소 초안" &&
            Control<TabControl>("Views").SelectedIndex == 1, "First workspace state not restored");
        Open(second);
        Require(Control<TextBox>("CommitMessage").Text == "두 번째 초안" &&
            Control<ComboBox>("WorkspaceRepos").Items.Count == 2 &&
            Control<TextBlock>("RepoPath").Text == second, "Workspace list and active target do not agree");
        Require(Control<ComboBox>("WorkspaceRepos").SelectionBoxItemTemplate != null &&
            Control<TextBlock>("RepoTitle").Text.Contains("다른 저장소") &&
            Control<TextBlock>("CommitStageCount").Text == "포함 파일 0개", "Repository identity and commit summary are visible");
        Control<TabControl>("Views").SelectedIndex = 2;
        Wait(Invoke("LoadCommitDetails"));
        Require(Control<ListBox>("History").Items.Count == 1 &&
            Control<TextBlock>("CommitFileCount").Text.Contains("1개"), "History details did not load");
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = Invoke("RunJob", "테스트 작업", (Func<CancellationToken, Task>)(_ => ready.Task), true);
        Require(!Control<ComboBox>("WorkspaceRepos").IsEnabled, "Workspace picker stays enabled during a Git operation");
        ready.SetResult();
        Wait(job);
        Require(Control<ComboBox>("WorkspaceRepos").IsEnabled && Control<TextBlock>("RepoPath").Text == second,
            "Active repository changed or picker stayed locked after Git operation");
        Control<TabControl>("Views").SelectedIndex = 6;
        Require(Control<ListBox>("IntegrationConflicts").Items.Count == 0, "Unexpected conflicts on a clean workspace");
        TestImagePreview(window, second, Invoke);
        TestHtmlPreview(window, second, Invoke);
        TestScrollBars(window);
        window.Height = window.MinHeight;
        window.UpdateLayout();
        var sidebar = Control<ScrollViewer>("SidebarScroll");
        sidebar.ScrollToEnd();
        window.UpdateLayout();
        Require(sidebar.ScrollableHeight > 0 && sidebar.VerticalOffset > 0,
            "Sidebar actions remain reachable at minimum window height");
        window.UpdateLayout();
        window.Close();
        app.Shutdown();
        Console.WriteLine("WPF workspace switching, history, image and HTML versions, commit layout and scrollbars passed");
    }

    static void TestHtmlPreview(MainWindow window, string directory, Func<string, object[], Task> invoke)
    {
        const string name = "미리 보기 [HTML].html";
        string path = Path.Combine(directory, name);
        void WriteHtml(string color) => File.WriteAllText(path,
            $"<!doctype html><html style=\"background:{color}\"><title>예시</title><body>" +
            "<script>document.documentElement.style.background='black';</script></body></html>");
        WriteHtml("#ff0000");
        Git(directory, "add", "--", name);
        Git(directory, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-qm", "Add HTML fixture");
        WriteHtml("#00ff00");
        Git(directory, "add", "--", name);
        WriteHtml("#0000ff");
        Wait(invoke("Refresh", [CancellationToken.None]));

        T Find<T>(string id) where T : class => (T)window.FindName(id);
        Find<TabControl>("Views").SelectedIndex = 1;
        Find<ComboBox>("DiffMode").SelectedIndex = 0;
        var files = Find<ListBox>("Files");
        files.SelectedItem = files.Items.Cast<object>()
            .Single(item => Equals(item.GetType().GetProperty("Path")!.GetValue(item), name));
        Wait(invoke("LoadDiff", []));
        var viewToggle = Find<Button>("HtmlPreviewButton");
        var panel = Find<Grid>("ImagePreviewPanel");
        Require(viewToggle.IsVisible && panel.Visibility == Visibility.Collapsed, "HTML opens in code diff");

        viewToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => panel.Visibility == Visibility.Visible);
        Require(Pixel("PreviewLeft") == Colors.Lime && Pixel("PreviewRight") == Colors.Blue,
            "Static screenshot shows index and worktree styles with scripts disabled");

        Find<ComboBox>("DiffMode").SelectedIndex = 1;
        Wait(invoke("LoadDiff", []));
        Require(Pixel("PreviewLeft") == Colors.Red && Pixel("PreviewRight") == Colors.Lime,
            "Static screenshot shows HEAD and index");
        viewToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => panel.Visibility == Visibility.Collapsed);
        Require(Find<RichTextBox>("DiffText").IsVisible, "HTML returns to code diff");

        Color Pixel(string id)
        {
            object value = Find<ContentControl>(id).Content;
            var bitmap = (BitmapSource?)value.GetType().GetProperty("Image")!.GetValue(value);
            if (bitmap is null) throw new InvalidOperationException(value.ToString());
            var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            byte[] bgra = new byte[4];
            converted.CopyPixels(new Int32Rect(converted.PixelWidth / 2, converted.PixelHeight / 2, 1, 1), bgra, 4, 0);
            return Color.FromRgb(bgra[2], bgra[1], bgra[0]);
        }
    }

    static void WaitUntil(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(30)) Wait(Task.Delay(50));
        Require(condition(), "Timed out waiting for the preview");
    }

    static void TestScrollBars(Window owner)
    {
        var viewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Width = 1200, Height = 1200 }
        };
        var window = new Window
        {
            Owner = owner, Content = viewer, Width = 350, Height = 260,
            Left = -16000, Top = -16000, ShowInTaskbar = false
        };
        window.Show();
        window.UpdateLayout();
        var vertical = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
        var horizontal = (ScrollBar)viewer.Template.FindName("PART_HorizontalScrollBar", viewer);
        Require(vertical.ActualWidth == 16 && horizontal.ActualHeight == 16, "Themed scrollbar targets");

        foreach (var bar in new[] { vertical, horizontal })
        {
            var track = (Track)bar.Template.FindName("PART_Track", bar);
            var grip = (Border)track.Thumb.Template.FindName("Grip", track.Thumb);
            bool isVertical = bar.Orientation == Orientation.Vertical;
            Require((isVertical ? grip.ActualWidth : grip.ActualHeight) == 8, "Themed scrollbar grip thickness");
            var page = track.IncreaseRepeatButton;
            var command = (System.Windows.Input.RoutedCommand)page.Command;
            Require(command.CanExecute(null, page), "Scrollbar page command is available");
            command.Execute(null, page);
            window.UpdateLayout();
            Require((isVertical ? viewer.VerticalOffset : viewer.HorizontalOffset) > 0, "Scrollbar page command scrolls content");
        }
        window.Close();
    }

    static void TestImagePreview(MainWindow window, string directory, Func<string, object[], Task> invoke)
    {
        const string image = "한글 [그림].png";
        const string fresh = "새 그림.png";
        const string invalid = "손상.png";
        WritePng(Path.Combine(directory, image), 2);
        Git(directory, "add", "--", image);
        Git(directory, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-qm", "Initial image");
        WritePng(Path.Combine(directory, image), 3);
        Git(directory, "add", "--", image);
        WritePng(Path.Combine(directory, image), 4);
        WritePng(Path.Combine(directory, fresh), 5);
        File.WriteAllText(Path.Combine(directory, invalid), "invalid PNG payload");
        File.AppendAllText(Path.Combine(directory, "test.txt"), "\ntext diff retained\n");
        Wait(invoke("Refresh", [CancellationToken.None]));
        T Find<T>(string name) where T : class => (T)window.FindName(name);
        var files = Find<ListBox>("Files");
        var mode = Find<ComboBox>("DiffMode");
        Find<TabControl>("Views").SelectedIndex = 1;
        void Select(string file, int modeIndex)
        {
            files.SelectedItem = files.Items.Cast<object>().Single(item => Equals(item.GetType().GetProperty("Path")!.GetValue(item), file));
            mode.SelectedIndex = modeIndex;
            Wait(invoke("LoadDiff", []));
        }
        BitmapSource? Side(string name)
        {
            object content = Find<ContentControl>(name).Content;
            return (BitmapSource?)content.GetType().GetProperty("Image")!.GetValue(content);
        }
        Select(image, 0);
        Require(Side("PreviewLeft")?.PixelWidth == 3 && Side("PreviewRight")?.PixelWidth == 4, "Index to working image comparison");
        Select(image, 1);
        Require(Side("PreviewLeft")?.PixelWidth == 2 && Side("PreviewRight")?.PixelWidth == 3, "HEAD to index image comparison");
        Select(fresh, 0);
        Require(Side("PreviewLeft") is null && Side("PreviewRight")?.PixelWidth == 5, "Untracked image preview");
        Select(invalid, 0);
        Require(Side("PreviewRight") is null && Find<Grid>("ImagePreviewPanel").Visibility == Visibility.Visible, "Invalid image fallback");
        Select("test.txt", 0);
        var diff = Find<RichTextBox>("DiffText");
        Require(diff.Visibility == Visibility.Visible &&
            new System.Windows.Documents.TextRange(diff.Document.ContentStart, diff.Document.ContentEnd).Text.Contains("text diff retained"),
            "Text diff after selecting an image");
        window.UpdateLayout();
        var button = Find<Button>("LocalCommitButton");
        var message = Find<TextBox>("CommitMessage");
        Require(button.ActualHeight < message.ActualHeight &&
            Math.Abs(button.TranslatePoint(new Point(0, button.ActualHeight), window).Y -
                     message.TranslatePoint(new Point(0, message.ActualHeight), window).Y) <= 1,
            "Commit button aligns with the bottom of the message box");
    }

    static void WritePng(string path, int width)
    {
        var pixels = Enumerable.Repeat((byte)(width * 35), width * 4).ToArray();
        var image = BitmapSource.Create(width, 1, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(path);
        png.Save(output);
    }

    static string MakeRepo(string parent, string name)
    {
        string path = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        Git(path, "init", "-q", "-b", "main");
        Git(path, "config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(path, "test.txt"), name);
        Git(path, "add", "test.txt");
        Git(path, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-qm", name);
        return path;
    }

    static void Git(string path, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        if (process.ExitCode != 0) throw new Exception($"Fixture failed: git {args[0]}");
    }

    static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;
        task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
