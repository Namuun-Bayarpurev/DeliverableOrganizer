using System.IO;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>
/// まとめて出力。分類ごとに、PR フォルダに分けず全 PR の変更を 1 つにまとめて書き出す（_PR情報.txt は書かない）。
/// <list type="bullet">
/// <item>コード：<c>&lt;出力先&gt;\コード\before\{リポジトリ}</c> に修正前、<c>after\{リポジトリ}</c> に修正後</item>
/// <item>仕様書・テスト：<c>&lt;出力先&gt;\仕様書（またはデバッグ）\{リポジトリ}</c> に修正後</item>
/// </list>
/// 同じファイルを複数の PR が変更していれば、修正後は最後の PR、修正前は最初の PR のものを使う。
/// PR の先後は完了日で決める（未完了の PR は完了した PR の後で、最後のコミット日時の順）。
/// </summary>
/// <param name="log">ログ出力。複数スレッドから呼ばれる。</param>
public sealed class CombinedExporter(IContentSource source, Action<LogLevel, string> log)
{
    private const string BeforeFolder = "before";
    private const string AfterFolder = "after";

    /// <summary>1 つの分類の PR をまとめて書き出す。1 ファイルの失敗は警告にして続ける。</summary>
    /// <inheritdoc cref="CodeExporter.ExportAsync" path="/exception"/>
    public async Task<ExportResult> ExportAsync(Category category, IReadOnlyList<PrData> prs, ExportOptions options, CancellationToken ct)
    {
        string root = Path.Combine(options.OutputFolder, CategoryFolder(category));
        var jobs = Plan(category, prs, options);
        if (jobs.Count == 0)
        {
            log(LogLevel.Warning, $"{CategoryFolder(category)}: まとめて出力する変更ファイルがありません");
        }

        // C6 既存フォルダの扱いは、まとめて出力するフォルダ（before／after、またはリポジトリのフォルダ）ごとに行う
        var targets = TargetFolders(category, prs).Select(f => Path.Combine(root, f)).Where(Directory.Exists).ToList();
        if (targets.Count > 0)
        {
            switch (options.ExistingFolder)
            {
                case ExistingFolderMode.Skip:
                    log(LogLevel.Info, $"{CategoryFolder(category)}: フォルダが既にあるためスキップしました（{string.Join("、", targets)}）");
                    return new ExportResult(root, 0, 0, Skipped: true);
                case ExistingFolderMode.Recreate:
                    targets.ForEach(CodeExporter.DeleteFolder);
                    break;
            }
        }

        Directory.CreateDirectory(root);
        var (files, warnings) = await CodeExporter.WriteFilesAsync(source, log, root, jobs, options.MaxParallel, ct);
        return new ExportResult(root, files, warnings, Skipped: false);
    }

    /// <summary>まとめて出力する分類のフォルダ名（コード／仕様書／デバッグ）。</summary>
    public static string CategoryFolder(Category category) => category switch
    {
        Category.Source => CodeExporter.CategoryFolder,
        Category.Spec => DocumentExporter.SpecFolder,
        Category.Test => DocumentExporter.TestFolder,
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    /// <summary>分類フォルダの中で、まとめて出力するフォルダ（コードは before／after、仕様書・テストはリポジトリ名）。</summary>
    public static IReadOnlyList<string> TargetFolders(Category category, IEnumerable<PrData> prs) =>
        category == Category.Source
            ? [BeforeFolder, AfterFolder]
            : prs.Select(p => p.Ref.Repository).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>PR の先後。完了した PR を完了日の順に並べ、その後に未完了の PR を最後のコミット日時の順に並べる。</summary>
    public static IReadOnlyList<PrData> Order(IEnumerable<PrData> prs) =>
        prs.OrderBy(p => p.ClosedDate is null)
            .ThenBy(p => p.ClosedDate ?? (p.Commits.Count > 0 ? p.Commits[^1].Date : DateTimeOffset.MaxValue))
            .ThenBy(p => p.Ref.PullRequestId)
            .ToList();

    /// <summary>
    /// 書き出すファイルを決める。ファイルはリポジトリとパスで区別する（大文字小文字は区別しない）。
    /// 修正後：最後に変更した PR の版（最後の PR で削除・名前変更されていれば出さない）。
    /// 修正前（コードのみ）：最初に変更した PR の修正前の版（最初の PR で追加・名前変更されたファイルは出さない）。
    /// </summary>
    public static IReadOnlyList<(PrRef Pr, ExportJob Job)> Plan(Category category, IEnumerable<PrData> prs, ExportOptions options)
    {
        var patterns = category switch
        {
            Category.Spec => options.SpecPatterns,
            Category.Test => options.TestPatterns,
            _ => [],
        };

        // 値が null のものは「決まったが出さない」
        var before = new Dictionary<string, (PrRef, ExportJob)?>(StringComparer.OrdinalIgnoreCase);
        var after = new Dictionary<string, (PrRef, ExportJob)?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pr in Order(prs))
        {
            string repository = pr.Ref.Repository;
            string afterFolder = category == Category.Source ? Path.Combine(AfterFolder, repository) : repository;
            foreach (var change in pr.Changes)
            {
                string? oldPath = change.ChangeType switch
                {
                    ChangeType.Edit or ChangeType.Delete => change.Path,
                    ChangeType.Rename => change.OriginalPath ?? change.Path,
                    _ => null,
                };

                if (category == Category.Source)
                {
                    if (oldPath is not null)
                    {
                        before.TryAdd(Key(repository, oldPath), (pr.Ref, new ExportJob(pr.BaseSha, oldPath, Path.Combine(BeforeFolder, repository))));
                    }

                    if (change.ChangeType is ChangeType.Add or ChangeType.Rename)
                    {
                        before.TryAdd(Key(repository, change.Path), null);
                    }
                }

                if (change.ChangeType == ChangeType.Rename && oldPath is not null)
                {
                    after[Key(repository, oldPath)] = null;
                }

                bool written = change.ChangeType != ChangeType.Delete && (category == Category.Source || PathPattern.IsMatch(change.Path, patterns));
                after[Key(repository, change.Path)] = written ? (pr.Ref, new ExportJob(pr.HeadSha, change.Path, afterFolder)) : null;
            }
        }

        return before.Values.Concat(after.Values).OfType<(PrRef, ExportJob)>().ToList();
    }

    private static string Key(string repository, string path) => $"{repository}\n{path}";
}
