using System.IO;
using System.IO.Compression;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>1 つの PR の出力結果。</summary>
/// <param name="Folder">PR フォルダ</param>
/// <param name="Files">書き込んだファイル数（_PR情報.txt を除く）</param>
/// <param name="Warnings">取得・書き込みできずに飛ばしたファイル数</param>
/// <param name="Skipped">既存フォルダがあったので何もしなかった</param>
public sealed record ExportResult(string Folder, int Files, int Warnings, bool Skipped);

/// <summary>出力するファイル 1 件。</summary>
/// <param name="Sha">取得するコミット</param>
/// <param name="RepoPath">リポジトリ内パス</param>
/// <param name="SubFolder">PR フォルダ内の出力先（before／after。PR フォルダ直下なら空文字）</param>
/// <param name="LocalPath"><paramref name="SubFolder"/> の下に書くときのパス（/ 区切り）。null ならリポジトリ内パスのまま</param>
public readonly record struct ExportJob(string Sha, string RepoPath, string SubFolder, string? LocalPath = null)
{
    /// <summary><paramref name="SubFolder"/> の下に書くときのパス（/ 区切り）。</summary>
    public string OutputPath => LocalPath ?? RepoPath;
}

/// <summary>
/// F1 ソースの整理。<c>&lt;出力先&gt;\コード\Pull Request {id}\before</c>／<c>after</c> に、リポジトリ内のフォルダ構成のまま書き出す。
/// 修正＝両方、追加＝after のみ、削除＝before のみ、名前変更＝旧パスで before／新パスで after。
/// <see cref="ExportOptions.ZipCode"/> なら PR フォルダを <c>Pull Request {id}.zip</c> にする。
/// </summary>
/// <param name="log">ログ出力。複数スレッドから呼ばれる。</param>
public sealed class CodeExporter(IContentSource source, Action<LogLevel, string> log)
{
    public const string CategoryFolder = "コード";

    /// <summary>PR 1 件を書き出す。1 ファイルの失敗は警告にして続ける。</summary>
    /// <exception cref="AzureDevOpsException">認証エラー（<see cref="AzureDevOpsException.IsAuthError"/>）。処理全体を止めること。</exception>
    /// <exception cref="IOException">PR フォルダを作成・削除できない（ファイルを開いている等）。</exception>
    /// <exception cref="OperationCanceledException">中止された。取得済みのファイルは書き終えてから止まる。</exception>
    public async Task<ExportResult> ExportAsync(PrData pr, ExportOptions options, CancellationToken ct)
    {
        int id = pr.Ref.PullRequestId;
        string zip = Path.Combine(options.OutputFolder, CategoryFolder, PrFolderName(options.PrFolderFormat, id) + ".zip");

        // zip にするときは、既存の zip を既存フォルダと同じように扱う（上書きは作り直しと同じ）
        if (options.ZipCode && File.Exists(zip))
        {
            if (options.ExistingFolder == ExistingFolderMode.Skip)
            {
                log(LogLevel.Info, $"PR {id}: zip が既にあるためスキップしました（{zip}）");
                return new ExportResult(zip, 0, 0, Skipped: true);
            }

            File.SetAttributes(zip, FileAttributes.Normal);
            File.Delete(zip);
        }

        var result = await ExportFilesAsync(source, log, pr, options, CategoryFolder, CreateJobs(pr), ct);
        if (!options.ZipCode || result.Skipped)
        {
            return result;
        }

        // PR フォルダごと zip にして、PR フォルダは消す（zip を開くと Pull Request {id}\before・after）
        ZipFile.CreateFromDirectory(result.Folder, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        DeleteFolder(result.Folder);
        return result with { Folder = zip };
    }

    private static List<ExportJob> CreateJobs(PrData pr)
    {
        var jobs = new List<ExportJob>();
        foreach (var change in pr.Changes)
        {
            if (change.ChangeType is ChangeType.Edit or ChangeType.Delete)
            {
                jobs.Add(new(pr.BaseSha, change.Path, "before"));
            }
            else if (change.ChangeType == ChangeType.Rename)
            {
                jobs.Add(new(pr.BaseSha, change.OriginalPath ?? change.Path, "before"));
            }

            if (change.ChangeType != ChangeType.Delete)
            {
                jobs.Add(new(pr.HeadSha, change.Path, "after"));
            }
        }

        return jobs;
    }

    /// <summary>
    /// F1〜F3 共通。<c>&lt;出力先&gt;\{categoryFolder}\Pull Request {id}</c> を用意し（C6）、<paramref name="jobs"/> のファイルを取得して書き、
    /// _PR情報.txt（C4）を書く。1 ファイルの失敗は警告にして続ける。
    /// </summary>
    internal static async Task<ExportResult> ExportFilesAsync(
        IContentSource source, Action<LogLevel, string> log, PrData pr, ExportOptions options, string categoryFolder, IReadOnlyList<ExportJob> jobs, CancellationToken ct)
    {
        int id = pr.Ref.PullRequestId;
        string prFolder = Path.Combine(options.OutputFolder, categoryFolder, PrFolderName(options.PrFolderFormat, id));

        // C6 既存フォルダの扱い
        if (Directory.Exists(prFolder))
        {
            switch (options.ExistingFolder)
            {
                case ExistingFolderMode.Skip:
                    log(LogLevel.Info, $"PR {id}: フォルダが既にあるためスキップしました（{prFolder}）");
                    return new ExportResult(prFolder, 0, 0, Skipped: true);
                case ExistingFolderMode.Recreate:
                    DeleteFolder(prFolder);
                    break;
            }
        }

        Directory.CreateDirectory(prFolder);
        var (files, warnings) = await WriteFilesAsync(source, log, prFolder, jobs.Select(j => (pr.Ref, j)).ToList(), options.MaxParallel, ct);

        if (options.WritePrInfo)
        {
            await PrInfoWriter.WriteAsync(prFolder, pr);
        }

        return new ExportResult(prFolder, files, warnings, Skipped: false);
    }

    /// <summary>
    /// <paramref name="jobs"/> のファイルを取得して <paramref name="root"/> 配下に書く。1 ファイルの失敗は警告にして続ける。
    /// 同じ出力先のファイルが複数あれば、あとのもので上書きされる（呼び出し側で重ならないようにする）。
    /// </summary>
    /// <returns>書き込んだファイル数と、取得・書き込みできずに飛ばしたファイル数。</returns>
    internal static async Task<(int Files, int Warnings)> WriteFilesAsync(
        IContentSource source, Action<LogLevel, string> log, string root, IReadOnlyList<(PrRef Pr, ExportJob Job)> jobs, int maxParallel, CancellationToken ct)
    {
        int files = 0;
        int warnings = 0;
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallel), CancellationToken = ct };
        await Parallel.ForEachAsync(jobs, parallel, async (item, token) =>
        {
            var (pr, job) = item;
            try
            {
                string dest = ToLocalPath(Path.Combine(root, job.SubFolder), job.OutputPath);
                byte[] content = await source.GetAsync(pr, job.Sha, job.RepoPath, token);

                // 取得できたファイルは中止されても書き終える
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await File.WriteAllBytesAsync(dest, content, CancellationToken.None);
                Interlocked.Increment(ref files);
            }
            catch (AzureDevOpsException ex) when (ex.IsAuthError)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref warnings);
                log(LogLevel.Warning, $"PR {pr.PullRequestId}: {(job.SubFolder.Length == 0 ? "" : job.SubFolder + " ")}{job.RepoPath} を出力できませんでした: {ex.Message}");
            }
        });

        return (files, warnings);
    }

    /// <summary>PR フォルダ名（既定 <c>Pull Request {id}</c>）。</summary>
    public static string PrFolderName(string format, int id) => format.Replace("{id}", id.ToString());

    /// <summary>
    /// リポジトリ内パス（/src/a.cs）を <paramref name="root"/> 配下のパスにする。
    /// <c>..</c> などで <paramref name="root"/> の外に出るパスは受け付けない。
    /// </summary>
    /// <exception cref="ArgumentException">使えないパス。</exception>
    public static string ToLocalPath(string root, string repoPath)
    {
        var segments = repoPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var invalid = Path.GetInvalidFileNameChars();
        if (segments.Length == 0 || segments.Any(s => s is "." or ".." || s.IndexOfAny(invalid) >= 0))
        {
            throw new ArgumentException($"Windows で使えないパスです: {repoPath}");
        }

        return Path.Combine([root, .. segments]);
    }

    /// <summary>読み取り専用のファイルがあっても消せるように属性を外してから消す。</summary>
    internal static void DeleteFolder(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(folder, recursive: true);
    }
}
