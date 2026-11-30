using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.Tests;

public class PathPatternTests
{
    [Theory]
    // ファイル名と比べる
    [InlineData("*.xlsx", "/docs/仕様書.xlsx", true)]
    [InlineData("*.xlsx", "/docs/仕様書.XLSX", true)]
    [InlineData("*.xlsx", "/docs/仕様書.xlsx.bak", false)]
    [InlineData("仕様書_??.xlsx", "/a/仕様書_01.xlsx", true)]
    [InlineData("仕様書_??.xlsx", "/a/仕様書_1.xlsx", false)]
    // フォルダの下にあるか
    [InlineData("/テスト仕様書/", "/docs/テスト仕様書/a.xlsx", true)]
    [InlineData("/テスト仕様書/", "/テスト仕様書/sub/a.xlsx", true)]
    [InlineData("テスト仕様書/", "/docs/テスト仕様書/a.xlsx", true)]
    [InlineData("/テスト仕様書/", "/docs/テスト仕様書_旧/a.xlsx", false)]
    [InlineData("/テスト仕様書/", "/docs/テスト仕様書.xlsx", false)]
    // パス全体と比べる
    [InlineData("*/テスト仕様書/*", "/docs/テスト仕様書/a.xlsx", true)]
    [InlineData("/docs/*.xlsx", "/docs/a.xlsx", true)]
    [InlineData("/docs/*.xlsx", "/src/docs/a.xlsx", false)]
    [InlineData("docs/*.xlsx", "/src/docs/a.xlsx", true)]
    [InlineData(@"\docs\*.xlsx", "/docs/a.xlsx", true)]
    [InlineData(" *.xlsx ", "/a.xlsx", true)]
    public void パターンの種類ごとに一致を判定する(string pattern, string path, bool expected) =>
        Assert.Equal(expected, PathPattern.IsMatch(path, [pattern]));

    [Fact]
    public void パターンが空なら全ファイル_複数ならどれか1つに一致すればよい()
    {
        Assert.True(PathPattern.IsMatch("/src/a.cs", []));
        Assert.True(PathPattern.IsMatch("/docs/a.docx", ["*.xlsx", "*.docx"]));
        Assert.False(PathPattern.IsMatch("/src/a.cs", ["*.xlsx", "*.docx"]));
    }

    [Fact]
    public void 正規表現の記号はそのままの文字として扱う() =>
        Assert.False(PathPattern.IsMatch("/a/仕様書(1)xlsx", ["仕様書(1).xlsx"]));
}
