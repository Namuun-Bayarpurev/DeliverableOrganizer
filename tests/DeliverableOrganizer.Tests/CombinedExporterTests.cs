using System.Text;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.Tests;

public sealed class CombinedExporterTests : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _out = Path.Combine(Path.GetTempPath(), "DeliverableOrganizerTests", Guid.NewGuid().ToString("N"));
    private readonly List<(LogLevel Level, string Message)> _logs = [];

    public void Dispose()
    {
        if (Directory.Exists(_out))
        {
            Directory.Delete(_out, recursive: true);
        }
    }

    /// <summary>"{sha}:{path}" の内容を返す偽の取得元。</summary>
    private sealed class FakeSource : IContentSource
    {
        public Task<byte[]> GetAsync(PrRef pr, string commitSha, string path, CancellationToken ct) =>
            Task.FromResult(Encoding.UTF8.GetBytes($"{commitSha}:{path}"));
    }

    private CombinedExporter Create() => new(new FakeSource(), (l, m) => { lock (_logs) _logs.Add((l, m)); });

    /// <param name="closedDay">完了日（Day1 からの日数）。null なら未完了。</param>
    /// <param name="lastCommitDay">最後のコミット日時（Day1 からの日数）。</param>
    private static PrData Pr(string repository, int id, int? closedDay, params FileChange[] changes) => Pr(repository, id, closedDay, 0, changes);

    private static PrData Pr(string repository, int id, int? closedDay, int lastCommitDay, params FileChange[] changes) => new()
    {
        Ref = PrUrlParser.TryParse($"https://dev.azure.com/Org/Proj/_git/{repository}/pullrequest/{id}")!,
        BaseSha = $"base{id}",
        HeadSha = $"head{id}",
        ClosedDate = closedDay is { } d ? Day1.AddDays(d) : null,
        Changes = changes,
        Commits = [new CommitInfo($"c{id}", "山田", Day1.AddDays(lastCommitDay), "msg")],
    };

    private static FileChange Edit(string path) => new(path, null, ChangeType.Edit);

    private static FileChange Add(string path) => new(path, null, ChangeType.Add);

    private static FileChange Delete(string path) => new(path, null, ChangeType.Delete);

    private ExportOptions Options(ExistingFolderMode mode = ExistingFolderMode.Recreate, string[]? specPatterns = null) =>
        new() { OutputFolder = _out, ExistingFolder = mode, SpecPatterns = specPatterns ?? [] };

    private string? Read(params string[] relative)
    {
        string path = Path.Combine([_out, .. relative]);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    [Fact]
    public void 完了日の順_未完了は最後のコミット日時の順で後ろに並べる()
    {
        var order = CombinedExporter.Order(
        [
            Pr("NEX", 1, closedDay: null, lastCommitDay: 9),
            Pr("NEX", 2, closedDay: 5),
            Pr("NEX", 3, closedDay: null, lastCommitDay: 1),
            Pr("NEX", 4, closedDay: 2),
        ]);

        Assert.Equal([4, 2, 3, 1], order.Select(p => p.Ref.PullRequestId));
    }

    [Fact]
    public async Task コードはbeforeに最初のPRの修正前_afterに最後のPRの修正後をまとめる()
    {
        // PR 20 が先に完了、PR 10 が後に完了（番号ではなく完了日で決める）
        var prs = new[]
        {
            Pr("NEX", 10, closedDay: 3, Edit("/src/a.cs"), Edit("/src/b.cs")),
            Pr("NEX", 20, closedDay: 1, Edit("/src/a.cs"), Add("/src/new.cs")),
            Pr("CommonFramework", 30, closedDay: 2, Edit("/src/a.cs")),
        };

        var result = await Create().ExportAsync(Category.Source, prs, Options(), CancellationToken.None);

        Assert.Equal("base20:/src/a.cs", Read("コード", "before", "NEX", "src", "a.cs"));
        Assert.Equal("head10:/src/a.cs", Read("コード", "after", "NEX", "src", "a.cs"));
        Assert.Equal("base10:/src/b.cs", Read("コード", "before", "NEX", "src", "b.cs"));
        Assert.Equal("head10:/src/b.cs", Read("コード", "after", "NEX", "src", "b.cs"));
        Assert.Null(Read("コード", "before", "NEX", "src", "new.cs"));
        Assert.Equal("head20:/src/new.cs", Read("コード", "after", "NEX", "src", "new.cs"));

        // 別のリポジトリの同じパスは別のファイル
        Assert.Equal("base30:/src/a.cs", Read("コード", "before", "CommonFramework", "src", "a.cs"));
        Assert.Equal("head30:/src/a.cs", Read("コード", "after", "CommonFramework", "src", "a.cs"));

        Assert.Equal(7, result.Files);
        Assert.DoesNotContain(_logs, l => l.Level == LogLevel.Warning);
        Assert.False(Directory.Exists(Path.Combine(_out, "コード", "Pull Request 10")));
        Assert.False(File.Exists(Path.Combine(_out, "コード", PrInfoWriter.FileName)));
    }

    [Fact]
    public async Task 先のPRで追加したファイルは後のPRで修正してもbeforeに出さない()
    {
        var prs = new[]
        {
            Pr("NEX", 1, closedDay: 1, Add("/src/new.cs")),
            Pr("NEX", 2, closedDay: 2, Edit("/src/new.cs")),
        };

        await Create().ExportAsync(Category.Source, prs, Options(), CancellationToken.None);

        Assert.Null(Read("コード", "before", "NEX", "src", "new.cs"));
        Assert.Equal("head2:/src/new.cs", Read("コード", "after", "NEX", "src", "new.cs"));
    }

    [Fact]
    public async Task 最後のPRで削除_名前変更したファイルはafterに出さない()
    {
        var prs = new[]
        {
            Pr("NEX", 1, closedDay: 1, Edit("/src/del.cs"), Edit("/src/old.cs")),
            Pr("NEX", 2, closedDay: 2, Delete("/src/del.cs"), new FileChange("/src/renamed.cs", "/src/old.cs", ChangeType.Rename)),
        };

        await Create().ExportAsync(Category.Source, prs, Options(), CancellationToken.None);

        Assert.Equal("base1:/src/del.cs", Read("コード", "before", "NEX", "src", "del.cs"));
        Assert.Null(Read("コード", "after", "NEX", "src", "del.cs"));
        Assert.Equal("base1:/src/old.cs", Read("コード", "before", "NEX", "src", "old.cs"));
        Assert.Null(Read("コード", "after", "NEX", "src", "old.cs"));
        Assert.Null(Read("コード", "before", "NEX", "src", "renamed.cs"));
        Assert.Equal("head2:/src/renamed.cs", Read("コード", "after", "NEX", "src", "renamed.cs"));
    }

    [Fact]
    public async Task 仕様書は最後に修正したPRの版をリポジトリのフォルダを作らず仕様書の直下にまとめる()
    {
        // PR A が仕様書 1 を修正、その後 PR B も仕様書 1 を修正 → PR B の仕様書 1
        var prs = new[]
        {
            Pr("NEX_Doc", 200, closedDay: 2, Edit("/docs/仕様書1.xlsx")),
            Pr("NEX_Doc", 100, closedDay: 1, Edit("/docs/仕様書1.xlsx"), Edit("/docs/仕様書2.xlsx"), Edit("/docs/memo.txt")),
        };

        await Create().ExportAsync(Category.Spec, prs, Options(specPatterns: ["*.xlsx"]), CancellationToken.None);

        Assert.Equal("head200:/docs/仕様書1.xlsx", Read("仕様書", "docs", "仕様書1.xlsx"));
        Assert.Equal("head100:/docs/仕様書2.xlsx", Read("仕様書", "docs", "仕様書2.xlsx"));
        Assert.Null(Read("仕様書", "docs", "memo.txt"));
        Assert.False(Directory.Exists(Path.Combine(_out, "仕様書", "NEX_Doc")));
    }

    [Fact]
    public async Task 仕様書は先頭のContentsフォルダを外し_複数のリポジトリを同じ階層に出す()
    {
        var prs = new[]
        {
            Pr("CommonFramework_Doc", 1, closedDay: 1, Edit("/Contents/Project/DS-120271_FS(Project).md"), Edit("/README.md")),
            Pr("NEX_Doc", 2, closedDay: 2, Edit("/contents/Build/P-251111.md"), Edit("/Docs/Contents/a.md")),
        };

        await Create().ExportAsync(Category.Spec, prs, Options(), CancellationToken.None);

        Assert.Equal("head1:/Contents/Project/DS-120271_FS(Project).md", Read("仕様書", "Project", "DS-120271_FS(Project).md"));
        Assert.Equal("head1:/README.md", Read("仕様書", "README.md"));
        Assert.Equal("head2:/contents/Build/P-251111.md", Read("仕様書", "Build", "P-251111.md"));

        // 先頭以外の Contents は外さない
        Assert.Equal("head2:/Docs/Contents/a.md", Read("仕様書", "Docs", "Contents", "a.md"));
        Assert.DoesNotContain(_logs, l => l.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task 仕様書で別のリポジトリの同じパスは警告を出す()
    {
        var prs = new[]
        {
            Pr("CommonFramework_Doc", 1, closedDay: 1, Edit("/Contents/a.md")),
            Pr("NEX_Doc", 2, closedDay: 2, Edit("/Contents/a.md")),
        };

        await Create().ExportAsync(Category.Spec, prs, Options(), CancellationToken.None);

        Assert.Contains(_logs, l => l.Level == LogLevel.Warning && l.Message.Contains("CommonFramework_Doc") && l.Message.Contains("NEX_Doc"));
    }

    [Fact]
    public async Task 仕様書の削除して再作成は出力するフォルダ_ファイルだけを消し_PRフォルダは残す()
    {
        string stale = Path.Combine(_out, "仕様書", "Project", "stale.md");
        string staleFile = Path.Combine(_out, "仕様書", "top.md");
        string prFolder = Path.Combine(_out, "仕様書", "Pull Request 5");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "old");
        File.WriteAllText(staleFile, "old");
        Directory.CreateDirectory(prFolder);

        await Create().ExportAsync(Category.Spec, [Pr("NEX_Doc", 1, 1, Edit("/Contents/Project/a.md"), Edit("/Contents/top.md"))], Options(), CancellationToken.None);

        Assert.False(File.Exists(stale));
        Assert.Equal("head1:/Contents/top.md", Read("仕様書", "top.md"));
        Assert.True(Directory.Exists(prFolder));
        Assert.Equal("head1:/Contents/Project/a.md", Read("仕様書", "Project", "a.md"));
    }

    [Fact]
    public async Task 既存フォルダは削除して再作成_PRフォルダは残す()
    {
        string old = Path.Combine(_out, "コード", "after", "NEX", "old.cs");
        string prFolder = Path.Combine(_out, "コード", "Pull Request 5");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "old");
        Directory.CreateDirectory(prFolder);

        await Create().ExportAsync(Category.Source, [Pr("NEX", 1, 1, Edit("/a.cs"))], Options(), CancellationToken.None);

        Assert.False(File.Exists(old));
        Assert.True(Directory.Exists(prFolder));
        Assert.Equal("head1:/a.cs", Read("コード", "after", "NEX", "a.cs"));
    }

    [Fact]
    public async Task 既存フォルダがありスキップならなにもしない()
    {
        Directory.CreateDirectory(Path.Combine(_out, "仕様書", "Project"));

        var result = await Create().ExportAsync(Category.Spec, [Pr("NEX_Doc", 1, 1, Edit("/Contents/Project/a.xlsx"))], Options(ExistingFolderMode.Skip), CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Null(Read("仕様書", "Project", "a.xlsx"));
    }
}
