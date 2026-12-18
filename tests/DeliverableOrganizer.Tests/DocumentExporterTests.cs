using System.Text;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.Tests;

public sealed class DocumentExporterTests : IDisposable
{
    private static readonly PrRef Pr = PrUrlParser.TryParse("https://dev.azure.com/Org/Proj/_git/Repo/pullrequest/42")!;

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

    private DocumentExporter Create() => new(new FakeSource(), (l, m) => { lock (_logs) _logs.Add((l, m)); });

    private static PrData Data(params FileChange[] changes) => new()
    {
        Ref = Pr,
        Title = "タイトル",
        BaseSha = "base",
        HeadSha = "head",
        Changes = changes,
    };

    private static readonly PrData MixedChanges = Data(
        new FileChange("/docs/仕様書.xlsx", null, ChangeType.Edit),
        new FileChange("/docs/テスト仕様書/結合.xlsx", null, ChangeType.Add),
        new FileChange("/docs/new.docx", "/docs/old.docx", ChangeType.Rename),
        new FileChange("/docs/gone.xlsx", null, ChangeType.Delete),
        new FileChange("/src/a.cs", null, ChangeType.Edit));

    /// <summary>PR フォルダ配下に出力されたファイル（PR フォルダからの相対パス）。</summary>
    private string[] Files(string category) =>
        Directory.EnumerateFiles(Path.Combine(_out, category, "Pull Request 42"), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Path.Combine(_out, category, "Pull Request 42"), f))
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public async Task 仕様書は修正後の版をbeforeafterなしでPRフォルダ直下に出し_削除ファイルは出さない()
    {
        var result = await Create().ExportAsync(MixedChanges, Category.Spec, new ExportOptions { OutputFolder = _out }, CancellationToken.None);

        Assert.Equal(4, result.Files);
        Assert.Equal(Path.Combine(_out, "仕様書", "Pull Request 42"), result.Folder);
        Assert.Equal(
            ["_PR情報.txt", @"docs\new.docx", @"docs\テスト仕様書\結合.xlsx", @"docs\仕様書.xlsx", @"src\a.cs"],
            Files("仕様書"));

        // 修正後（HEAD）の内容。名前変更は新しいパスで出す
        Assert.Equal("head:/docs/new.docx", File.ReadAllText(Path.Combine(result.Folder, "docs", "new.docx")));
    }

    [Fact]
    public async Task テストはデバッグフォルダにテスト用の対象パターンで絞り込んで出す()
    {
        var options = new ExportOptions
        {
            OutputFolder = _out,
            SpecPatterns = ["*.docx"],
            TestPatterns = ["/テスト仕様書/"],
        };

        var result = await Create().ExportAsync(MixedChanges, Category.Test, options, CancellationToken.None);

        Assert.Equal(1, result.Files);
        Assert.Equal(["_PR情報.txt", @"docs\テスト仕様書\結合.xlsx"], Files("デバッグ"));
        Assert.False(Directory.Exists(Path.Combine(_out, "仕様書")));
    }

    [Fact]
    public async Task 仕様書は先頭のContentsフォルダを外し_テストは外さない()
    {
        var pr = Data(
            new FileChange("/Contents/MVE/FS(Multi View Explorer).docx", null, ChangeType.Edit),
            new FileChange("/Contents/ToolOption/.attachments/DS-130163/image001.png", null, ChangeType.Add));
        var options = new ExportOptions { OutputFolder = _out, WritePrInfo = false };

        var spec = await Create().ExportAsync(pr, Category.Spec, options, CancellationToken.None);
        await Create().ExportAsync(pr, Category.Test, options, CancellationToken.None);

        Assert.Equal([@"MVE\FS(Multi View Explorer).docx", @"ToolOption\.attachments\DS-130163\image001.png"], Files("仕様書"));
        Assert.Equal("head:/Contents/MVE/FS(Multi View Explorer).docx", File.ReadAllText(Path.Combine(spec.Folder, "MVE", "FS(Multi View Explorer).docx")));
        Assert.Equal([@"Contents\MVE\FS(Multi View Explorer).docx", @"Contents\ToolOption\.attachments\DS-130163\image001.png"], Files("デバッグ"));
    }

    [Fact]
    public async Task 仕様書は仕様書用の対象パターンで絞り込む()
    {
        var options = new ExportOptions { OutputFolder = _out, SpecPatterns = ["*.xlsx", "*.docx"], WritePrInfo = false };

        var result = await Create().ExportAsync(MixedChanges, Category.Spec, options, CancellationToken.None);

        Assert.Equal(3, result.Files);
        Assert.Equal([@"docs\new.docx", @"docs\テスト仕様書\結合.xlsx", @"docs\仕様書.xlsx"], Files("仕様書"));
    }

    [Fact]
    public async Task 一致するファイルがなければ警告し_PR情報だけを出す()
    {
        var options = new ExportOptions { OutputFolder = _out, SpecPatterns = ["*.pdf"] };

        var result = await Create().ExportAsync(MixedChanges, Category.Spec, options, CancellationToken.None);

        Assert.Equal(0, result.Files);
        Assert.Equal(["_PR情報.txt"], Files("仕様書"));
        Assert.Contains(_logs, l => l.Level == LogLevel.Warning && l.Message.Contains("*.pdf"));
    }

    [Fact]
    public async Task 既存フォルダの扱いはソースの整理と同じ()
    {
        string stale = Path.Combine(_out, "仕様書", "Pull Request 42", "stale.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "old");

        var skip = await Create().ExportAsync(MixedChanges, Category.Spec, new ExportOptions { OutputFolder = _out, ExistingFolder = ExistingFolderMode.Skip }, CancellationToken.None);
        Assert.True(skip.Skipped);
        Assert.Equal(["stale.txt"], Files("仕様書"));

        await Create().ExportAsync(MixedChanges, Category.Spec, new ExportOptions { OutputFolder = _out, ExistingFolder = ExistingFolderMode.Recreate }, CancellationToken.None);
        Assert.False(File.Exists(stale));
    }

    [Fact]
    public async Task ソースのタブは受け付けない() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Create().ExportAsync(MixedChanges, Category.Source, new ExportOptions { OutputFolder = _out }, CancellationToken.None));
}
