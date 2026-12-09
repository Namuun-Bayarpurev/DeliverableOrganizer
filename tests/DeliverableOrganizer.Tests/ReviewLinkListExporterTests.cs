using ClosedXML.Excel;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Tests;

public sealed class ReviewLinkListExporterTests : IDisposable
{
    private const string Base = "https://dev.azure.com/Sysmac/SDD_Projects/_git";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DeliverableOrganizerTests", Guid.NewGuid().ToString("N"));

    public ReviewLinkListExporterTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static ReviewLink Link(string repository, int id, string title = "タイトル") =>
        new(id, title, repository, $"{Base}/{repository}/pullrequest/{id}");

    [Theory]
    [InlineData("CommonFramework", "GI:")]
    [InlineData("NEX", "GI:")]
    [InlineData("HMI_IDE-SI", "GI:")]
    [InlineData("CommonFramework_Doc", "FS:")]
    [InlineData("NEX_Doc", "FS:")]
    [InlineData("nex_doc", "FS:")]
    [InlineData("CommonFramework_Test", "UTFT:")]
    [InlineData("NEX_Test", "UTFT:")]
    [InlineData("NEX_TestTool", "GI:")]
    public void リポジトリ名で見出しを決める(string repository, string expected) =>
        Assert.Equal(expected, ReviewLinkListExporter.HeadingOf(repository));

    [Fact]
    public void GI_FS_UTFTの順にまとめPR番号の小さい順に並べる()
    {
        var groups = ReviewLinkListExporter.Group(
        [
            Link("NEX_Test", 7009),
            Link("HMI_IDE-SI", 6964),
            Link("NEX", 6963),
            Link("NEX", 6963), // 同じ PR は 1 回だけ
            Link("CommonFramework_Doc", 8952),
        ]);

        Assert.Equal(["GI:", "FS:", "UTFT:"], groups.Select(g => g.Heading));
        Assert.Equal([6963, 6964], groups[0].Links.Select(l => l.PullRequestId));
        Assert.Equal([8952], groups[1].Links.Select(l => l.PullRequestId));
        Assert.Equal([7009], groups[2].Links.Select(l => l.PullRequestId));
    }

    [Fact]
    public void PRがないグループは出さない()
    {
        var groups = ReviewLinkListExporter.Group([Link("NEX_Test", 1)]);

        Assert.Equal(["UTFT:"], groups.Select(g => g.Heading));
    }

    [Fact]
    public void 参照のリンク集と同じ形で書き出す()
    {
        string path = Path.Combine(_root, ReviewLinkListExporter.DefaultFileName);

        ReviewLinkListExporter.Save(path,
        [
            Link("NEX_Test", 7009, "IOネットワーク初期化改善のUT、FT結果"),
            Link("NEX", 6963, "プロジェクトオープン性能改善のIOネットワーク構成対応"),
            Link("HMI_IDE-SI", 6964, "プロジェクトオープン性能改善のHMI PreLoad 処理改善対応"),
            Link("CommonFramework_Doc", 8952, "docs: #57397 Feature機能仕様書にV1.70のv3フォーマットでのmanifestの扱いを追加する"),
        ]);

        using var workbook = new XLWorkbook(path);
        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal("レビュー議事録のリンク集", sheet.Name);

        // 2 行目から: 見出し（A 列・太字）→ リンク（B 列）→ 空行
        AssertHeading(sheet.Cell("A2"), "GI:");
        AssertLink(sheet.Cell("B3"), "Pull Request 6963: プロジェクトオープン性能改善のIOネットワーク構成対応", $"{Base}/NEX/pullrequest/6963");
        AssertLink(sheet.Cell("B4"), "Pull Request 6964: プロジェクトオープン性能改善のHMI PreLoad 処理改善対応", $"{Base}/HMI_IDE-SI/pullrequest/6964");
        Assert.True(sheet.Row(5).IsEmpty());
        AssertHeading(sheet.Cell("A6"), "FS:");
        AssertLink(sheet.Cell("B7"), "Pull Request 8952: docs: #57397 Feature機能仕様書にV1.70のv3フォーマットでのmanifestの扱いを追加する", $"{Base}/CommonFramework_Doc/pullrequest/8952");
        Assert.True(sheet.Row(8).IsEmpty());
        AssertHeading(sheet.Cell("A9"), "UTFT:");
        AssertLink(sheet.Cell("B10"), "Pull Request 7009: IOネットワーク初期化改善のUT、FT結果", $"{Base}/NEX_Test/pullrequest/7009");
        Assert.True(sheet.Row(1).IsEmpty());
        Assert.Equal(10, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("游ゴシック", sheet.Cell("B3").Style.Font.FontName);
    }

    [Fact]
    public void 既にあるファイルは上書きする()
    {
        string path = Path.Combine(_root, "a.xlsx");
        ReviewLinkListExporter.Save(path, [Link("NEX", 1), Link("NEX", 2)]);

        ReviewLinkListExporter.Save(path, [Link("NEX_Doc", 3)]);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        AssertHeading(sheet.Cell("A2"), "FS:");
        Assert.Equal(3, sheet.LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void 開いているファイルにはIOExceptionを返す()
    {
        string path = Path.Combine(_root, "locked.xlsx");
        ReviewLinkListExporter.Save(path, [Link("NEX", 1)]);
        using var lockStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.ThrowsAny<IOException>(() => ReviewLinkListExporter.Save(path, [Link("NEX", 2)]));
    }

    private static void AssertHeading(IXLCell cell, string text)
    {
        Assert.Equal(text, cell.GetString());
        Assert.True(cell.Style.Font.Bold);
    }

    private static void AssertLink(IXLCell cell, string text, string url)
    {
        Assert.Equal(text, cell.GetString());
        Assert.True(cell.HasHyperlink);
        Assert.Equal(url, cell.GetHyperlink().ExternalAddress.AbsoluteUri);
        Assert.Equal(XLFontUnderlineValues.Single, cell.Style.Font.Underline);
    }

    // ---- 画面（MainViewModel） ----

    private sealed class SaveDialogs(string? savePath) : IDialogService
    {
        public List<string> Errors { get; } = [];

        public string? LastInitialFolder { get; private set; }

        public string? PickFolder(string title, string? initialFolder) => null;

        public string? PickFile(string title, string filter) => null;

        public bool ShowPreview(PreviewViewModel viewModel) => false;

        public void ShowError(string message) => Errors.Add(message);

        public void OpenInExplorer(string folder) { }

        public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder)
        {
            LastInitialFolder = initialFolder;
            return savePath;
        }
    }

    private sealed class NoPat : IPatStore
    {
        public string? Load() => null;

        public void Save(string pat) { }

        public void Delete() { }
    }

    private static MainViewModel CreateWithResults(IDialogService dialogs, params (string Repository, int Id, bool Checked)[] rows)
    {
        var vm = new MainViewModel(dialogs, new NoPat()) { OutputFolder = @"C:\out" };
        var tab = vm.SelectedTab;
        tab.IsSearchMode = true;
        tab.Search.SetResults(rows.Select(r => new PrItemViewModel
        {
            PullRequestId = r.Id,
            Title = $"PR{r.Id}",
            Repository = r.Repository,
            Url = $"{Base}/{r.Repository}/pullrequest/{r.Id}",
            IsChecked = r.Checked,
        }));
        return vm;
    }

    [Fact]
    public void チェックしたPRだけを出力する()
    {
        string path = Path.Combine(_root, "out.xlsx");
        var dialogs = new SaveDialogs(path);
        var vm = CreateWithResults(dialogs, ("NEX", 2, true), ("NEX", 1, false), ("NEX_Test", 3, true));

        Assert.True(vm.ExportReviewLinksCommand.CanExecute(null));
        vm.ExportReviewLinksCommand.Execute(null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("Pull Request 2: PR2", sheet.Cell("B3").GetString());
        AssertHeading(sheet.Cell("A5"), "UTFT:");
        Assert.Equal("Pull Request 3: PR3", sheet.Cell("B6").GetString());
        Assert.Equal(@"C:\out", dialogs.LastInitialFolder);
        Assert.Contains(vm.Logs, l => l.Message.Contains("GI 1 件、UTFT 1 件"));
    }

    [Fact]
    public void チェックがない_またはURLモードなら出力できない()
    {
        var vm = CreateWithResults(new SaveDialogs(null), ("NEX", 1, false));
        Assert.False(vm.ExportReviewLinksCommand.CanExecute(null));

        vm.SelectedTab.Search.Results[0].IsChecked = true;
        Assert.True(vm.ExportReviewLinksCommand.CanExecute(null));

        vm.SelectedTab.IsSearchMode = false;
        Assert.False(vm.ExportReviewLinksCommand.CanExecute(null));
    }

    [Fact]
    public void 保存をキャンセルしたら何も書かない()
    {
        var vm = CreateWithResults(new SaveDialogs(null), ("NEX", 1, true));

        vm.ExportReviewLinksCommand.Execute(null);

        Assert.Empty(Directory.EnumerateFiles(_root));
        Assert.DoesNotContain(vm.Logs, l => l.Message.Contains("リンク集"));
    }

    [Fact]
    public void 保存できなければエラーを表示する()
    {
        string path = Path.Combine(_root, "locked.xlsx");
        File.WriteAllText(path, "");
        using var lockStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var dialogs = new SaveDialogs(path);
        var vm = CreateWithResults(dialogs, ("NEX", 1, true));

        vm.ExportReviewLinksCommand.Execute(null);

        Assert.Contains("閉じてからやり直してください", Assert.Single(dialogs.Errors));
    }
}
