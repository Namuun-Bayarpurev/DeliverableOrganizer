using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.ViewModels;

/// <summary>既存フォルダ（⑪）のプルダウン項目。</summary>
public sealed record ExistingFolderOption(ExistingFolderMode Mode, string Label);

/// <summary>メイン画面。共通設定、実行／中止、進捗、ログを持つ。</summary>
public partial class MainViewModel : ObservableObject
{
    // HttpClient はアプリ全体で 1 つを使い回す（作り直すとソケットが枯渇する）
    private static readonly HttpClient Http = new();

    private readonly IDialogService _dialogs;
    private readonly IPatStore _patStore;
    private readonly ISettingsStore? _settings;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private CancellationTokenSource? _cts;

    /// <summary>前回起動時までに検索した組織（組織の候補に出す）。</summary>
    private string _savedOrganization = "";

    /// <summary>最後に検索した条件（設定に保存する）。</summary>
    private PrSearchCriteria? _lastSearch;

    // 検索に使った値の履歴（新しい順）。候補の一番上に出し、設定に保存する
    private IReadOnlyList<string> _recentProjects = [];
    private IReadOnlyList<string> _recentAuthors = [];
    private readonly Dictionary<string, IReadOnlyList<string>> _recentRepositories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>検索に使ったプロジェクト・作成者・リポジトリを履歴の先頭に足し、検索欄に反映する。</summary>
    private void RememberUsed(PrSearchCriteria criteria)
    {
        _recentProjects = PrSearch.AddToHistory(_recentProjects, [criteria.Project]);
        _recentAuthors = PrSearch.AddToHistory(_recentAuthors, PrSearch.SplitAuthors(criteria.Author));
        if (criteria.Repositories is { Count: > 0 } repositories)
        {
            string key = PrSearch.RepositoryHistoryKey(criteria.Organization, criteria.Project);
            _recentRepositories[key] = PrSearch.AddToHistory(_recentRepositories.GetValueOrDefault(key), repositories);
        }

        ApplyHistory();
    }

    /// <summary>履歴を検索欄に渡す。プロジェクトは一覧を取得する前から選べるよう候補にも入れる。</summary>
    private void ApplyHistory()
    {
        var search = Input.Search;
        search.RecentProjects = _recentProjects;
        search.RecentAuthors = _recentAuthors;
        search.RepositoryHistory = new Dictionary<string, IReadOnlyList<string>>(_recentRepositories, StringComparer.OrdinalIgnoreCase);
        search.SetProjects(PrSearch.RecentFirst(search.Projects, _recentProjects));
    }

    // 組織ごとのプロジェクト一覧、組織＋プロジェクトごとの作成者候補。取得中のものも共有し、失敗したら消して次に再取得する
    private readonly Dictionary<string, Task<IReadOnlyList<string>>> _projectCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<IReadOnlyList<string>>> _authorCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<IReadOnlyList<string>>> _repositoryCache = new(StringComparer.OrdinalIgnoreCase);

    // 候補の取得失敗は、同じものについて何度もログに出さない
    private readonly HashSet<string> _reportedCandidateFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="settings">画面の設定の保存先。<see langword="null"/> なら復元・保存しない。</param>
    public MainViewModel(IDialogService dialogs, IPatStore patStore, ISettingsStore? settings = null)
    {
        _dialogs = dialogs;
        _patStore = patStore;
        _settings = settings;

        Input.PropertyChanged += OnInputPropertyChanged;

        // 保存済みの PAT があれば復元し、「保存する」をオンにしておく（変更通知で消し直さないようフィールドに直接入れる）
        try
        {
            if (_patStore.Load() is { Length: > 0 } saved)
            {
                Pat = saved;
                _savePat = true;
            }
        }
        catch (Exception ex)
        {
            Log(LogLevel.Warning, $"保存済みの PAT を読み込めませんでした: {ex.Message}");
        }

        // 前回の出力先フォルダとローカルリポジトリを入れておく
        try
        {
            if (_settings?.Load() is { } restored)
            {
                if (restored.OutputFolder.Length > 0)
                {
                    OutputFolder = restored.OutputFolder;
                }

                LocalRepository = string.Join(Environment.NewLine, restored.LocalRepositories ?? []);

                // 前回の検索条件（組織・プロジェクト・作成者・リポジトリ）を入れておく
                _savedOrganization = restored.SearchOrganization ?? "";
                Input.Search.Organization = _savedOrganization;
                Input.Search.Project = restored.SearchProject ?? "";
                Input.Search.Author = restored.SearchAuthor ?? "";
                Input.Search.Repository = restored.SearchRepository ?? "";

                // 前回使った値（候補の一番上に出す）
                _recentProjects = restored.RecentProjects ?? [];
                _recentAuthors = restored.RecentAuthors ?? [];
                foreach (var (key, list) in restored.RecentRepositories ?? new Dictionary<string, IReadOnlyList<string>>())
                {
                    _recentRepositories[key] = list ?? [];
                }

                ApplyHistory();
            }
        }
        catch (Exception ex)
        {
            Log(LogLevel.Warning, $"前回の設定を読み込めませんでした: {ex.Message}");
        }
    }

    /// <summary>
    /// 出力先フォルダとローカルリポジトリを次回起動時のために保存する（［実行］時・終了時）。
    /// 出力先フォルダが空欄のときは前回の値を残す。ローカルリポジトリは空欄ならそのまま空で保存する。
    /// </summary>
    public void PersistSettings()
    {
        if (_settings is null)
        {
            return;
        }

        try
        {
            AppSettings previous;
            try
            {
                previous = _settings.Load();
            }
            catch (IOException)
            {
                // 壊れた設定ファイルは今の値で書き直す
                previous = new AppSettings();
            }

            // 検索条件は最後に検索したときのものを残す（検索していなければ前回の値のまま）
            var search = _lastSearch;
            _settings.Save(previous with
            {
                OutputFolder = string.IsNullOrWhiteSpace(OutputFolder) ? previous.OutputFolder : OutputFolder.Trim(),
                LocalRepositories = GetLocalRepositories(),
                SearchOrganization = search?.Organization ?? previous.SearchOrganization,
                SearchProject = search?.Project ?? previous.SearchProject,
                SearchAuthor = search?.Author ?? previous.SearchAuthor,
                SearchRepository = search is null ? previous.SearchRepository : string.Join(", ", search.Repositories ?? []),
                RecentProjects = _recentProjects,
                RecentAuthors = _recentAuthors,
                RecentRepositories = new Dictionary<string, IReadOnlyList<string>>(_recentRepositories),
            });
        }
        catch (Exception ex)
        {
            Log(LogLevel.Warning, $"設定を保存できませんでした: {ex.Message}");
        }
    }

    // ---- 共通設定（①〜③） ----

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunOrCancelCommand), nameof(PreviewCommand))]
    private string _outputFolder = "";

    /// <summary>② PAT。PasswordBox とはコードビハインド経由でやり取りする。ログには出さない。</summary>
    public string Pat { get; set; } = "";

    /// <summary>「保存する」。オンにした時点と ［確認］［実行］・終了時に資格情報マネージャーへ保存し、オフにした時点で消す。</summary>
    [ObservableProperty]
    private bool _savePat;

    partial void OnSavePatChanged(bool value) => PersistPat();

    /// <summary>「保存する」の状態に合わせて PAT を保存または削除する。PAT が空なら保存済みのものも消す。</summary>
    public void PersistPat()
    {
        try
        {
            if (SavePat && !string.IsNullOrWhiteSpace(Pat))
            {
                _patStore.Save(Pat.Trim());
            }
            else
            {
                _patStore.Delete();
            }
        }
        catch (Exception ex)
        {
            Log(LogLevel.Warning, $"PAT を資格情報マネージャーに{(SavePat ? "保存" : "削除")}できませんでした: {ex.Message}");
        }
    }

    /// <summary>③ ローカルリポジトリ（1 行に 1 フォルダ）。</summary>
    [ObservableProperty]
    private string _localRepository = "";

    /// <summary>入力されたローカルリポジトリを 1 行 1 件で返す。空行・重複は無視。</summary>
    public IReadOnlyList<string> GetLocalRepositories() =>
        LocalRepository.Split('\n')
            .Select(l => l.Trim().Trim('"'))
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // ---- 出力する PR（④〜⑨） ----

    /// <summary>改善⑦ ソース・仕様書・テストのタブは無くし、1 つの PR 一覧にした。分類は PR のリポジトリ名で決める。</summary>
    public PrInputViewModel Input { get; } = new();

    // ---- オプション（⑩⑪） ----

    [ObservableProperty]
    private bool _writePrInfo = true;

    /// <summary>コードを PR ごとに zip にする（まとめて出力するときは使わない）。</summary>
    [ObservableProperty]
    private bool _zipCode = true;

    public IReadOnlyList<ExistingFolderOption> ExistingFolderOptions { get; } =
    [
        new(ExistingFolderMode.Overwrite, "上書き"),
        new(ExistingFolderMode.Recreate, "削除して再作成"),
        new(ExistingFolderMode.Skip, "スキップ"),
    ];

    [ObservableProperty]
    private ExistingFolderMode _existingFolder = ExistingFolderMode.Recreate;

    // まとめて出力（PR フォルダに分けず、分類ごとに 1 つにまとめる）

    [ObservableProperty]
    private bool _combineSource;

    [ObservableProperty]
    private bool _combineSpec;

    [ObservableProperty]
    private bool _combineTest;

    private HashSet<Category> GetCombinedCategories()
    {
        var categories = new HashSet<Category>();
        if (CombineSource)
        {
            categories.Add(Category.Source);
        }

        if (CombineSpec)
        {
            categories.Add(Category.Spec);
        }

        if (CombineTest)
        {
            categories.Add(Category.Test);
        }

        return categories;
    }

    // ---- 実行・進捗・ログ（⑫〜⑯） ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunButtonText))]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand), nameof(ConfirmCommand), nameof(OpenOutputCommand), nameof(LoadUrlsFromFileCommand), nameof(SearchCommand), nameof(ExportReviewLinksCommand))]
    private bool _isRunning;

    public string RunButtonText => IsRunning ? "中止" : "実行";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOutputCommand))]
    private bool _hasCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _progressValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _progressMax = 1;

    /// <summary>例: 1 / 2（50%）。実行前は空。</summary>
    public string ProgressText => IsRunning || HasCompleted
        ? $"{ProgressValue} / {ProgressMax}（{(ProgressMax == 0 ? 0 : ProgressValue * 100 / ProgressMax)}%）"
        : "";

    public ObservableCollection<LogEntry> Logs { get; } = [];

    public void Log(LogLevel level, string message) => Logs.Add(new LogEntry(DateTime.Now, level, message));

    /// <summary>並列で取得している途中（別スレッド）から呼べるログ。画面のスレッドに戻して追加する。</summary>
    private void LogFromAnyThread(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            lock (Logs)
            {
                Logs.Add(entry);
            }
        }
        else
        {
            _ui.Post(_ => Logs.Add(entry), null);
        }
    }

    // ---- コマンド ----

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        if (_dialogs.PickFolder("出力先フォルダを選択", OutputFolder) is { } folder)
        {
            OutputFolder = folder;
        }
    }

    [RelayCommand]
    private void BrowseLocalRepository()
    {
        // 選んだフォルダは行として追加する（既にあれば何もしない）。最後の行のフォルダから選び始める
        var current = GetLocalRepositories();
        if (_dialogs.PickFolder("ローカルリポジトリを選択（追加）", current.LastOrDefault()) is not { } folder
            || current.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        LocalRepository = string.Join(Environment.NewLine, current.Append(folder));
    }

    /// <summary>⑤ URL をテキストファイルから読み込み、入力欄に追記する。</summary>
    [RelayCommand(CanExecute = nameof(CanLoadUrlsFromFile))]
    private void LoadUrlsFromFile()
    {
        if (_dialogs.PickFile("PR の URL を記載したファイルを選択",
                "テキスト / CSV (*.txt;*.csv;*.tsv)|*.txt;*.csv;*.tsv|すべてのファイル (*.*)|*.*") is not { } path)
        {
            return;
        }

        LoadUrlsFromFile(path);
    }

    /// <summary>指定ファイルから URL を読み込み、入力欄に追記する（ドラッグ＆ドロップ・テスト用）。</summary>
    public void LoadUrlsFromFile(string path)
    {
        IReadOnlyList<string> urls;
        try
        {
            urls = PrUrlFileReader.ReadUrls(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(LogLevel.Error, $"ファイルを読み込めませんでした: {ex.Message}");
            _dialogs.ShowError($"ファイルを読み込めませんでした。\n{ex.Message}");
            return;
        }

        var fileName = Path.GetFileName(path);
        if (urls.Count == 0)
        {
            Log(LogLevel.Warning, $"{fileName} に URL が見つかりませんでした");
            return;
        }

        // 既存の入力は残して末尾に追記する（重複は GetUrls で除かれる）
        int before = Input.InputUrlCount;
        var existing = Input.UrlText.TrimEnd('\r', '\n', ' ', '\t');
        Input.UrlText = (existing.Length > 0 ? existing + Environment.NewLine : "")
            + string.Join(Environment.NewLine, urls);

        int added = Input.InputUrlCount - before;
        Log(LogLevel.Info, $"{fileName} から {urls.Count} 件の URL を読み込みました（新規 {added} 件）");
    }

    private bool CanLoadUrlsFromFile() => !IsRunning;

    /// <summary>⑥ 確認。URL 形式チェックと PR 情報取得（C1）。結果を ⑦ PR 一覧に表示する。</summary>
    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        PersistPat();
        Input.PrItems.Clear();

        // 先に全行を出してから順に取得する（形式が不正な行はその場でエラー表示）
        var targets = new List<(PrItemViewModel Item, PrRef Pr)>();
        foreach (var url in Input.GetInputUrls())
        {
            var pr = PrUrlParser.TryParse(url);
            var item = new PrItemViewModel
            {
                Url = url,
                PullRequestId = pr?.PullRequestId,
                Repository = pr?.Repository ?? "",
                Title = pr is null ? "URL の形式が不正です" : "取得中...",
                IsError = pr is null,
            };
            Input.PrItems.Add(item);
            if (pr is not null)
            {
                targets.Add((item, pr));
            }
        }

        var loader = new PrLoader(new AzureDevOpsClient(Http, CredentialProvider.ResolvePat(Pat)));
        int loaded = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            var (item, pr) = targets[i];
            try
            {
                var data = await loader.LoadAsync(pr);
                item.Title = data.Title;
                item.Branch = $"{data.SourceBranch} → {data.TargetBranch}";
                item.Status = PrInfoWriter.StatusText(data.Status);
                item.FileCount = data.Changes.Count;
                loaded++;
            }
            catch (AzureDevOpsException ex) when (ex.IsAuthError)
            {
                // 認証エラーは他の PR でも同じなので、その場で止める
                item.IsError = true;
                item.Title = ex.Message;
                foreach (var (rest, _) in targets.Skip(i + 1))
                {
                    rest.IsError = true;
                    rest.Title = "認証エラーのため取得を中止しました";
                }

                Log(LogLevel.Error, $"{ex.Message}");
                _dialogs.ShowError(ex.Message);
                return;
            }
            catch (AzureDevOpsException ex)
            {
                item.IsError = true;
                item.Title = ex.Message;
                Log(LogLevel.Error, $"PR {pr.PullRequestId}: {ex.Message}");
            }
        }

        int errors = Input.PrItems.Count - loaded;
        Log(errors == 0 ? LogLevel.Info : LogLevel.Warning,
            $"{Input.PrItems.Count} 件中 {loaded} 件の PR 情報を取得しました（エラー {errors} 件）");
    }

    private bool CanConfirm() => !IsRunning && !Input.IsSearchMode && Input.InputUrlCount > 0;

    // ---- 条件で検索 ----

    private AzureDevOpsClient CreateClient() => new(Http, CredentialProvider.ResolvePat(Pat));

    /// <summary>
    /// 検索。組織・プロジェクト・作成者・期間・状態で PR を探し、PR 一覧に出す（すべてチェック済み）。
    /// その後、変更ファイル数を 4 件ずつ並行して取得して埋める。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync()
    {
        PersistPat();
        var search = Input.Search;
        var criteria = search.ToCriteria();
        if (PrSearch.Validate(criteria) is { } error)
        {
            Log(LogLevel.Warning, $"{error}");
            _dialogs.ShowError(error);
            return;
        }

        string organization = PrSearch.NormalizeOrganization(criteria.Organization)!;
        Log(LogLevel.Info, $"PR を検索しています（{organization} / {criteria.Project}）...");
        var client = CreateClient();
        PrSearchResult result;
        try
        {
            result = await PrSearch.SearchAsync(client, criteria);
        }
        catch (AzureDevOpsException ex)
        {
            Log(LogLevel.Error, $"検索できませんでした: {ex.Message}");
            _dialogs.ShowError(ex.Message);
            return;
        }

        // 検索できた条件を次回起動時のために覚えておく（組織は URL の形にそろえる）
        _lastSearch = criteria with { Organization = organization };
        search.Organization = organization;
        RememberUsed(_lastSearch);
        PersistSettings();

        var items = result.Items.Select(p => new PrItemViewModel
        {
            Url = p.Ref.SourceUrl,
            PullRequestId = p.Ref.PullRequestId,
            Title = p.Title,
            Repository = p.Ref.Repository,
            Author = p.CreatedBy,
            CreatedDate = p.CreationDate,
            Branch = $"{p.SourceBranch} → {p.TargetBranch}",
            Status = PrInfoWriter.StatusText(p.Status),
            IsChecked = true,
        }).ToList();
        search.SetResults(items);
        search.SetAuthorCandidates(search.AuthorCandidates.Concat(PrSearch.AuthorNames(result.Items))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList());

        Log(items.Count == 0 ? LogLevel.Warning : LogLevel.Info, $"{items.Count} 件の PR が見つかりました");
        if (result.Truncated)
        {
            Log(LogLevel.Warning, $"取得件数が上限（{PrSearch.MaxResults} 件）に達しました。漏れがないよう期間を狭めて検索してください");
        }

        await LoadChangeCountsAsync(items, client);
    }

    private bool CanSearch() => !IsRunning && Input.IsSearchMode;

    /// <summary>検索結果の変更ファイル数を埋める（同時に 4 件まで）。失敗した PR は警告だけ出す。</summary>
    private async Task LoadChangeCountsAsync(IReadOnlyList<PrItemViewModel> items, AzureDevOpsClient client)
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(items.Select(async item =>
        {
            await gate.WaitAsync();
            try
            {
                if (PrUrlParser.TryParse(item.Url) is { } pr)
                {
                    item.FileCount = await PrSearch.GetChangeCountAsync(client, pr);
                }
            }
            catch (AzureDevOpsException ex)
            {
                Log(LogLevel.Warning, $"PR {item.PullRequestId}: 変更ファイル数を取得できませんでした: {ex.Message}");
            }
            finally
            {
                gate.Release();
            }
        }));
    }

    /// <summary>
    /// 改善⑤ 検索結果でチェックした PR を「レビュー議事録リンク集.xlsx」の形で書き出す。
    /// 保存先は毎回ダイアログで選ぶ（最初は出力先フォルダ）。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExportReviewLinks))]
    private void ExportReviewLinks()
    {
        var links = Input.Search.GetCheckedItems()
            .Where(i => i.PullRequestId is not null)
            .Select(i => new ReviewLink(i.PullRequestId!.Value, i.Title, i.Repository, i.Url))
            .ToList();
        if (_dialogs.PickSaveFile("レビュー議事録リンク集の保存先", "Excel ブック (*.xlsx)|*.xlsx", ReviewLinkListExporter.DefaultFileName, OutputFolder.Trim()) is not { } path)
        {
            return;
        }

        try
        {
            ReviewLinkListExporter.Save(path, links);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            string message = $"レビュー議事録リンク集を保存できませんでした。Excel で開いている場合は閉じてからやり直してください。\n{path}\n{ex.Message}";
            Log(LogLevel.Error, $"{message.Replace('\n', ' ')}");
            _dialogs.ShowError(message);
            return;
        }

        string counts = string.Join("、", ReviewLinkListExporter.Group(links).Select(g => $"{g.Heading.TrimEnd(':')} {g.Links.Count} 件"));
        Log(LogLevel.Info, $"レビュー議事録リンク集を出力しました（{counts}）: {path}");
    }

    private bool CanExportReviewLinks() => !IsRunning && Input.IsSearchMode && Input.Search.GetCheckedItems().Count > 0;

    /// <summary>組織の候補（入力済みの URL の組織、入力中の組織、前回の組織）を最新にする。組織のプルダウンを開くときに呼ぶ。</summary>
    public void RefreshOrganizationCandidates(PrSearchViewModel search)
    {
        var organizations = Input.GetInputUrls()
            .Select(PrUrlParser.TryParse)
            .OfType<PrRef>()
            .Select(p => p.BaseUrl)
            .Concat(new[] { search.Organization, _savedOrganization }.Select(PrSearch.NormalizeOrganization).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        search.SetOrganizationCandidates(organizations);
    }

    /// <summary>組織のプロジェクト一覧を候補に入れる（組織ごとに 1 回だけ取得）。プロジェクト欄を使うときに呼ぶ。</summary>
    public Task LoadProjectsAsync(PrSearchViewModel search)
    {
        if (PrSearch.NormalizeOrganization(search.Organization) is not { } organization)
        {
            return Task.CompletedTask;
        }

        return LoadCandidatesAsync(
            _projectCache, organization,
            () => CreateClient().GetProjectsAsync(organization, CancellationToken.None),
            projects =>
            {
                // 取得中に組織が変わっていたら入れない
                if (string.Equals(PrSearch.NormalizeOrganization(search.Organization), organization, StringComparison.OrdinalIgnoreCase))
                {
                    search.SetProjects(PrSearch.RecentFirst(projects, search.RecentProjects));
                }
            },
            "プロジェクト一覧を取得できませんでした（プロジェクト名は直接入力できます）");
    }

    /// <summary>プロジェクトのリポジトリを候補に入れる（プロジェクトごとに 1 回だけ取得）。リポジトリ欄を使うときに呼ぶ。</summary>
    public Task LoadRepositoryCandidatesAsync(PrSearchViewModel search)
    {
        if (PrSearch.NormalizeOrganization(search.Organization) is not { } organization || search.Project.Trim() is not { Length: > 0 } project)
        {
            return Task.CompletedTask;
        }

        return LoadCandidatesAsync(
            _repositoryCache, $"{organization}/{project}",
            () => PrSearch.GetRepositoryCandidatesAsync(CreateClient(), organization, project),
            repositories =>
            {
                // 取得中に組織・プロジェクトが変わっていたら入れない
                if (string.Equals(PrSearch.NormalizeOrganization(search.Organization), organization, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(search.Project.Trim(), project, StringComparison.OrdinalIgnoreCase))
                {
                    search.SetRepositoryCandidates(repositories);
                }
            },
            "リポジトリの一覧を取得できませんでした（リポジトリ名は直接入力できます）");
    }

    /// <summary>プロジェクトの最近の PR の作成者を候補に入れる（プロジェクトごとに 1 回だけ取得）。作成者欄を使うときに呼ぶ。</summary>
    public Task LoadAuthorCandidatesAsync(PrSearchViewModel search)
    {
        if (PrSearch.NormalizeOrganization(search.Organization) is not { } organization || search.Project.Trim() is not { Length: > 0 } project)
        {
            return Task.CompletedTask;
        }

        return LoadCandidatesAsync(
            _authorCache, $"{organization}/{project}",
            () => PrSearch.GetAuthorCandidatesAsync(CreateClient(), organization, project),
            authors =>
            {
                if (string.Equals(PrSearch.NormalizeOrganization(search.Organization), organization, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(search.Project.Trim(), project, StringComparison.OrdinalIgnoreCase))
                {
                    search.SetAuthorCandidates(search.AuthorCandidates.Concat(authors)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList());
                }
            },
            "作成者の候補を取得できませんでした（作成者は直接入力できます）");
    }

    private async Task LoadCandidatesAsync(
        Dictionary<string, Task<IReadOnlyList<string>>> cache, string key,
        Func<Task<IReadOnlyList<string>>> fetch, Action<IReadOnlyList<string>> apply, string failureMessage)
    {
        if (!cache.TryGetValue(key, out var task))
        {
            task = fetch();
            cache[key] = task;
        }

        try
        {
            apply(await task);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 次に使うときに取り直す。ログは同じ相手について 1 回だけ
            cache.Remove(key);
            if (_reportedCandidateFailures.Add(key))
            {
                Log(LogLevel.Warning, $"{failureMessage}: {ex.Message}");
            }
        }
    }

    /// <summary>検索モードにしたとき、組織が空なら入力済みの URL（なければ前回）の組織を入れる。</summary>
    private void PrefillOrganization()
    {
        if (Input.Search.Organization.Trim().Length > 0)
        {
            return;
        }

        Input.Search.Organization = Input.GetInputUrls()
            .Select(PrUrlParser.TryParse)
            .OfType<PrRef>()
            .Select(p => p.BaseUrl)
            .FirstOrDefault()
            ?? _savedOrganization;
    }

    /// <summary>⑫ プレビュー。出力予定のフォルダツリーを別画面で表示する。</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task PreviewAsync()
    {
        var preview = new PreviewViewModel(BuildPreviewTree(), "※ 変更ファイルは PR 情報取得の実装後に表示されます");
        if (_dialogs.ShowPreview(preview))
        {
            await RunAsync();
        }
    }

    /// <summary>⑬ 実行／中止。</summary>
    /// <remarks>実行中も [中止] を押せるよう同時実行を許可する（二重実行は IsRunning で防ぐ）。</remarks>
    [RelayCommand(CanExecute = nameof(CanRunOrCancel), AllowConcurrentExecutions = true)]
    private async Task RunOrCancelAsync()
    {
        if (IsRunning)
        {
            _cts?.Cancel();
            return;
        }

        await RunAsync();
    }

    private bool CanStart() => !IsRunning && !string.IsNullOrWhiteSpace(OutputFolder) && Input.Count > 0;

    private bool CanRunOrCancel() => IsRunning || CanStart();

    /// <summary>⑭ 出力先を開く（完了後に有効）。</summary>
    [RelayCommand(CanExecute = nameof(CanOpenOutput))]
    private void OpenOutput()
    {
        if (!Directory.Exists(OutputFolder))
        {
            _dialogs.ShowError($"出力先フォルダが見つかりません。\n{OutputFolder}");
            return;
        }

        _dialogs.OpenInExplorer(OutputFolder);
    }

    private bool CanOpenOutput() => HasCompleted && !IsRunning;

    // ---- 実行処理 ----

    /// <summary>最後の［実行］で読み込めた PR（入力した URL と PR 情報）。</summary>
    private readonly List<(string Url, PrData Data)> _loaded = [];

    /// <summary>
    /// コマンドラインからの実行（<see cref="CommandLine"/>）。［実行］と同じ処理をし、
    /// <paramref name="linkListPath"/> があれば読み込めた PR のレビュー議事録リンク集も書き出す。
    /// </summary>
    /// <returns>エラーがなければ true。</returns>
    public async Task<bool> RunFromCommandLineAsync(string? linkListPath)
    {
        await RunAsync();
        if (linkListPath is not null && _loaded.Count > 0)
        {
            var links = _loaded.Select(l => new ReviewLink(l.Data.Ref.PullRequestId, l.Data.Title, l.Data.Ref.Repository, l.Url)).ToList();
            try
            {
                ReviewLinkListExporter.Save(linkListPath, links);
                Log(LogLevel.Info, $"レビュー議事録リンク集を出力しました（{links.Count} 件）: {linkListPath}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log(LogLevel.Error, $"レビュー議事録リンク集を保存できませんでした: {linkListPath}: {ex.Message}");
            }
        }

        return !Logs.Any(l => l.Level == LogLevel.Error);
    }

    /// <summary>
    /// PR を一括処理する。PR ごとにリポジトリ名で分類（ソース／仕様書／テスト）を決めて出力する。
    /// 1 件の PR・1 ファイルの失敗では止めず、認証エラーだけは全体を止める。
    /// </summary>
    private async Task RunAsync()
    {
        PersistPat();

        // 出力先が使えなければ何も始めない
        var check = OutputFolderValidator.Check(OutputFolder);
        if (check.Error is not null)
        {
            Log(LogLevel.Error, check.Error.Replace('\n', ' '));
            _dialogs.ShowError(check.Error);
            return;
        }

        if (check.Created)
        {
            Log(LogLevel.Info, $"出力先フォルダを作成しました: {OutputFolder.Trim()}");
        }

        // 使える出力先だと分かったので、次回起動時のために覚えておく
        PersistSettings();

        var options = new ExportOptions
        {
            OutputFolder = OutputFolder.Trim(),
            LocalRepositories = GetLocalRepositories(),
            SpecPatterns = PrInputViewModel.SplitPatterns(Input.SpecPatterns),
            TestPatterns = PrInputViewModel.SplitPatterns(Input.TestPatterns),
            WritePrInfo = WritePrInfo,
            ZipCode = ZipCode,
            ExistingFolder = ExistingFolder,
            CombinedCategories = GetCombinedCategories(),
        };
        var jobs = Input.GetUrls();

        // まとめて出力する分類は、PR をすべて読み込んでから分類ごとに 1 回で書き出す（その分も進捗に数える）
        var combined = new Dictionary<Category, List<PrData>>();
        int combinedSteps = jobs.Select(PrUrlParser.TryParse).OfType<PrRef>()
            .Select(p => Categories.Of(p.Repository)).Distinct().Count(options.CombinedCategories.Contains);

        // 1 回の実行につき PrLoader を 1 つ使う（同じ PR を何度も取得しない）
        var client = new AzureDevOpsClient(Http, CredentialProvider.ResolvePat(Pat));
        var loader = new PrLoader(client);
        IContentSource api = new ApiContentSource(client);
        LocalRepositoriesContentSource? git = null;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsRunning = true;
        HasCompleted = false;
        ProgressValue = 0;
        ProgressMax = Math.Max(jobs.Count + combinedSteps, 1);
        Log(LogLevel.Info, $"=== 実行開始（{jobs.Count} 件）→ {options.OutputFolder}");

        int exported = 0, skipped = 0, errors = 0, warnings = 0;
        _loaded.Clear();
        var done =new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // ローカルリポジトリが指定されていれば、PR ごとに対応するものから git で取得し、取れないファイルだけ API で取得する
            var repositories = new List<GitContentSource>();
            foreach (var repo in options.LocalRepositories)
            {
                if (await GitContentSource.IsRepositoryAsync(repo))
                {
                    repositories.Add(new GitContentSource(repo, api, LogFromAnyThread));
                }
                else
                {
                    warnings++;
                    Log(LogLevel.Warning, $"ローカルリポジトリが git リポジトリではない（または git が見つからない）ため使いません: {repo}");
                }
            }

            if (repositories.Count > 0)
            {
                git = new LocalRepositoriesContentSource(repositories, api, LogFromAnyThread);
                Log(LogLevel.Info, $"ローカルリポジトリ {repositories.Count} 件から取得します");
            }

            var codeExporter = new CodeExporter(git ?? api, LogFromAnyThread);
            var documentExporter = new DocumentExporter(git ?? api, LogFromAnyThread);
            var combinedExporter = new CombinedExporter(git ?? api, LogFromAnyThread);

            foreach (var url in jobs)
            {
                ct.ThrowIfCancellationRequested();
                string tag = "";
                try
                {
                    var pr = PrUrlParser.TryParse(url);
                    if (pr is null)
                    {
                        errors++;
                        Log(LogLevel.Error, $"URL の形式が不正です: {url}");
                        continue;
                    }

                    var category = Categories.Of(pr.Repository);
                    tag = $"[{CategoryFolderName(category)}] ";
                    // 書き方の違う同じ PR の URL は 1 回だけ出力する
                    if (!done.Add($"{pr.BaseUrl}/{pr.Project}/{pr.Repository}/{pr.PullRequestId}"))
                    {
                        continue;
                    }

                    var data = await loader.LoadAsync(pr, ct);
                    _loaded.Add((url, data));
                    if (options.CombinedCategories.Contains(category))
                    {
                        Log(LogLevel.Info, $"{tag}PR {pr.PullRequestId}: 読み込みました（変更ファイル {data.Changes.Count} 件。あとでまとめて出力します）");
                        (combined.TryGetValue(category, out var list) ? list : combined[category] = []).Add(data);
                        continue;
                    }

                    Log(LogLevel.Info, $"{tag}PR {pr.PullRequestId}: 出力中（変更ファイル {data.Changes.Count} 件）");
                    var result = category == Category.Source
                        ? await codeExporter.ExportAsync(data, options, ct)
                        : await documentExporter.ExportAsync(data, category, options, ct);
                    warnings += result.Warnings;
                    if (result.Skipped)
                    {
                        skipped++;
                    }
                    else
                    {
                        exported++;
                        Log(LogLevel.Info, $"{tag}PR {pr.PullRequestId}: {result.Files} ファイルを出力しました → {result.Folder}");
                    }
                }
                catch (AzureDevOpsException ex) when (ex.IsAuthError)
                {
                    // 認証エラーは他の PR でも同じなので全体を止める
                    errors++;
                    Log(LogLevel.Error, $"{tag}{ex.Message}");
                    Log(LogLevel.Error, "=== 認証エラーのため中断しました");
                    _dialogs.ShowError(ex.Message);
                    return;
                }
                catch (AzureDevOpsException ex)
                {
                    errors++;
                    Log(LogLevel.Error, $"{tag}{url}: {ex.Message}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors++;
                    Log(LogLevel.Error, $"{tag}{url}: PR フォルダに書き込めませんでした（ファイルを開いていないか確認してください）: {ex.Message}");
                }
                finally
                {
                    ProgressValue++;
                }
            }

            // 読み込めなかった分類はまとめて出力しないので、進捗の全体を実際に出力する分類の数に合わせる
            ProgressMax = Math.Max(jobs.Count + combined.Count, 1);
            foreach (var (category, prs) in combined.OrderBy(c => c.Key))
            {
                ct.ThrowIfCancellationRequested();
                string tag = $"[{CategoryFolderName(category)}] ";
                try
                {
                    Log(LogLevel.Info, $"{tag}PR {prs.Count} 件をまとめて出力中");
                    var result = await combinedExporter.ExportAsync(category, prs, options, ct);
                    warnings += result.Warnings;
                    if (result.Skipped)
                    {
                        skipped += prs.Count;
                    }
                    else
                    {
                        exported += prs.Count;
                        Log(LogLevel.Info, $"{tag}PR {prs.Count} 件の {result.Files} ファイルをまとめて出力しました → {result.Folder}");
                    }
                }
                catch (AzureDevOpsException ex) when (ex.IsAuthError)
                {
                    errors++;
                    Log(LogLevel.Error, $"{tag}{ex.Message}");
                    Log(LogLevel.Error, "=== 認証エラーのため中断しました");
                    _dialogs.ShowError(ex.Message);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors++;
                    Log(LogLevel.Error, $"{tag}フォルダに書き込めませんでした（ファイルを開いていないか確認してください）: {ex.Message}");
                }
                finally
                {
                    ProgressValue++;
                }
            }

            if (git is not null)
            {
                Log(LogLevel.Info, $"ファイルの取得元: ローカル git {git.FromGit} 件、API {git.FromApi} 件");
            }

            Log(errors > 0 ? LogLevel.Error : warnings > 0 ? LogLevel.Warning : LogLevel.Info,
                $"=== 完了しました（出力 {exported} 件、スキップ {skipped} 件、エラー {errors} 件、警告 {warnings} 件）");
        }
        catch (OperationCanceledException)
        {
            Log(LogLevel.Warning, $"=== 中止しました（出力 {exported} 件、エラー {errors} 件、警告 {warnings} 件）");
        }
        finally
        {
            IsRunning = false;
            HasCompleted = true;
            OnPropertyChanged(nameof(ProgressText));
            _cts.Dispose();
            _cts = null;
        }
    }

    private TreeNode BuildPreviewTree()
    {
        var root = new TreeNode(OutputFolder);
        var prs = Input.GetUrls().Select(u => (Url: u, Pr: PrUrlParser.TryParse(u))).ToList();
        foreach (var url in prs.Where(p => p.Pr is null).Select(p => p.Url))
        {
            root.Add($"（URL 不正）{url}");
        }

        // リポジトリ名で決めた分類（コード → 仕様書 → デバッグ）ごとにまとめる
        foreach (var group in prs.Where(p => p.Pr is not null).GroupBy(p => Categories.Of(p.Pr!.Repository)).OrderBy(g => g.Key))
        {
            var categoryNode = root.Add(CategoryFolderName(group.Key));
            if (GetCombinedCategories().Contains(group.Key))
            {
                // まとめて出力：PR フォルダは作らず、リポジトリごとのフォルダにまとめる（仕様書はリポジトリのフォルダも作らず直下に出す）
                if (group.Key == Category.Spec)
                {
                    continue;
                }

                var repositories = group.Select(p => p.Pr!.Repository).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                List<TreeNode> parents = group.Key == Category.Source ? [categoryNode.Add("before"), categoryNode.Add("after")] : [categoryNode];
                foreach (var parent in parents)
                {
                    repositories.ForEach(r => parent.Add(r));
                }

                continue;
            }

            foreach (var (_, pr) in group)
            {
                if (group.Key == Category.Source && ZipCode)
                {
                    categoryNode.Add($"Pull Request {pr!.PullRequestId}.zip", isFolder: false);
                    continue;
                }

                var prNode = categoryNode.Add($"Pull Request {pr!.PullRequestId}");
                if (group.Key == Category.Source)
                {
                    prNode.Add("before");
                    prNode.Add("after");
                }

                if (WritePrInfo)
                {
                    prNode.Add("_PR情報.txt", isFolder: false);
                }
            }
        }

        root.Add("_log");
        return root;
    }

    public static string CategoryFolderName(Category category) => category switch
    {
        Category.Source => "コード",
        Category.Spec => "仕様書",
        Category.Test => "デバッグ",
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    private void OnInputPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PrInputViewModel.Count):
                RunOrCancelCommand.NotifyCanExecuteChanged();
                PreviewCommand.NotifyCanExecuteChanged();
                ExportReviewLinksCommand.NotifyCanExecuteChanged();
                break;
            case nameof(PrInputViewModel.InputUrlCount):
                ConfirmCommand.NotifyCanExecuteChanged();
                break;
            case nameof(PrInputViewModel.IsSearchMode):
                if (Input.IsSearchMode)
                {
                    PrefillOrganization();
                }

                ConfirmCommand.NotifyCanExecuteChanged();
                SearchCommand.NotifyCanExecuteChanged();
                ExportReviewLinksCommand.NotifyCanExecuteChanged();
                break;
        }
    }
}
