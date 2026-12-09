using System.IO;
using ClosedXML.Excel;

namespace DeliverableOrganizer.Services;

/// <summary>レビュー議事録リンク集の 1 行（PR 1 件）。</summary>
/// <param name="Url">PR の画面の URL（Azure DevOps の「Copy to clipboard」と同じ形）</param>
public sealed record ReviewLink(int PullRequestId, string Title, string Repository, string Url)
{
    /// <summary>セルに書く文字。Azure DevOps の PR 画面の「Copy to clipboard」と同じ「Pull Request {番号}: {タイトル}」。</summary>
    public string Text => $"Pull Request {PullRequestId}: {Title}";
}

/// <summary>PR をレビューの種類ごとにまとめた 1 グループ。</summary>
/// <param name="Heading">見出し（GI: / FS: / UTFT:）</param>
public sealed record ReviewLinkGroup(string Heading, IReadOnlyList<ReviewLink> Links);

/// <summary>
/// 改善⑤ プルリクリンク一覧。チェックした PR を「レビュー議事録リンク集.xlsx」の形で書き出す。
/// A 列に見出し（太字）、B 列に「Pull Request {番号}: {タイトル}」（PR へのハイパーリンク）。グループの間は 1 行空ける。
/// </summary>
public static class ReviewLinkListExporter
{
    /// <summary>保存ダイアログで最初に出すファイル名。</summary>
    public const string DefaultFileName = "レビュー議事録リンク集.xlsx";

    public const string SheetName = "レビュー議事録のリンク集";

    /// <summary>コードのレビュー（_Doc・_Test 以外のリポジトリ）。</summary>
    public const string CodeHeading = "GI:";

    /// <summary>設計（仕様書）のレビュー（リポジトリ名が _Doc で終わる）。</summary>
    public const string DesignHeading = "FS:";

    /// <summary>テストのレビュー（リポジトリ名が _Test で終わる）。</summary>
    public const string TestHeading = "UTFT:";

    private const string DesignRepositorySuffix = "_Doc";
    private const string TestRepositorySuffix = "_Test";

    // 参照した「レビュー議事録リンク集.xlsx」と同じ書式
    private const string FontName = "游ゴシック";
    private const double FontSize = 11;
    private const double RowHeight = 15.75;
    private const int FirstRow = 2;
    private const int HeadingColumn = 1;
    private const int LinkColumn = 2;

    /// <summary>
    /// リポジトリ名でグループに分ける（GI → FS → UTFT の順。PR がないグループは出さない）。
    /// グループの中は PR 番号の小さい順。同じ PR は 1 回だけ。
    /// </summary>
    public static IReadOnlyList<ReviewLinkGroup> Group(IEnumerable<ReviewLink> links)
    {
        var unique = links
            .DistinctBy(l => l.Url, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new[] { CodeHeading, DesignHeading, TestHeading }
            .Select(heading => new ReviewLinkGroup(
                heading,
                unique.Where(l => HeadingOf(l.Repository) == heading).OrderBy(l => l.PullRequestId).ToList()))
            .Where(g => g.Links.Count > 0)
            .ToList();
    }

    /// <summary>リポジトリ名から見出しを決める（_Doc → FS、_Test → UTFT、それ以外 → GI。大文字小文字は区別しない）。</summary>
    public static string HeadingOf(string repository) =>
        repository.EndsWith(DesignRepositorySuffix, StringComparison.OrdinalIgnoreCase) ? DesignHeading
        : repository.EndsWith(TestRepositorySuffix, StringComparison.OrdinalIgnoreCase) ? TestHeading
        : CodeHeading;

    /// <summary>Excel ファイルに書き出す。既にあれば上書きする。</summary>
    /// <exception cref="IOException">書き込めない（Excel で開いている、など）。</exception>
    /// <exception cref="UnauthorizedAccessException">書き込む権限がない。</exception>
    public static void Save(string path, IEnumerable<ReviewLink> links)
    {
        using var workbook = new XLWorkbook();
        workbook.Style.Font.FontName = FontName;
        workbook.Style.Font.FontSize = FontSize;
        var sheet = workbook.AddWorksheet(SheetName);
        sheet.RowHeight = RowHeight;

        int row = FirstRow;
        foreach (var group in Group(links))
        {
            sheet.Cell(row, HeadingColumn).SetValue(group.Heading).Style.Font.SetBold();
            row++;
            foreach (var link in group.Links)
            {
                var cell = sheet.Cell(row, LinkColumn);
                cell.SetValue(link.Text);
                if (Uri.TryCreate(link.Url, UriKind.Absolute, out var uri))
                {
                    cell.SetHyperlink(new XLHyperlink(uri));
                    cell.Style.Font.SetUnderline(XLFontUnderlineValues.Single).Font.SetFontColor(XLColor.FromTheme(XLThemeColor.Hyperlink));
                }

                row++;
            }

            row++;
        }

        workbook.SaveAs(path);
    }
}
