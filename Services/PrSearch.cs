using DeliverableOrganizer.Models;

namespace DeliverableOrganizer.Services;

/// <summary>PR 検索の結果。</summary>
/// <param name="Items">条件に合う PR（基準日の新しい順）</param>
/// <param name="Truncated">取得件数が上限に達した（期間を狭めないと漏れがある）</param>
public sealed record PrSearchResult(IReadOnlyList<PrSummary> Items, bool Truncated);

/// <summary>条件で PR を検索する（プロジェクト・作成者・期間・状態）。</summary>
public static class PrSearch
{
    /// <summary>1 回の検索で取得する上限件数。</summary>
    public const int MaxResults = 1000;

    /// <summary>
    /// 組織の入力を組織の URL にする。形式が正しくなければ <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 組織名だけ（Sysmac）→ https://dev.azure.com/Sysmac。
    /// URL（PR の URL を貼っても可）→ dev.azure.com は先頭のパスまで、*.visualstudio.com はホスト（DefaultCollection 付きならそこまで）。
    /// </remarks>
    public static string? NormalizeOrganization(string? text)
    {
        string value = (text ?? "").Trim().TrimEnd('/');
        if (value.Length == 0)
        {
            return null;
        }

        // 組織名だけ
        if (!value.Contains('/') && !value.Contains('.') && !value.Contains(':'))
        {
            return "https://dev.azure.com/" + Uri.EscapeDataString(value);
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            return segments.Count == 0 ? null : $"{uri.Scheme}://{uri.Host}/{Uri.EscapeDataString(segments[0])}";
        }

        if (uri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase))
        {
            return segments.Count != 0 && segments[0].Equals("DefaultCollection", StringComparison.OrdinalIgnoreCase)
                ? $"{uri.Scheme}://{uri.Host}/{segments[0]}"
                : $"{uri.Scheme}://{uri.Host}";
        }

        return null;
    }

    /// <summary>検索条件の誤り。問題がなければ <see langword="null"/>。</summary>
    public static string? Validate(PrSearchCriteria criteria)
    {
        if (NormalizeOrganization(criteria.Organization) is null)
        {
            return "組織を正しく入力してください（例: https://dev.azure.com/組織名 または 組織名）。";
        }

        if (string.IsNullOrWhiteSpace(criteria.Project))
        {
            return "プロジェクトを選択してください。";
        }

        if (criteria.From is { } from && criteria.To is { } to && from.Date > to.Date)
        {
            return "期間の開始日が終了日より後になっています。";
        }

        if (criteria.Statuses.Count == 0)
        {
            return "状態を 1 つ以上選んでください。";
        }

        if (criteria.TimeBase == PrTimeBase.Closed && criteria.Statuses.All(s => s == PrStatusFilter.Active))
        {
            return "アクティブな PR には完了日がありません。基準を「作成日」にするか、状態を変えてください。";
        }

        return null;
    }

    /// <summary>
    /// 選んだ状態を API に渡す状態にする（API は 1 回に 1 つしか指定できないので、状態ごとに検索する）。
    /// 完了・アクティブ・破棄の 3 つとも選んだときは all で 1 回にする。
    /// 基準が完了日のときは、完了日のないアクティブを除く。
    /// </summary>
    public static IReadOnlyList<PrStatusFilter> ToQueryStatuses(IReadOnlyList<PrStatusFilter> statuses, PrTimeBase timeBase)
    {
        var set = statuses.ToHashSet();
        if (set.Contains(PrStatusFilter.All)
            || (set.Contains(PrStatusFilter.Completed) && set.Contains(PrStatusFilter.Active) && set.Contains(PrStatusFilter.Abandoned)))
        {
            return [PrStatusFilter.All];
        }

        if (timeBase == PrTimeBase.Closed)
        {
            set.Remove(PrStatusFilter.Active);
        }

        // 並びは画面の順（完了・アクティブ・破棄）
        return Enum.GetValues<PrStatusFilter>().Where(set.Contains).ToList();
    }

    /// <summary>
    /// 期間（日付）を検索用の時刻の範囲にする。開始日の 0:00 から、終了日の翌日 0:00 の手前まで（ローカル時刻）。
    /// </summary>
    public static (DateTimeOffset? Min, DateTimeOffset? MaxExclusive) ToTimeRange(DateTime? from, DateTime? to) =>
        (from is { } f ? LocalMidnight(f.Date) : null, to is { } t ? LocalMidnight(t.Date.AddDays(1)) : null);

    private static DateTimeOffset LocalMidnight(DateTime date) =>
        new(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(date));

    /// <summary>作成者・期間で絞り込み、基準日の新しい順に並べる。</summary>
    /// <remarks>
    /// API の期間指定が効かない環境でも結果が変わらないよう、期間はここでも確かめる。
    /// 作成者は表示名・メールアドレスの部分一致（大文字・小文字と空白は無視）。
    /// </remarks>
    public static IReadOnlyList<PrSummary> Filter(IEnumerable<PrSummary> items, PrSearchCriteria criteria)
    {
        var (min, max) = ToTimeRange(criteria.From, criteria.To);
        var authors = SplitAuthors(criteria.Author).Select(Compact).ToList();
        return items
            .Where(p => authors.Count == 0 || authors.Any(author =>
                Compact(p.CreatedBy).Contains(author, StringComparison.OrdinalIgnoreCase)
                || Compact(p.CreatedByUniqueName).Contains(author, StringComparison.OrdinalIgnoreCase)))
            .Where(p =>
            {
                if (min is null && max is null)
                {
                    return true;
                }

                DateTimeOffset? date = BaseDate(p, criteria.TimeBase);
                return date is { } d && (min is null || d >= min) && (max is null || d < max);
            })
            // 同じ PR を 2 回指定したリポジトリなどで重ねて取得しても 1 件にする
            .DistinctBy(p => (p.Ref.Project.ToUpperInvariant(), p.Ref.Repository.ToUpperInvariant(), p.Ref.PullRequestId))
            .OrderByDescending(p => BaseDate(p, criteria.TimeBase) ?? p.CreationDate)
            .ThenByDescending(p => p.Ref.PullRequestId)
            .ToList();
    }

    /// <summary>条件で PR を検索する。条件は <see cref="Validate"/> で確認済みであること。</summary>
    /// <exception cref="AzureDevOpsException">取得に失敗した。</exception>
    public static async Task<PrSearchResult> SearchAsync(AzureDevOpsClient client, PrSearchCriteria criteria, CancellationToken ct = default)
    {
        string organization = NormalizeOrganization(criteria.Organization)
            ?? throw new ArgumentException("組織の形式が正しくありません。", nameof(criteria));
        var (min, max) = ToTimeRange(criteria.From, criteria.To);
        string project = criteria.Project.Trim();

        // リポジトリの指定がなければプロジェクト全体を 1 回で、あればリポジトリごとに検索する。状態も状態ごとに検索する（上限もそれぞれ）
        IReadOnlyList<string?> repositories = criteria.Repositories is { Count: > 0 } named ? named : [null];
        var statuses = ToQueryStatuses(criteria.Statuses, criteria.TimeBase);
        var all = new List<PrSummary>();
        bool truncated = false;
        foreach (var repository in repositories)
        {
            foreach (var status in statuses)
            {
                var items = await client.SearchPullRequestsAsync(
                    organization, project, status, criteria.TimeBase, min, max, MaxResults, ct, repository);
                truncated |= items.Count >= MaxResults;
                all.AddRange(items);
            }
        }

        return new PrSearchResult(Filter(all, criteria), truncated);
    }

    /// <summary>リポジトリの候補（プロジェクトのリポジトリ。名前順）。</summary>
    /// <exception cref="AzureDevOpsException">取得に失敗した。</exception>
    public static Task<IReadOnlyList<string>> GetRepositoryCandidatesAsync(
        AzureDevOpsClient client, string organization, string project, CancellationToken ct = default) =>
        client.GetRepositoriesAsync(organization, project, ct);

    /// <summary>作成者の候補（プロジェクトの最近の PR の作成者。名前順）。</summary>
    /// <exception cref="AzureDevOpsException">取得に失敗した。</exception>
    public static async Task<IReadOnlyList<string>> GetAuthorCandidatesAsync(
        AzureDevOpsClient client, string organization, string project, CancellationToken ct = default)
    {
        var items = await client.SearchPullRequestsAsync(organization, project, PrStatusFilter.All, PrTimeBase.Created, null, null, 500, ct);
        return AuthorNames(items);
    }

    /// <summary>PR の変更ファイル数（最新イテレーションと分岐元の比較。コミット履歴は取らない）。</summary>
    /// <exception cref="AzureDevOpsException">取得に失敗した。</exception>
    public static async Task<int> GetChangeCountAsync(AzureDevOpsClient client, PrRef pr, CancellationToken ct = default)
    {
        var iteration = (await client.GetIterationsAsync(pr, ct)).MaxBy(i => i.Id)
            ?? throw new AzureDevOpsException($"PR {pr.PullRequestId} にイテレーションがありません。");
        return (await client.GetIterationChangesAsync(pr, iteration.Id, ct)).Count;
    }

    /// <summary>PR の作成者の表示名（重複なし・名前順）。</summary>
    public static IReadOnlyList<string> AuthorNames(IEnumerable<PrSummary> items) =>
        items.Select(p => p.CreatedBy)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>覚えておく「前回使った値」の件数。</summary>
    public const int HistoryLimit = 20;

    /// <summary>使った値を履歴の先頭に足す（重複は前に寄せる。大文字・小文字は区別しない。最大 <see cref="HistoryLimit"/> 件）。</summary>
    public static IReadOnlyList<string> AddToHistory(IEnumerable<string>? history, IEnumerable<string> used) =>
        used.Select(u => u.Trim())
            .Concat(history ?? [])
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(HistoryLimit)
            .ToList();

    /// <summary>前回使った値を先頭にして候補を並べる（前回使った値は候補になくても出す）。</summary>
    public static IReadOnlyList<string> RecentFirst(IEnumerable<string> candidates, IEnumerable<string>? recent) =>
        (recent ?? []).Concat(candidates).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>リポジトリの履歴を分けるキー（組織の URL/プロジェクト。小文字）。</summary>
    public static string RepositoryHistoryKey(string? organization, string? project) =>
        $"{NormalizeOrganization(organization) ?? ""}/{(project ?? "").Trim()}".ToLowerInvariant();

    /// <summary>
    /// 作成者の区切り文字。表示名に「Yamada, Taro」のようにカンマが入ることがあるため、セミコロンだけで区切る。
    /// </summary>
    public const string AuthorDelimiters = ";；";

    /// <summary>作成者の入力を区切って返す（空・重複は除く）。</summary>
    public static IReadOnlyList<string> SplitAuthors(string? text) =>
        (text ?? "").Split(AuthorDelimiters.ToCharArray(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static DateTimeOffset? BaseDate(PrSummary pr, PrTimeBase timeBase) =>
        timeBase == PrTimeBase.Closed ? pr.ClosedDate : pr.CreationDate;

    /// <summary>空白（半角・全角）を除く。「山田 太郎」と「山田太郎」を同じにみなすため。</summary>
    private static string Compact(string? text) =>
        string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c)));
}
