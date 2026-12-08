using CommunityToolkit.Mvvm.ComponentModel;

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

    /// <summary>リポジトリ（検索結果のみ）。</summary>
    [ObservableProperty]
    private string _repository = "";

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
