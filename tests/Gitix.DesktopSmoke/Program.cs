using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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
        foreach (string path in new[] { "Themes/Gitix.Dark.xaml", "Typography.xaml" })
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
        window.UpdateLayout();
        window.Close();
        app.Shutdown();
        Console.WriteLine("WPF workspace switching, isolated commit drafts and history details passed");
    }

    static string MakeRepo(string parent, string name)
    {
        string path = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        void Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            process.WaitForExit();
            if (process.ExitCode != 0) throw new Exception($"Fixture failed: git {args[0]}");
        }
        Git("init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(path, "test.txt"), name);
        Git("add", "test.txt");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-qm", name);
        return path;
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
