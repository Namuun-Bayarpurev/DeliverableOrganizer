using System.Net;
using System.Text;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Tests;

public class PrSearchTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (AzureDevOpsClient Client, FakeHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        return (new AzureDevOpsClient(new HttpClient(handler), "secret", TimeSpan.Zero), handler);
    }

    private static PrSummary Summary(int id, string author, string created, string? closed = null, string uniqueName = "") =>
        new(new PrRef("https://dev.azure.com/Org", "Proj", "Repo", id, $"https://dev.azure.com/Org/Proj/_git/Repo/pullrequest/{id}"),
            $"PR {id}", author, uniqueName, DateTimeOffset.Parse(created), closed is null ? null : DateTimeOffset.Parse(closed),
            "feature", "main", "completed");

    private static PrSearchCriteria Criteria(
        string author = "", DateTime? from = null, DateTime? to = null,
        PrTimeBase timeBase = PrTimeBase.Created, params PrStatusFilter[] statuses) =>
        new("Org", "Proj", author, from, to, timeBase, statuses.Length == 0 ? [PrStatusFilter.Completed] : statuses);

    [Theory]
    [InlineData("Sysmac", "https://dev.azure.com/Sysmac")]
    [InlineData(" https://dev.azure.com/Sysmac/ ", "https://dev.azure.com/Sysmac")]
    [InlineData("dev.azure.com/Sysmac", "https://dev.azure.com/Sysmac")]
    [InlineData("https://dev.azure.com/Sysmac/My%20Proj/_git/Repo/pullrequest/1", "https://dev.azure.com/Sysmac")]
    [InlineData("https://abc.visualstudio.com/Proj/_git/Repo", "https://abc.visualstudio.com")]
    [InlineData("https://abc.visualstudio.com/DefaultCollection/Proj", "https://abc.visualstudio.com/DefaultCollection")]
    public void 組織の入力を組織の_URL_にする(string input, string expected)
    {
        Assert.Equal(expected, PrSearch.NormalizeOrganization(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://dev.azure.com/")]
    [InlineData("https://github.com/org")]
    [InlineData("ftp://dev.azure.com/Sysmac")]
    public void 組織として使えない入力は_null(string input)
    {
        Assert.Null(PrSearch.NormalizeOrganization(input));
    }

    [Fact]
    public void 条件の誤りを知らせる()
    {
        Assert.Null(PrSearch.Validate(Criteria()));
        Assert.Contains("組織", PrSearch.Validate(Criteria() with { Organization = "" }));
        Assert.Contains("プロジェクト", PrSearch.Validate(Criteria() with { Project = " " }));
        Assert.Contains("開始日", PrSearch.Validate(Criteria(from: new DateTime(2026, 11, 30), to: new DateTime(2026, 11, 1))));
        Assert.Contains("完了日", PrSearch.Validate(Criteria(timeBase: PrTimeBase.Closed, statuses: PrStatusFilter.Active)));
        Assert.Contains("状態", PrSearch.Validate(Criteria() with { Statuses = [] }));

        // 基準が完了日でも、アクティブ以外も選んでいれば正しい
        Assert.Null(PrSearch.Validate(Criteria(timeBase: PrTimeBase.Closed, statuses: [PrStatusFilter.Active, PrStatusFilter.Abandoned])));

        // 開始日と終了日が同じ日は正しい
        Assert.Null(PrSearch.Validate(Criteria(from: new DateTime(2026, 11, 1), to: new DateTime(2026, 11, 1))));
    }

    [Fact]
    public void 作成者は表示名かメールアドレスの部分一致で_空白と大文字小文字は無視する()
    {
        PrSummary[] items =
        [
            Summary(1, "山田 太郎", "2026-11-02T00:00:00+09:00"),
            Summary(2, "佐藤　花子", "2026-11-03T00:00:00+09:00", uniqueName: "hanako.sato@example.com"),
            Summary(3, "Yamada Jiro", "2026-11-04T00:00:00+09:00"),
        ];

        Assert.Equal([1], PrSearch.Filter(items, Criteria("山田太郎")).Select(p => p.Ref.PullRequestId));
        Assert.Equal([2], PrSearch.Filter(items, Criteria("佐藤 花子")).Select(p => p.Ref.PullRequestId));
        Assert.Equal([2], PrSearch.Filter(items, Criteria("HANAKO.SATO")).Select(p => p.Ref.PullRequestId));
        Assert.Equal([3], PrSearch.Filter(items, Criteria("yamada")).Select(p => p.Ref.PullRequestId));

        // 空欄なら全員（基準日の新しい順）
        Assert.Equal([3, 2, 1], PrSearch.Filter(items, Criteria()).Select(p => p.Ref.PullRequestId));
    }

    [Fact]
    public void 作成者はセミコロンで区切って複数指定でき_どれかに一致すれば対象()
    {
        PrSummary[] items =
        [
            Summary(1, "山田 太郎", "2026-11-02T00:00:00+09:00"),
            Summary(2, "佐藤 花子", "2026-11-03T00:00:00+09:00"),
            Summary(3, "Yamada, Jiro", "2026-11-04T00:00:00+09:00"),
        ];

        Assert.Equal([2, 1], PrSearch.Filter(items, Criteria("山田 太郎; 佐藤 花子")).Select(p => p.Ref.PullRequestId));
        Assert.Equal([3, 1], PrSearch.Filter(items, Criteria("Yamada, Jiro；山田太郎;")).Select(p => p.Ref.PullRequestId));

        // カンマは区切りにしない（表示名に入ることがあるため）
        Assert.Equal(["Yamada, Jiro", "佐藤"], PrSearch.SplitAuthors(" Yamada, Jiro ;; 佐藤 ; yamada, jiro"));
    }

    [Fact]
    public void 複数選択欄の入力は区切り文字で分け_空と重複を除く()
    {
        Assert.Equal(["NEX", "_Doc", "_Test"], DeliverableOrganizer.Views.MultiSelectBox.Split("NEX, _Doc、;_Test, nex", ",、;"));
        Assert.Empty(DeliverableOrganizer.Views.MultiSelectBox.Split(null, ","));
    }

    [Fact]
    public void 期間は開始日の_0_時から終了日の終わりまでで_基準日で比べる()
    {
        var from = new DateTime(2026, 11, 1);
        var to = new DateTime(2026, 11, 30);
        var (min, max) = PrSearch.ToTimeRange(from, to);
        PrSummary[] items =
        [
            Summary(1, "A", (min!.Value.AddSeconds(-1)).ToString("o")),         // 開始日の前
            Summary(2, "A", min.Value.ToString("o")),                           // 開始日の 0:00
            Summary(3, "A", (max!.Value.AddSeconds(-1)).ToString("o")),         // 終了日の 23:59:59
            Summary(4, "A", max.Value.ToString("o")),                           // 終了日の翌日 0:00
            Summary(5, "A", "2026-10-01T00:00:00+09:00", closed: min.Value.AddHours(12).ToString("o")),
        ];

        Assert.Equal([3, 2], PrSearch.Filter(items, Criteria(from: from, to: to)).Select(p => p.Ref.PullRequestId));

        // 完了日で比べると、完了日がない PR は外れる
        Assert.Equal([5], PrSearch.Filter(items, Criteria(from: from, to: to, timeBase: PrTimeBase.Closed)).Select(p => p.Ref.PullRequestId));
    }

    [Fact]
    public async Task 検索はプロジェクトの_PR_を状態と期間で問い合わせ_URL_を組み立てる()
    {
        var (client, handler) = Create(_ => Json("""
            {"value":[
              {"pullRequestId":12,"title":"Fix","status":"completed",
               "createdBy":{"displayName":"山田 太郎","uniqueName":"taro@example.com"},
               "creationDate":"2026-11-05T01:00:00Z","closedDate":"2026-11-06T01:00:00Z",
               "sourceRefName":"refs/heads/feature/x","targetRefName":"refs/heads/main",
               "repository":{"name":"My Repo","project":{"name":"My Proj"}}},
              {"pullRequestId":13,"title":"Open","status":"active",
               "createdBy":{"displayName":"佐藤"},
               "creationDate":"2026-11-07T01:00:00Z","closedDate":"0001-01-01T00:00:00",
               "sourceRefName":"refs/heads/feature/y","targetRefName":"refs/heads/main",
               "repository":{"name":"Repo2","project":{"name":"My Proj"}}}
            ]}
            """));

        var result = await PrSearch.SearchAsync(client, new PrSearchCriteria(
            "https://dev.azure.com/Org/", "My Proj", "", new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), PrTimeBase.Created,
            [PrStatusFilter.Completed, PrStatusFilter.Active, PrStatusFilter.Abandoned]));

        var request = Assert.Single(handler.Requests).RequestUri!;
        Assert.StartsWith("https://dev.azure.com/Org/My%20Proj/_apis/git/pullrequests?", request.AbsoluteUri);
        Assert.Contains("searchCriteria.status=all", request.Query);
        Assert.Contains("searchCriteria.queryTimeRangeType=created", request.Query);
        Assert.Contains("searchCriteria.minTime=", request.Query);
        Assert.Contains("searchCriteria.maxTime=", request.Query);
        Assert.Contains("api-version=7.1", request.Query);

        Assert.False(result.Truncated);
        Assert.Equal([13, 12], result.Items.Select(p => p.Ref.PullRequestId));
        var pr = result.Items[1];
        Assert.Equal("山田 太郎", pr.CreatedBy);
        Assert.Equal("feature/x", pr.SourceBranch);
        Assert.Equal("main", pr.TargetBranch);
        Assert.NotNull(pr.ClosedDate);
        Assert.Null(result.Items[0].ClosedDate);

        // 出力に使う URL は PR の URL として解析でき、同じ PR を指す
        var parsed = PrUrlParser.TryParse(pr.Ref.SourceUrl)!;
        Assert.Equal(("https://dev.azure.com/Org", "My Proj", "My Repo", 12),
            (parsed.BaseUrl, parsed.Project, parsed.Repository, parsed.PullRequestId));
    }

    [Fact]
    public async Task 期間がなければ期間の条件を付けず_ページを分けて取得する()
    {
        int page = 0;
        var (client, handler) = Create(_ =>
        {
            // 1 ページ目は 500 件（上限まで）、2 ページ目は 1 件
            int count = page++ == 0 ? 500 : 1;
            var items = Enumerable.Range(page * 1000, count).Select(id =>
                $$$"""{"pullRequestId":{{{id + 1}}},"creationDate":"2026-11-05T01:00:00Z","createdBy":{"displayName":"A"},"repository":{"name":"R"}}""");
            return Json($$$"""{"value":[{{{string.Join(",", items)}}}]}""");
        });

        var result = await PrSearch.SearchAsync(client, Criteria(statuses: PrStatusFilter.Completed));

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("$skip=0", handler.Requests[0].RequestUri!.Query);
        Assert.Contains("$skip=500", handler.Requests[1].RequestUri!.Query);
        Assert.All(handler.Requests, r =>
        {
            Assert.Contains("searchCriteria.status=completed", r.RequestUri!.Query);
            Assert.DoesNotContain("queryTimeRangeType", r.RequestUri.Query);
        });
        Assert.Equal(501, result.Items.Count);
    }

    [Theory]
    [InlineData(PrTimeBase.Created, new[] { PrStatusFilter.Completed }, new[] { PrStatusFilter.Completed })]
    [InlineData(PrTimeBase.Created, new[] { PrStatusFilter.Abandoned, PrStatusFilter.Completed }, new[] { PrStatusFilter.Completed, PrStatusFilter.Abandoned })]
    [InlineData(PrTimeBase.Created, new[] { PrStatusFilter.Completed, PrStatusFilter.Active, PrStatusFilter.Abandoned }, new[] { PrStatusFilter.All })]
    [InlineData(PrTimeBase.Closed, new[] { PrStatusFilter.Active, PrStatusFilter.Abandoned }, new[] { PrStatusFilter.Abandoned })]
    [InlineData(PrTimeBase.Closed, new[] { PrStatusFilter.Completed, PrStatusFilter.Active, PrStatusFilter.Abandoned }, new[] { PrStatusFilter.All })]
    public void 選んだ状態を_API_に渡す状態にする(PrTimeBase timeBase, PrStatusFilter[] selected, PrStatusFilter[] expected)
    {
        Assert.Equal(expected, PrSearch.ToQueryStatuses(selected, timeBase));
    }

    [Fact]
    public async Task 状態を複数選ぶと状態ごとに検索してまとめる()
    {
        var (client, handler) = Create(r =>
        {
            bool abandoned = r.RequestUri!.Query.Contains("status=abandoned");
            int id = abandoned ? 2 : 1;
            string status = abandoned ? "abandoned" : "completed";
            return Json($$$"""{"value":[{"pullRequestId":{{{id}}},"status":"{{{status}}}","creationDate":"2026-11-0{{{id}}}T01:00:00Z","createdBy":{"displayName":"A"},"repository":{"name":"R"}}]}""");
        });

        var result = await PrSearch.SearchAsync(client, Criteria(statuses: [PrStatusFilter.Completed, PrStatusFilter.Abandoned]));

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("searchCriteria.status=completed", handler.Requests[0].RequestUri!.Query);
        Assert.Contains("searchCriteria.status=abandoned", handler.Requests[1].RequestUri!.Query);
        Assert.Equal([2, 1], result.Items.Select(p => p.Ref.PullRequestId));
    }

    [Fact]
    public async Task プロジェクトが見つからなければ_404_で知らせる()
    {
        var (client, _) = Create(_ => Json("{}", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<AzureDevOpsException>(() => PrSearch.SearchAsync(client, Criteria()));

        Assert.Contains("プロジェクトまたはリポジトリが見つかりません", ex.Message);
    }

    [Fact]
    public async Task リポジトリを指定するとリポジトリごとに検索し_同じ_PR_は_1_件にまとめる()
    {
        var (client, handler) = Create(r =>
        {
            string repo = r.RequestUri!.AbsolutePath.Contains("/repositories/NEX/", StringComparison.OrdinalIgnoreCase) ? "NEX" : "_Doc";
            return Json($$$"""
                {"value":[{"pullRequestId":{{{(repo == "NEX" ? 1 : 2)}}},"creationDate":"2026-11-05T01:00:00Z",
                  "createdBy":{"displayName":"A"},"repository":{"name":"{{{repo}}}","project":{"name":"SDD_Projects"} } }]}
                """);
        });

        var result = await PrSearch.SearchAsync(client, Criteria() with
        {
            Project = "SDD_Projects",
            Repositories = ["NEX", "_Doc", "nex"],
        });

        Assert.Equal(3, handler.Requests.Count);
        Assert.StartsWith("https://dev.azure.com/Org/SDD_Projects/_apis/git/repositories/NEX/pullrequests?", handler.Requests[0].RequestUri!.AbsoluteUri);
        Assert.StartsWith("https://dev.azure.com/Org/SDD_Projects/_apis/git/repositories/_Doc/pullrequests?", handler.Requests[1].RequestUri!.AbsoluteUri);
        Assert.Equal(["NEX", "_Doc"], result.Items.Select(p => p.Ref.Repository).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void リポジトリはカンマか読点で区切り_空と重複は除く()
    {
        var search = new PrSearchViewModel { Repository = " NEX, CommonFramework、_Doc,, nex ,_Test" };

        Assert.Equal(["NEX", "CommonFramework", "_Doc", "_Test"], search.GetRepositories());
        Assert.Equal(["NEX", "CommonFramework", "_Doc", "_Test"], search.ToCriteria().Repositories);
    }

    [Fact]
    public async Task リポジトリ一覧は無効なものを除き名前順に並べる()
    {
        var (client, handler) = Create(_ => Json("""
            {"value":[{"name":"NEX"},{"name":"_Test"},{"name":"Old","isDisabled":true},{"name":"CommonFramework"}]}
            """));

        var repositories = await PrSearch.GetRepositoryCandidatesAsync(client, "https://dev.azure.com/Sysmac", "SDD_Projects");

        Assert.Equal(["CommonFramework", "NEX", "_Test"], repositories.Order(StringComparer.Ordinal));
        Assert.StartsWith("https://dev.azure.com/Sysmac/SDD_Projects/_apis/git/repositories?", Assert.Single(handler.Requests).RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task プロジェクト一覧は継続トークンで続きを取り名前順に並べる()
    {
        var (client, handler) = Create(r =>
        {
            if (!r.RequestUri!.Query.Contains("continuationToken="))
            {
                var first = Json("""{"value":[{"name":"Zeta"},{"name":"alpha"}]}""");
                first.Headers.Add("x-ms-continuationtoken", "next");
                return first;
            }

            return Json("""{"value":[{"name":"Beta"}]}""");
        });

        var projects = await client.GetProjectsAsync("https://dev.azure.com/Org", CancellationToken.None);

        Assert.Equal(["alpha", "Beta", "Zeta"], projects);
        Assert.Equal(2, handler.Requests.Count);
        Assert.StartsWith("https://dev.azure.com/Org/_apis/projects?", handler.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public void 検索モードではチェックした_PR_だけが出力対象になり件数に反映される()
    {
        var tab = new PrInputViewModel { UrlText = "https://dev.azure.com/Org/P/_git/R/pullrequest/1" };
        var a = new PrItemViewModel { Url = "https://dev.azure.com/Org/P/_git/R/pullrequest/10", IsChecked = true };
        var b = new PrItemViewModel { Url = "https://dev.azure.com/Org/P/_git/R/pullrequest/11", IsChecked = true };
        tab.Search.SetResults([a, b]);
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        tab.IsSearchMode = true;
        Assert.Equal([a.Url, b.Url], tab.GetUrls());
        Assert.Equal("PR 一覧 (2)", tab.Header);

        b.IsChecked = false;
        Assert.Equal([a.Url], tab.GetUrls());
        Assert.Contains(nameof(PrInputViewModel.Header), changed);

        tab.Search.UncheckAllCommand.Execute(null);
        Assert.Equal(0, tab.Count);

        // URL モードに戻すと入力欄の URL を使う
        tab.IsUrlMode = true;
        Assert.Equal(["https://dev.azure.com/Org/P/_git/R/pullrequest/1"], tab.GetUrls());
    }

    [Fact]
    public void 使った値は履歴の先頭に足し_重複は前に寄せて上限まで覚える()
    {
        var history = PrSearch.AddToHistory(["A", "B", "C"], ["c", " D ", ""]);
        Assert.Equal(["c", "D", "A", "B"], history);

        var many = PrSearch.AddToHistory(Enumerable.Range(0, 30).Select(i => $"old{i}"), ["new"]);
        Assert.Equal(PrSearch.HistoryLimit, many.Count);
        Assert.Equal("new", many[0]);
    }

    [Fact]
    public void 前回使った値を候補の先頭にする()
    {
        Assert.Equal(["NEX", "Gone", "_Doc", "CommonFramework"],
            PrSearch.RecentFirst(["_Doc", "nex", "CommonFramework"], ["NEX", "Gone"]));
        Assert.Equal(["_Doc"], PrSearch.RecentFirst(["_Doc"], null));
    }

    [Fact]
    public void リポジトリの履歴は組織とプロジェクトごとに分ける()
    {
        Assert.Equal("https://dev.azure.com/sysmac/sdd_projects",
            PrSearch.RepositoryHistoryKey("https://dev.azure.com/Sysmac/SDD_Projects/_git/NEX/pullrequests?", " SDD_Projects "));
        Assert.Equal(PrSearch.RepositoryHistoryKey("Sysmac", "SDD_Projects"), PrSearch.RepositoryHistoryKey("sysmac", "sdd_projects"));
        Assert.NotEqual(PrSearch.RepositoryHistoryKey("Sysmac", "SDD_Projects"), PrSearch.RepositoryHistoryKey("Sysmac", "Other"));
    }

    [Fact]
    public void 複数選択の一覧は前回使った値_入力済み_候補の順に並べる()
    {
        var options = DeliverableOrganizer.Views.MultiSelectBox.BuildOptions(
            selected: ["_Doc", "Typed"],
            candidates: ["CommonFramework", "_doc", "NEX", "_Test"],
            recent: ["NEX", "_Doc"]);

        Assert.Equal(["NEX", "_Doc", "Typed", "CommonFramework", "_Test"], options.Select(o => o.Name));
        Assert.Equal([true, true, false, false, false], options.Select(o => o.IsRecent));
        Assert.Equal([false, true, true, false, false], options.Select(o => o.IsChecked));
    }
}
