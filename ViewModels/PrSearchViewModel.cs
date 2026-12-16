using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.ViewModels;

/// <summary>プルダウンの項目（値と表示名）。</summary>
public sealed record ChoiceOption<T>(T Value, string Label);

/// <summary>PR を条件で検索するときの入力と結果（機能タブ 1 つ分）。</summary>
public partial class PrSearchViewModel : ObservableObject
{
    public PrSearchViewModel()
    {
        // 既定の期間は先月 1 日〜末日
        var firstOfThisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _from = firstOfThisMonth.AddMonths(-1);
        _to = firstOfThisMonth.AddDays(-1);
    }

    /// <summary>チェックした PR が変わった（タブの件数を更新するため）。</summary>
    public event EventHandler? CheckedChanged;

    /// <summary>組織（組織名または URL）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecentRepositories))]
    private string _organization = "";

    // ---- 前回使った値（候補の一番上に出す） ----

    /// <summary>前回使ったプロジェクト（新しい順）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _recentProjects = [];

    /// <summary>前回使った作成者（新しい順）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _recentAuthors = [];

    /// <summary>前回使ったリポジトリ（「組織の URL/プロジェクト」ごと）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecentRepositories))]
    private IReadOnlyDictionary<string, IReadOnlyList<string>> _repositoryHistory = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>今の組織・プロジェクトで前回使ったリポジトリ（新しい順）。</summary>
    public IReadOnlyList<string> RecentRepositories =>
        RepositoryHistory.TryGetValue(PrSearch.RepositoryHistoryKey(Organization, Project), out var list) ? list : [];

    /// <summary>組織の候補（入力済みの URL と前回の値）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _organizationCandidates = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecentRepositories))]
    private string _project = "";

    /// <summary>プロジェクトの候補（組織から取得）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _projects = [];

    /// <summary>リポジトリの区切り文字（どれでも区切りとみなす）。</summary>
    public const string RepositoryDelimiters = ",、;";

    /// <summary>リポジトリ（カンマ区切りで複数可。空欄ならプロジェクト内の全リポジトリ）。</summary>
    [ObservableProperty]
    private string _repository = "";

    /// <summary>リポジトリの候補（プロジェクトから取得）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _repositoryCandidates = [];

    /// <summary>入力されたリポジトリ（空・重複は除く）。</summary>
    public IReadOnlyList<string> GetRepositories() =>
        Repository.Split(RepositoryDelimiters.ToCharArray(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>作成者（表示名・メールアドレスの一部。空欄なら全員）。</summary>
    [ObservableProperty]
    private string _author = "";

    /// <summary>作成者の候補（プロジェクトの最近の PR の作成者）。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _authorCandidates = [];

    [ObservableProperty]
    private DateTime? _from;

    [ObservableProperty]
    private DateTime? _to;

    [ObservableProperty]
    private PrTimeBase _timeBase = PrTimeBase.Created;

    // ---- 状態（複数選べる） ----

    /// <summary>状態: 完了。</summary>
    [ObservableProperty]
    private bool _statusCompleted = true;

    /// <summary>状態: アクティブ。</summary>
    [ObservableProperty]
    private bool _statusActive;

    /// <summary>状態: 破棄。</summary>
    [ObservableProperty]
    private bool _statusAbandoned;

    /// <summary>選んだ状態（完了・アクティブ・破棄の順）。</summary>
    public IReadOnlyList<PrStatusFilter> GetStatuses() =>
        new (bool Selected, PrStatusFilter Status)[]
        {
            (StatusCompleted, PrStatusFilter.Completed),
            (StatusActive, PrStatusFilter.Active),
            (StatusAbandoned, PrStatusFilter.Abandoned),
        }.Where(s => s.Selected).Select(s => s.Status).ToList();

    public IReadOnlyList<ChoiceOption<PrTimeBase>> TimeBaseOptions { get; } =
    [
        new(PrTimeBase.Created, "作成日"),
        new(PrTimeBase.Closed, "完了日"),
    ];

    /// <summary>検索結果（PR 一覧）。</summary>
    public ObservableCollection<PrItemViewModel> Results { get; } = [];

    /// <summary>チェックした PR の URL（出力対象）。</summary>
    public IReadOnlyList<string> GetCheckedUrls() =>
        Results.Where(r => r.IsChecked && !r.IsError).Select(r => r.Url).ToList();

    public PrSearchCriteria ToCriteria() =>
        new(Organization.Trim(), Project.Trim(), Author.Trim(), From, To, TimeBase, GetStatuses(), GetRepositories());

    // 候補（ItemsSource）を入れ替えると、編集できるコンボボックスは入力中の文字を消すことがあるので戻す

    public void SetOrganizationCandidates(IReadOnlyList<string> items)
    {
        if (OrganizationCandidates.SequenceEqual(items))
        {
            return;
        }

        string text = Organization;
        OrganizationCandidates = items;
        Organization = text;
    }

    public void SetProjects(IReadOnlyList<string> items)
    {
        if (Projects.SequenceEqual(items))
        {
            return;
        }

        string text = Project;
        Projects = items;
        Project = text;
    }

    public void SetRepositoryCandidates(IReadOnlyList<string> items)
    {
        if (RepositoryCandidates.SequenceEqual(items))
        {
            return;
        }

        string text = Repository;
        RepositoryCandidates = items;
        Repository = text;
    }

    public void SetAuthorCandidates(IReadOnlyList<string> items)
    {
        if (AuthorCandidates.SequenceEqual(items))
        {
            return;
        }

        string text = Author;
        AuthorCandidates = items;
        Author = text;
    }

    /// <summary>検索結果を入れ替える。</summary>
    public void SetResults(IEnumerable<PrItemViewModel> items)
    {
        foreach (var old in Results)
        {
            old.PropertyChanged -= OnResultPropertyChanged;
        }

        Results.Clear();
        foreach (var item in items)
        {
            item.PropertyChanged += OnResultPropertyChanged;
            Results.Add(item);
        }

        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>チェックした PR（エラーの行を除く）。</summary>
    public IReadOnlyList<PrItemViewModel> GetCheckedItems() =>
        Results.Where(r => r.IsChecked && !r.IsError).ToList();

    [RelayCommand]
    private void CheckAll() => SetAllChecked(true);

    [RelayCommand]
    private void UncheckAll() => SetAllChecked(false);

    private void SetAllChecked(bool value)
    {
        foreach (var item in Results)
        {
            item.IsChecked = value;
        }
    }

    private void OnResultPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PrItemViewModel.IsChecked) or nameof(PrItemViewModel.IsError))
        {
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
