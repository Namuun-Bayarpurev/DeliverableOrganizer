namespace DeliverableOrganizer.Models;

/// <summary>PR URL の解析結果。</summary>
/// <param name="BaseUrl">例: https://dev.azure.com/Sysmac または https://xxx.visualstudio.com</param>
public sealed record PrRef(string BaseUrl, string Project, string Repository, int PullRequestId, string SourceUrl);

/// <summary>PR 内の変更ファイル 1 件。</summary>
/// <param name="Path">リポジトリ内パス（修正後）</param>
/// <param name="OriginalPath">名前変更時の旧パス</param>
public sealed record FileChange(string Path, string? OriginalPath, ChangeType ChangeType);

/// <summary>PR のコミット 1 件。</summary>
public sealed record CommitInfo(string Sha, string Author, DateTimeOffset Date, string Message);

/// <summary>PR の取得結果（C1）。</summary>
public sealed class PrData
{
    public required PrRef Ref { get; init; }
    public string Title { get; init; } = "";
    public string SourceBranch { get; init; } = "";
    public string TargetBranch { get; init; } = "";
    public string Status { get; init; } = "";

    /// <summary>完了日（未完了なら <see langword="null"/>）。まとめて出力で PR の先後を決めるのに使う。</summary>
    public DateTimeOffset? ClosedDate { get; init; }

    /// <summary>修正前 SHA（merge-base / commonRefCommit）</summary>
    public string BaseSha { get; init; } = "";

    /// <summary>修正後 SHA（PR 最新コミット / sourceRefCommit）</summary>
    public string HeadSha { get; init; } = "";

    public IReadOnlyList<FileChange> Changes { get; init; } = [];
    public IReadOnlyList<CommitInfo> Commits { get; init; } = [];
}

/// <summary>出力条件。</summary>
public sealed class ExportOptions
{
    public string OutputFolder { get; init; } = "";
    /// <summary>ローカルリポジトリ（複数可）。PR ごとに、そのリポジトリを指すリモートがあるものを使う。</summary>
    public IReadOnlyList<string> LocalRepositories { get; init; } = [];
    public IReadOnlyList<string> SpecPatterns { get; init; } = [];
    public IReadOnlyList<string> TestPatterns { get; init; } = [];
    public bool WritePrInfo { get; init; } = true;

    /// <summary>コードを PR ごとに zip にする（<c>コード\Pull Request {id}.zip</c>。中は <c>Pull Request {id}\before</c>・<c>after</c>）。まとめて出力には使わない。</summary>
    public bool ZipCode { get; init; }
    public ExistingFolderMode ExistingFolder { get; init; } = ExistingFolderMode.Recreate;

    /// <summary>まとめて出力する分類（PR フォルダに分けず、分類ごとに 1 つにまとめる）。</summary>
    public IReadOnlySet<Category> CombinedCategories { get; init; } = new HashSet<Category>();
    public string PrFolderFormat { get; init; } = "Pull Request {id}";
    public int MaxParallel { get; init; } = 4;
}

/// <summary>画面ログ 1 行。</summary>
public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public string Display => Level switch
    {
        LogLevel.Warning => $"[警告] {Message}",
        LogLevel.Error => $"[エラー] {Message}",
        _ => Message,
    };
}

/// <summary>PR 検索の結果 1 件（一覧の表示に使う概要。変更ファイルは含まない）。</summary>
public sealed record PrSummary(
    PrRef Ref,
    string Title,
    string CreatedBy,
    string CreatedByUniqueName,
    DateTimeOffset CreationDate,
    DateTimeOffset? ClosedDate,
    string SourceBranch,
    string TargetBranch,
    string Status);

/// <summary>PR 検索の条件。</summary>
/// <param name="Organization">組織の URL（例: https://dev.azure.com/Sysmac）</param>
/// <param name="Author">作成者（表示名またはメールアドレスの一部。空なら全員）</param>
/// <param name="From">期間の開始日（その日を含む。<see langword="null"/> なら指定なし）</param>
/// <param name="To">期間の終了日（その日を含む。<see langword="null"/> なら指定なし）</param>
/// <param name="Statuses">状態（複数可）</param>
/// <param name="Repositories">リポジトリ名（空・<see langword="null"/> ならプロジェクト内の全リポジトリ）</param>
public sealed record PrSearchCriteria(
    string Organization,
    string Project,
    string Author,
    DateTime? From,
    DateTime? To,
    PrTimeBase TimeBase,
    IReadOnlyList<PrStatusFilter> Statuses,
    IReadOnlyList<string>? Repositories = null);
