using CommunityToolkit.Mvvm.ComponentModel;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.ViewModels;

/// <summary>PR 一覧（⑦）の 1 行。</summary>
public partial class PrItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _url = "";

    [ObservableProperty]
    private int? _pullRequestId;

    [ObservableProperty]
    private string _title = "";

    /// <summary>リポジトリ。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CategoryText))]
    private string _repository = "";

    /// <summary>分類（出力先のフォルダ名。リポジトリ名で決まる）。リポジトリが分からなければ空。</summary>
    public string CategoryText => Repository.Length == 0 ? "" : MainViewModel.CategoryFolderName(Categories.Of(Repository));

    /// <summary>作成者（検索結果のみ）。</summary>
    [ObservableProperty]
    private string _author = "";

    /// <summary>作成日（検索結果のみ）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreatedDateText))]
    private DateTimeOffset? _createdDate;

    public string CreatedDateText => CreatedDate is { } d ? d.ToLocalTime().ToString("yyyy/MM/dd") : "";

    /// <summary>出力対象にするか（検索結果のチェック）。</summary>
    [ObservableProperty]
    private bool _isChecked;

    [ObservableProperty]
    private string _branch = "";

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private int? _fileCount;

    /// <summary>true のとき行を赤表示する。</summary>
    [ObservableProperty]
    private bool _isError;

    public string FileCountText => FileCount is int n ? $"{n} 件" : "";

    partial void OnFileCountChanged(int? value) => OnPropertyChanged(nameof(FileCountText));
}
