namespace DeliverableOrganizer.Models;

/// <summary>機能タブの種別（F1〜F3）。</summary>
public enum Category
{
    /// <summary>F1 ソースの整理 → コード\</summary>
    Source,
    /// <summary>F2 仕様書の整理 → 仕様書\</summary>
    Spec,
    /// <summary>F3 テスト結果整理 → デバッグ\</summary>
    Test,
}

/// <summary>既存の PR フォルダがある場合の扱い（C6）。</summary>
public enum ExistingFolderMode
{
    Overwrite,
    Recreate,
    Skip,
}

/// <summary>F3 の出力範囲。</summary>
public enum TestScope
{
    /// <summary>PR の変更分</summary>
    Changed,
    /// <summary>PR 時点の全テスト仕様書</summary>
    All,
}

/// <summary>PR 内のファイル変更種別。</summary>
public enum ChangeType
{
    Edit,
    Add,
    Delete,
    Rename,
}

/// <summary>ログの重要度。</summary>
public enum LogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>PR 検索の状態（searchCriteria.status）。</summary>
public enum PrStatusFilter
{
    /// <summary>完了（completed）</summary>
    Completed,
    /// <summary>アクティブ（active）</summary>
    Active,
    /// <summary>破棄（abandoned）</summary>
    Abandoned,
    /// <summary>すべて（all）</summary>
    All,
}

/// <summary>PR 検索の期間の基準。</summary>
public enum PrTimeBase
{
    /// <summary>作成日</summary>
    Created,
    /// <summary>完了日（完了・破棄になった日）</summary>
    Closed,
}
