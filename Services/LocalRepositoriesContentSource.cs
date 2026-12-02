using System.Collections.Concurrent;
using System.ComponentModel;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>
/// 複数のローカルリポジトリから、PR ごとに使うリポジトリを選んで取得する。
/// PR のリポジトリを指すリモートがあるフォルダ → なければそのコミットを持っているフォルダ → どれもなければ API。
/// </summary>
/// <remarks>選んだ結果は PR のリポジトリ（組織／プロジェクト／リポジトリ）ごとに 1 回だけ決める。</remarks>
/// <param name="log">ログ出力。複数スレッドから呼ばれる。</param>
public sealed class LocalRepositoriesContentSource(
    IReadOnlyList<GitContentSource> repositories, IContentSource fallback, Action<LogLevel, string> log) : IContentSource
{
    private readonly ConcurrentDictionary<string, Lazy<Task<GitContentSource?>>> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private int _withoutRepository;

    /// <summary>git から取得したファイル数。</summary>
    public int FromGit => repositories.Sum(r => r.FromGit);

    /// <summary>API で取得したファイル数（対応するローカルリポジトリがなかった分を含む）。</summary>
    public int FromApi => repositories.Sum(r => r.FromApi) + _withoutRepository;

    public async Task<byte[]> GetAsync(PrRef pr, string commitSha, string path, CancellationToken ct)
    {
        var repository = await ChooseAsync(pr, commitSha, ct);
        if (repository is not null)
        {
            return await repository.GetAsync(pr, commitSha, path, ct);
        }

        var content = await fallback.GetAsync(pr, commitSha, path, ct);
        Interlocked.Increment(ref _withoutRepository);
        return content;
    }

    private Task<GitContentSource?> ChooseAsync(PrRef pr, string sha, CancellationToken ct) =>
        _chosen.GetOrAdd(
            $"{pr.BaseUrl}/{pr.Project}/{pr.Repository}",
            _ => new Lazy<Task<GitContentSource?>>(() => ChooseCoreAsync(pr, sha, ct))).Value;

    private async Task<GitContentSource?> ChooseCoreAsync(PrRef pr, string sha, CancellationToken ct)
    {
        try
        {
            foreach (var repository in repositories)
            {
                if (await repository.PointsToAsync(pr, ct))
                {
                    log(LogLevel.Info, $"リポジトリ {pr.Repository} はローカルリポジトリ {repository.Folder} から取得します");
                    return repository;
                }
            }

            // リモートの名前・URL が違っても（ミラーなど）、コミットを持っていれば SHA 指定で正しく取り出せる
            foreach (var repository in repositories)
            {
                if (await repository.HasCommitAsync(sha, ct))
                {
                    log(LogLevel.Info, $"リポジトリ {pr.Repository} を指すリモートはありませんが、コミットがあるためローカルリポジトリ {repository.Folder} から取得します");
                    return repository;
                }
            }
        }
        catch (Win32Exception ex)
        {
            log(LogLevel.Info, $"git を実行できないため API で取得します: {ex.Message}");
            return null;
        }

        log(LogLevel.Info, $"リポジトリ {pr.Repository} に対応するローカルリポジトリがないため API で取得します");
        return null;
    }
}
