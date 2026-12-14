using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.ViewModels;

/// <summary>
/// 出力する PR の指定（④〜⑨）。URL・検索・PR 一覧・対象パターン・出力範囲を持つ。
/// 改善⑦ ソース・仕様書・テストのタブは無くし、PR ごとの分類はリポジトリ名で決める（<see cref="Categories.Of"/>）。
/// </summary>
public partial class PrInputViewModel : ObservableObject
{
    public PrInputViewModel()
    {
        Search.CheckedChanged += (_, _) => NotifyCountChanged();
    }

    /// <summary>PR の指定方法。true なら条件で検索、false なら URL を貼り付け。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUrlMode))]
    private bool _isSearchMode;

    public bool IsUrlMode
    {
        get => !IsSearchMode;
        set => IsSearchMode = !value;
    }

    partial void OnIsSearchModeChanged(bool value) => NotifyCountChanged();

    /// <summary>条件で検索するときの入力と結果。</summary>
    public PrSearchViewModel Search { get; } = new();

    /// <summary>⑤ PR URL 入力（1 行 1 URL）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InputUrlCount))]
    private string _urlText = "";

    partial void OnUrlTextChanged(string value) => NotifyCountChanged();

    /// <summary>⑧ 仕様書（_Doc のリポジトリ）の対象パターン（カンマ区切り）。</summary>
    [ObservableProperty]
    private string _specPatterns = "";

    /// <summary>⑧ テスト（_Test のリポジトリ）の対象パターン（カンマ区切り）。</summary>
    [ObservableProperty]
    private string _testPatterns = "";

    /// <summary>⑨ テストの出力範囲。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScopeChanged), nameof(IsScopeAll))]
    private TestScope _testScope = TestScope.Changed;

    public bool IsScopeChanged
    {
        get => TestScope == TestScope.Changed;
        set { if (value) TestScope = TestScope.Changed; }
    }

    public bool IsScopeAll
    {
        get => TestScope == TestScope.All;
        set { if (value) TestScope = TestScope.All; }
    }

    /// <summary>⑦ PR 一覧（URL モード）。</summary>
    public ObservableCollection<PrItemViewModel> PrItems { get; } = [];

    /// <summary>登録件数。URL モードは入力した URL（空行・重複を除く）、検索モードはチェックした PR の数。</summary>
    public int Count => GetUrls().Count;

    /// <summary>URL 入力欄の件数（空行・重複を除く。モードに関係なく数える）。</summary>
    public int InputUrlCount => GetInputUrls().Count;

    /// <summary>PR 一覧の見出し（件数付き）。</summary>
    public string Header => $"PR 一覧 ({Count})";

    /// <summary>出力対象の PR の URL。URL モードは入力欄、検索モードはチェックした検索結果。</summary>
    public IReadOnlyList<string> GetUrls() => IsSearchMode ? Search.GetCheckedUrls() : GetInputUrls();

    private void NotifyCountChanged()
    {
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(Header));
    }

    /// <summary>入力された URL を 1 行 1 件で返す。空行・重複は無視。</summary>
    public IReadOnlyList<string> GetInputUrls() =>
        UrlText.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>カンマ区切りの対象パターンを分解して返す。</summary>
    public static IReadOnlyList<string> SplitPatterns(string patterns) =>
        patterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
