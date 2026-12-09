using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DeliverableOrganizerTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_root, "納品物整理ツール", "settings.json");

    private sealed class MemorySettings(AppSettings? initial = null) : ISettingsStore
    {
        public AppSettings? Saved { get; private set; } = initial;

        public AppSettings Load() => Saved ?? new AppSettings();

        public void Save(AppSettings settings) => Saved = settings;
    }

    private sealed class NoPat : IPatStore
    {
        public string? Load() => null;

        public void Save(string pat) { }

        public void Delete() { }
    }

    private sealed class NullDialogs : IDialogService
    {
        public string? PickFolder(string title, string? initialFolder) => null;

        public string? PickFile(string title, string filter) => null;

        public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder) => null;

        public bool ShowPreview(PreviewViewModel viewModel) => false;

        public void ShowError(string message) { }

        public void OpenInExplorer(string folder) { }
    }

    [Fact]
    public void ファイルがなければ既定値()
    {
        Assert.Equal("", new JsonSettingsStore(SettingsPath).Load().OutputFolder);
    }

    [Fact]
    public void 保存した出力先を読み込める()
    {
        var store = new JsonSettingsStore(SettingsPath);

        store.Save(new AppSettings { OutputFolder = @"C:\YZY_WORK\07_成果物\202611\test" });
        store.Save(new AppSettings { OutputFolder = @"D:\納品\2026" });

        Assert.Equal(@"D:\納品\2026", new JsonSettingsStore(SettingsPath).Load().OutputFolder);
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public void 前回使った検索の値を保存して読み込める()
    {
        var store = new JsonSettingsStore(SettingsPath);
        store.Save(new AppSettings
        {
            RecentProjects = ["SDD_Projects"],
            RecentAuthors = ["山田 太郎", "Yamada, Jiro"],
            RecentRepositories = new Dictionary<string, IReadOnlyList<string>>
            {
                ["https://dev.azure.com/sysmac/sdd_projects"] = ["NEX", "_Doc"],
            },
        });

        var loaded = new JsonSettingsStore(SettingsPath).Load();

        Assert.Equal(["SDD_Projects"], loaded.RecentProjects);
        Assert.Equal(["山田 太郎", "Yamada, Jiro"], loaded.RecentAuthors);
        Assert.Equal(["NEX", "_Doc"], loaded.RecentRepositories["https://dev.azure.com/sysmac/sdd_projects"]);
    }

    [Fact]
    public void 前回使った値は起動時に検索欄へ渡す()
    {
        var settings = new MemorySettings(new AppSettings
        {
            SearchOrganization = "https://dev.azure.com/Sysmac",
            SearchProject = "SDD_Projects",
            RecentProjects = ["SDD_Projects", "Other"],
            RecentAuthors = ["山田 太郎"],
            RecentRepositories = new Dictionary<string, IReadOnlyList<string>>
            {
                ["https://dev.azure.com/sysmac/sdd_projects"] = ["NEX", "_Doc"],
            },
        });

        var vm = new MainViewModel(new NullDialogs(), new NoPat(), settings);
        var search = vm.Tabs[0].Search;

        Assert.Equal(["SDD_Projects", "Other"], search.Projects);
        Assert.Equal(["山田 太郎"], search.RecentAuthors);
        Assert.Equal(["NEX", "_Doc"], search.RecentRepositories);

        // 別のプロジェクトにすると、そのプロジェクトの履歴（なし）になる
        search.Project = "Other";
        Assert.Empty(search.RecentRepositories);

        // 終了時の保存で履歴は消えない
        vm.PersistSettings();
        Assert.Equal(["SDD_Projects", "Other"], settings.Saved!.RecentProjects);
        Assert.Equal(["NEX", "_Doc"], settings.Saved.RecentRepositories["https://dev.azure.com/sysmac/sdd_projects"]);
    }

    [Fact]
    public void 壊れたファイルはIOExceptionにする()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ not json");

        Assert.Throws<IOException>(() => new JsonSettingsStore(SettingsPath).Load());
    }

    [Fact]
    public void 起動時に前回の出力先を入れる()
    {
        var vm = new MainViewModel(new NullDialogs(), new NoPat(), new MemorySettings(new AppSettings { OutputFolder = @"C:\out" }));

        Assert.Equal(@"C:\out", vm.OutputFolder);
    }

    [Fact]
    public void 設定が壊れていても起動して警告を出す()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ not json");

        var vm = new MainViewModel(new NullDialogs(), new NoPat(), new JsonSettingsStore(SettingsPath));

        Assert.Equal("", vm.OutputFolder);
        Assert.Contains(vm.Logs, l => l.Message.Contains("前回の設定を読み込めませんでした"));
    }

    [Fact]
    public void 出力先を保存する_空欄なら前回の値を残す()
    {
        var settings = new MemorySettings(new AppSettings { OutputFolder = @"C:\old" });
        var vm = new MainViewModel(new NullDialogs(), new NoPat(), settings) { OutputFolder = @"  C:\new  " };

        vm.PersistSettings();
        Assert.Equal(@"C:\new", settings.Saved!.OutputFolder);

        vm.OutputFolder = " ";
        vm.PersistSettings();
        Assert.Equal(@"C:\new", settings.Saved!.OutputFolder);
    }
}
