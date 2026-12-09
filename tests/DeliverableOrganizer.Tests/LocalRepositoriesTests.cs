using System.Diagnostics;
using System.Text;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Tests;

/// <summary>ローカルリポジトリの複数指定。一時フォルダに本物の git リポジトリを作って試す（git が必要）。</summary>
public sealed class LocalRepositoriesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DeliverableOrganizerTests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _logs = [];

    public LocalRepositoriesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private static PrRef Pr(string repository) =>
        PrUrlParser.TryParse($"https://dev.azure.com/Org/Proj/_git/{repository}/pullrequest/42")!;

    private sealed class FakeApi : IContentSource
    {
        public List<string> Calls { get; } = [];

        public Task<byte[]> GetAsync(PrRef pr, string commitSha, string path, CancellationToken ct)
        {
            lock (Calls)
            {
                Calls.Add($"{pr.Repository}:{path}");
            }

            return Task.FromResult(Encoding.UTF8.GetBytes("api"));
        }
    }

    private static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(dir);
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {error}");
        return output.Trim();
    }

    /// <summary>a.cs に content を入れてコミットしたリポジトリを作り、origin を remoteUrl にする。コミットの SHA を返す。</summary>
    private string CreateRepo(string name, string content, string? remoteUrl)
    {
        string dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        Git(dir, "init", "--quiet");
        File.WriteAllText(Path.Combine(dir, "a.cs"), content);
        Git(dir, "add", "--all");
        Git(dir, "-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "--quiet", "-m", "init");
        if (remoteUrl is not null)
        {
            Git(dir, "remote", "add", "origin", remoteUrl);
        }

        return Git(dir, "rev-parse", "HEAD");
    }

    private LocalRepositoriesContentSource Create(FakeApi api, params string[] names) =>
        new(names.Select(n => new GitContentSource(Path.Combine(_root, n), api, Log)).ToList(), api, Log);

    private void Log(LogLevel level, string message)
    {
        lock (_logs)
        {
            _logs.Add(message);
        }
    }

    [Fact]
    public async Task PRのリポジトリを指すリモートがあるフォルダから取得する()
    {
        string shaA = CreateRepo("cloneA", "from A", "https://dev.azure.com/Org/Proj/_git/RepoA");
        string shaB = CreateRepo("cloneB", "from B", "https://Org@dev.azure.com/Org/Proj/_git/RepoB");
        var api = new FakeApi();
        var source = Create(api, "cloneA", "cloneB");

        byte[] a = await source.GetAsync(Pr("RepoA"), shaA, "/a.cs", CancellationToken.None);
        byte[] b = await source.GetAsync(Pr("RepoB"), shaB, "/a.cs", CancellationToken.None);

        Assert.Equal("from A", Encoding.UTF8.GetString(a));
        Assert.Equal("from B", Encoding.UTF8.GetString(b));
        Assert.Empty(api.Calls);
        Assert.Equal(2, source.FromGit);
        Assert.Contains(_logs, l => l.Contains("RepoB") && l.Contains("cloneB"));
    }

    [Fact]
    public async Task 対応するリモートがなくてもコミットを持つフォルダがあればそこから取得する()
    {
        string sha = CreateRepo("mirror", "mirror content", "https://example.com/mirrors/SomethingElse.git");
        var api = new FakeApi();
        var source = Create(api, "mirror");

        byte[] content = await source.GetAsync(Pr("RepoA"), sha, "/a.cs", CancellationToken.None);

        Assert.Equal("mirror content", Encoding.UTF8.GetString(content));
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task 対応するフォルダがなければAPIで取得する()
    {
        CreateRepo("cloneA", "from A", "https://dev.azure.com/Org/Proj/_git/RepoA");
        var api = new FakeApi();
        var source = Create(api, "cloneA");

        await source.GetAsync(Pr("Unknown"), "0123456789abcdef0123456789abcdef01234567", "/a.cs", CancellationToken.None);
        await source.GetAsync(Pr("Unknown"), "0123456789abcdef0123456789abcdef01234567", "/b.cs", CancellationToken.None);

        Assert.Equal(["Unknown:/a.cs", "Unknown:/b.cs"], api.Calls);
        Assert.Equal(2, source.FromApi);
        Assert.Single(_logs, l => l.Contains("対応するローカルリポジトリがない")); // リポジトリごとに 1 回だけ選ぶ
    }

    // ---- 画面（MainViewModel） ----

    private sealed class PickDialogs(string? picked) : IDialogService
    {
        public string? LastInitialFolder { get; private set; }

        public string? PickFolder(string title, string? initialFolder)
        {
            LastInitialFolder = initialFolder;
            return picked;
        }

        public string? PickFile(string title, string filter) => null;

        public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder) => null;

        public bool ShowPreview(PreviewViewModel viewModel) => false;

        public void ShowError(string message) { }

        public void OpenInExplorer(string folder) { }
    }

    private sealed class NoPat : IPatStore
    {
        public string? Load() => null;

        public void Save(string pat) { }

        public void Delete() { }
    }

    private sealed class MemorySettings(AppSettings? initial = null) : ISettingsStore
    {
        public AppSettings? Saved { get; private set; } = initial;

        public AppSettings Load() => Saved ?? new AppSettings();

        public void Save(AppSettings settings) => Saved = settings;
    }

    [Fact]
    public void 一行に一フォルダで読み取り空行と重複は無視する()
    {
        var vm = new MainViewModel(new PickDialogs(null), new NoPat())
        {
            LocalRepository = "C:\\a\r\n\r\n  \"C:\\b\"  \r\nc:\\A\r\n",
        };

        Assert.Equal([@"C:\a", @"C:\b"], vm.GetLocalRepositories());
    }

    [Fact]
    public void 追加ボタンで選んだフォルダを行として追加する()
    {
        var dialogs = new PickDialogs(@"C:\new");
        var vm = new MainViewModel(dialogs, new NoPat()) { LocalRepository = @"C:\a" };

        vm.BrowseLocalRepositoryCommand.Execute(null);
        Assert.Equal(@"C:\a", dialogs.LastInitialFolder); // 最後の行のフォルダから選び始める

        vm.BrowseLocalRepositoryCommand.Execute(null); // 同じフォルダは 2 回入れない

        Assert.Equal([@"C:\a", @"C:\new"], vm.GetLocalRepositories());
    }

    [Fact]
    public void 前回のローカルリポジトリを復元し保存する()
    {
        var settings = new MemorySettings(new AppSettings { OutputFolder = @"C:\out", LocalRepositories = [@"C:\a", @"C:\b"] });
        var vm = new MainViewModel(new PickDialogs(null), new NoPat(), settings);

        Assert.Equal([@"C:\a", @"C:\b"], vm.GetLocalRepositories());

        vm.LocalRepository = @"C:\c";
        vm.OutputFolder = "";
        vm.PersistSettings();

        Assert.Equal([@"C:\c"], settings.Saved!.LocalRepositories);
        Assert.Equal(@"C:\out", settings.Saved.OutputFolder); // 出力先が空欄なら前回の値を残す
    }

    [Fact]
    public void ローカルリポジトリを空にしたら空で保存する()
    {
        var settings = new MemorySettings(new AppSettings { LocalRepositories = [@"C:\a"] });
        var vm = new MainViewModel(new PickDialogs(null), new NoPat(), settings) { LocalRepository = "" };

        vm.PersistSettings();

        Assert.Empty(settings.Saved!.LocalRepositories);
    }

    [Fact]
    public void 設定ファイルに複数のローカルリポジトリを保存できる()
    {
        string path = Path.Combine(_root, "settings.json");
        new JsonSettingsStore(path).Save(new AppSettings { LocalRepositories = [@"C:\SDD\SDD_Projects\CommonFramework", @"D:\リポジトリ\B"] });

        Assert.Equal([@"C:\SDD\SDD_Projects\CommonFramework", @"D:\リポジトリ\B"], new JsonSettingsStore(path).Load().LocalRepositories);
    }
}
