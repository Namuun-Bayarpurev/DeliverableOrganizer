using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>
/// F2 仕様書の整理・F3 テスト結果整理。PR で修正・追加・名前変更したファイルの修正後の版を、
/// <c>&lt;出力先&gt;\仕様書（またはデバッグ）\Pull Request {id}</c> の直下にリポジトリ内のフォルダ構成のまま書き出す（before／after は作らない）。
/// 仕様書は先頭の Contents フォルダを外す（<see cref="CombinedExporter.SpecOutputPath"/>。まとめて出力と同じ）。
/// 削除したファイルは出力しない（_PR情報.txt には載る）。
/// </summary>
/// <param name="log">ログ出力。複数スレッドから呼ばれる。</param>
public sealed class DocumentExporter(IContentSource source, Action<LogLevel, string> log)
{
    public const string SpecFolder = "仕様書";
    public const string TestFolder = "デバッグ";

    /// <summary>PR 1 件を書き出す。対象パターンで絞り込む（空なら変更したファイルすべて）。</summary>
    /// <param name="category"><see cref="Category.Spec"/> または <see cref="Category.Test"/>（PR のリポジトリ名で決まる）。</param>
    /// <remarks>F3 の「PR 時点の全テスト仕様書」は不要になったため作らない（PR の変更分だけを出す）。</remarks>
    /// <inheritdoc cref="CodeExporter.ExportAsync" path="/exception"/>
    public Task<ExportResult> ExportAsync(PrData pr, Category category, ExportOptions options, CancellationToken ct)
    {
        var (folder, patterns) = category switch
        {
            Category.Spec => (SpecFolder, options.SpecPatterns),
            Category.Test => (TestFolder, options.TestPatterns),
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, "仕様書・テストの PR だけを出力できます。"),
        };

        var jobs = pr.Changes
            .Where(c => c.ChangeType != ChangeType.Delete && PathPattern.IsMatch(c.Path, patterns))
            .Select(c => new ExportJob(pr.HeadSha, c.Path, SubFolder: "", category == Category.Spec ? CombinedExporter.SpecOutputPath(c.Path) : null))
            .ToList();
        if (jobs.Count == 0)
        {
            log(LogLevel.Warning, patterns.Count == 0
                ? $"PR {pr.Ref.PullRequestId}: 出力する変更ファイルがありません（削除のみ）"
                : $"PR {pr.Ref.PullRequestId}: 対象パターンに一致する変更ファイルがありません（{string.Join(", ", patterns)}）");
        }

        return CodeExporter.ExportFilesAsync(source, log, pr, options, folder, jobs, ct);
    }
}
