using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>Azure DevOps REST API の呼び出しに失敗した。</summary>
public sealed class AzureDevOpsException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>HTTP ステータス（通信エラーなど応答がない場合は <see langword="null"/>）。</summary>
    public HttpStatusCode? StatusCode { get; } = statusCode;

    /// <summary>認証エラーか。PAT が無効だと 401／403 のほか、サインイン画面付きの 203 が返る。</summary>
    public bool IsAuthError => StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NonAuthoritativeInformation;
}

/// <summary>Azure DevOps REST API（api-version 7.1、Basic 認証）の呼び出し。通信エラー・5xx は 3 回まで試す。</summary>
public sealed class AzureDevOpsClient
{
    private const string ApiVersion = "7.1";
    private const int MaxAttempts = 3;
    private const int ChangesPageSize = 2000;
    private const int CommitsPageSize = 500;
    private const int SearchPageSize = 500;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly AuthenticationHeaderValue? _authorization;
    private readonly TimeSpan _retryDelay;

    /// <param name="http">共有する HttpClient。</param>
    /// <param name="pat">PAT。<see langword="null"/> なら認証ヘッダーを付けない。</param>
    /// <param name="retryDelay">再試行の待ち時間（n 回目は n 倍）。既定 1 秒。</param>
    public AzureDevOpsClient(HttpClient http, string? pat, TimeSpan? retryDelay = null)
    {
        _http = http;
        _authorization = pat is null ? null : new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + pat)));
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
    }

    internal Task<PullRequestDto> GetPullRequestAsync(PrRef pr, CancellationToken ct) =>
        GetJsonAsync<PullRequestDto>(PrUrl(pr, ""), ct);

    internal async Task<IReadOnlyList<IterationDto>> GetIterationsAsync(PrRef pr, CancellationToken ct) =>
        (await GetJsonAsync<ListDto<IterationDto>>(PrUrl(pr, "/iterations"), ct)).Value ?? [];

    /// <summary>イテレーションの変更ファイル（PR の分岐元との比較。フォルダは除く）。</summary>
    internal async Task<IReadOnlyList<FileChange>> GetIterationChangesAsync(PrRef pr, int iterationId, CancellationToken ct)
    {
        var changes = new List<FileChange>();
        int skip = 0;
        int top = ChangesPageSize;
        while (top > 0)
        {
            var page = await GetJsonAsync<ChangesDto>(PrUrl(pr, $"/iterations/{iterationId}/changes", $"$compareTo=0&$top={top}&$skip={skip}"), ct);
            foreach (var entry in page.ChangeEntries ?? [])
            {
                if (entry.Item is { Path: { } path } item && !item.IsFolder && item.GitObjectType != "tree")
                {
                    var type = ToChangeType(entry.ChangeType);
                    changes.Add(new FileChange(path, type == ChangeType.Rename ? entry.OriginalPath ?? entry.SourceServerItem : null, type));
                }
            }

            // 続きがあれば nextSkip / nextTop が返る
            (skip, top) = (page.NextSkip, page.NextTop);
        }

        return changes;
    }

    /// <summary>PR のコミット（API の並びのまま。新しい順）。</summary>
    internal async Task<IReadOnlyList<CommitInfo>> GetCommitsAsync(PrRef pr, CancellationToken ct)
    {
        var commits = new List<CommitInfo>();
        string? token = null;
        do
        {
            string query = $"$top={CommitsPageSize}" + (token is null ? "" : "&continuationToken=" + Uri.EscapeDataString(token));
            using var response = await SendAsync(PrUrl(pr, "/commits", query), ct);
            var page = await ReadJsonAsync<ListDto<CommitDto>>(response, ct);
            commits.AddRange((page.Value ?? []).Select(c => new CommitInfo(c.CommitId, c.Author?.Name ?? "", c.Author?.Date ?? default, c.Comment ?? "")));

            // 続きがあれば継続トークンがヘッダーで返る
            token = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.FirstOrDefault() : null;
        }
        while (!string.IsNullOrEmpty(token));

        return commits;
    }

    /// <summary>
    /// コミット時点のファイル内容（バイト列のまま。文字コード・改行は変換しない）。
    /// Git LFS で管理しているファイルは、ポインタではなく実体を返す（resolveLfs=true）。
    /// </summary>
    /// <param name="path">リポジトリ内パス（例: /src/a.cs）</param>
    /// <param name="commitSha">取得するコミットの SHA</param>
    internal async Task<byte[]> GetItemContentAsync(PrRef pr, string path, string commitSha, CancellationToken ct)
    {
        string url = $"{RepoUrl(pr)}/items?path={Uri.EscapeDataString(path)}"
            + $"&versionDescriptor.version={Uri.EscapeDataString(commitSha)}&versionDescriptor.versionType=commit"
            + $"&resolveLfs=true&$format=octetStream&download=true&api-version={ApiVersion}";
        using var response = await SendAsync(url, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>組織のプロジェクト名（名前順）。</summary>
    /// <param name="organization">組織の URL（例: https://dev.azure.com/Sysmac）</param>
    internal async Task<IReadOnlyList<string>> GetProjectsAsync(string organization, CancellationToken ct)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            string url = $"{organization}/_apis/projects?$top={SearchPageSize}&stateFilter=wellFormed"
                + (token is null ? "" : "&continuationToken=" + Uri.EscapeDataString(token))
                + $"&api-version={ApiVersion}";
            using var response = await SendAsync(url, ct);
            var page = await ReadJsonAsync<ListDto<ProjectDto>>(response, ct);
            names.AddRange((page.Value ?? []).Select(p => p.Name).OfType<string>());

            // 続きがあれば継続トークンがヘッダーで返る
            token = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.FirstOrDefault() : null;
        }
        while (!string.IsNullOrEmpty(token));

        return names.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>プロジェクトのリポジトリ名（名前順。無効にされたリポジトリは除く）。</summary>
    internal async Task<IReadOnlyList<string>> GetRepositoriesAsync(string organization, string project, CancellationToken ct)
    {
        var page = await GetJsonAsync<ListDto<RepositoryListDto>>(
            $"{organization}/{Uri.EscapeDataString(project)}/_apis/git/repositories?api-version={ApiVersion}", ct);
        return (page.Value ?? [])
            .Where(r => !r.IsDisabled)
            .Select(r => r.Name)
            .OfType<string>()
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>PR を状態・期間で検索する（API の並びのまま）。</summary>
    /// <param name="minTime">期間の開始（含む）。<see langword="null"/> なら指定なし</param>
    /// <param name="maxTime">期間の終了（含まない）。<see langword="null"/> なら指定なし</param>
    /// <param name="maxResults">取得する上限件数</param>
    /// <param name="repository">リポジトリ名。<see langword="null"/> ならプロジェクト内の全リポジトリ</param>
    internal async Task<IReadOnlyList<PrSummary>> SearchPullRequestsAsync(
        string organization, string project, PrStatusFilter status, PrTimeBase timeBase,
        DateTimeOffset? minTime, DateTimeOffset? maxTime, int maxResults, CancellationToken ct, string? repository = null)
    {
        // リポジトリを指定したときはリポジトリの API（名前で指定できる）、なければプロジェクトの API
        string endpoint = $"{organization}/{Uri.EscapeDataString(project)}/_apis/git/"
            + (repository is null ? "pullrequests" : $"repositories/{Uri.EscapeDataString(repository)}/pullrequests");
        string query = "searchCriteria.status=" + status switch
        {
            PrStatusFilter.Active => "active",
            PrStatusFilter.Abandoned => "abandoned",
            PrStatusFilter.All => "all",
            _ => "completed",
        };
        if (minTime is not null || maxTime is not null)
        {
            query += "&searchCriteria.queryTimeRangeType=" + (timeBase == PrTimeBase.Closed ? "closed" : "created");
            if (minTime is { } min)
            {
                query += "&searchCriteria.minTime=" + Uri.EscapeDataString(min.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            }

            if (maxTime is { } max)
            {
                query += "&searchCriteria.maxTime=" + Uri.EscapeDataString(max.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            }
        }

        var results = new List<PrSummary>();
        int skip = 0;
        while (results.Count < maxResults)
        {
            int top = Math.Min(SearchPageSize, maxResults - results.Count);
            string url = $"{endpoint}?{query}&$top={top}&$skip={skip}&api-version={ApiVersion}";
            var items = (await GetJsonAsync<ListDto<PullRequestListDto>>(url, ct)).Value ?? [];
            results.AddRange(items.Select(p => ToSummary(organization, project, p)).OfType<PrSummary>());

            // 要求した件数より少なければ最後のページ
            if (items.Count < top)
            {
                break;
            }

            skip += items.Count;
        }

        return results;
    }

    /// <summary>PR の完了日。未完了の PR は closedDate がないか 0001-01-01（時差なし）で返るので <see langword="null"/> にする。</summary>
    internal static DateTimeOffset? ParseClosedDate(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var closed) && closed.Year > 1
            ? closed
            : null;

    private static PrSummary? ToSummary(string organization, string project, PullRequestListDto pr)
    {
        if (pr.PullRequestId <= 0 || pr.Repository?.Name is not { Length: > 0 } repository)
        {
            return null;
        }

        string projectName = pr.Repository.Project?.Name is { Length: > 0 } name ? name : project;
        string url = $"{organization}/{Uri.EscapeDataString(projectName)}/_git/{Uri.EscapeDataString(repository)}/pullrequest/{pr.PullRequestId}";
        return new PrSummary(
            new PrRef(organization, projectName, repository, pr.PullRequestId, url),
            pr.Title ?? "",
            pr.CreatedBy?.DisplayName ?? "",
            pr.CreatedBy?.UniqueName ?? "",
            pr.CreationDate,
            ParseClosedDate(pr.ClosedDate),
            PrLoader.ShortBranchName(pr.SourceRefName),
            PrLoader.ShortBranchName(pr.TargetRefName),
            pr.Status ?? "");
    }

    private static ChangeType ToChangeType(string? changeType)
    {
        // "edit, rename" のように組み合わせで返ることがある
        string value = changeType ?? "";
        return value.Contains("rename", StringComparison.OrdinalIgnoreCase) ? ChangeType.Rename
            : value.Contains("delete", StringComparison.OrdinalIgnoreCase) ? ChangeType.Delete
            : value.Contains("add", StringComparison.OrdinalIgnoreCase) ? ChangeType.Add
            : ChangeType.Edit;
    }

    private static string RepoUrl(PrRef pr) =>
        $"{pr.BaseUrl}/{Uri.EscapeDataString(pr.Project)}/_apis/git/repositories/{Uri.EscapeDataString(pr.Repository)}";

    private static string PrUrl(PrRef pr, string path, string query = "") =>
        $"{RepoUrl(pr)}/pullRequests/{pr.PullRequestId}{path}?{(query.Length == 0 ? "" : query + "&")}api-version={ApiVersion}";

    private async Task<T> GetJsonAsync<T>(string url, CancellationToken ct)
    {
        using var response = await SendAsync(url, ct);
        return await ReadJsonAsync<T>(response, ct);
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct)
            ?? throw new AzureDevOpsException("応答が空です。");
    }

    /// <summary>GET を送り、成功（200）の応答を返す。通信エラー・タイムアウト・5xx・429 は再試行する。</summary>
    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = _authorization;
                response = await _http.SendAsync(request, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                if (attempt < MaxAttempts)
                {
                    await Task.Delay(_retryDelay * attempt, ct);
                    continue;
                }

                throw new AzureDevOpsException($"通信に失敗しました（{MaxAttempts} 回試行）: {ex.Message}", null, ex);
            }

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return response;
            }

            var status = response.StatusCode;
            response.Dispose();
            if (attempt < MaxAttempts && ((int)status >= 500 || status == HttpStatusCode.TooManyRequests))
            {
                await Task.Delay(_retryDelay * attempt, ct);
                continue;
            }

            string where = url[..url.IndexOf('?')];
            string message = status switch
            {
                HttpStatusCode.NotFound when where.EndsWith("/items", StringComparison.Ordinal) => "ファイルが見つかりません（404）",
                HttpStatusCode.NotFound when where.EndsWith("/pullrequests", StringComparison.Ordinal) => $"プロジェクトまたはリポジトリが見つかりません（404）: {where}",
                HttpStatusCode.NotFound when where.EndsWith("/repositories", StringComparison.Ordinal) => $"プロジェクトが見つかりません（404）: {where}",
                HttpStatusCode.NotFound when where.EndsWith("/projects", StringComparison.Ordinal) => $"組織が見つかりません（404）: {where}",
                HttpStatusCode.NotFound => $"PR が見つかりません（404）: {where}",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NonAuthoritativeInformation
                    => $"認証に失敗しました（{(int)status}）。PAT の権限（Code: Read）を確認してください。",
                _ => $"Azure DevOps がエラーを返しました（{(int)status} {status}）: {where}",
            };
            throw new AzureDevOpsException(message, status);
        }
    }
}

// ---- REST API の応答（必要な項目だけ） ----

internal sealed record PullRequestDto(string? Title, string? SourceRefName, string? TargetRefName, string? Status, string? ClosedDate = null);

internal sealed record IterationDto(int Id, CommitRefDto? SourceRefCommit, CommitRefDto? CommonRefCommit);

internal sealed record CommitRefDto(string? CommitId);

internal sealed record ListDto<T>(List<T>? Value);

internal sealed record ChangesDto(List<ChangeEntryDto>? ChangeEntries, int NextSkip, int NextTop);

internal sealed record ChangeEntryDto(ItemDto? Item, string? ChangeType, string? OriginalPath, string? SourceServerItem);

internal sealed record ItemDto(string? Path, bool IsFolder, string? GitObjectType);

internal sealed record CommitDto(string CommitId, AuthorDto? Author, string? Comment);

internal sealed record AuthorDto(string? Name, DateTimeOffset Date);

internal sealed record PullRequestListDto(
    int PullRequestId, string? Title, string? Status, IdentityDto? CreatedBy, DateTimeOffset CreationDate, string? ClosedDate,
    string? SourceRefName, string? TargetRefName, RepositoryDto? Repository);

internal sealed record IdentityDto(string? DisplayName, string? UniqueName);

internal sealed record RepositoryDto(string? Name, ProjectDto? Project);

internal sealed record ProjectDto(string? Name);

internal sealed record RepositoryListDto(string? Name, bool IsDisabled);
