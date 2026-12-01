using System.IO;
using System.Text;
using DeliverableOrganizer.Services;

namespace DeliverableOrganizer.Tests;

public class PrUrlFileReaderTests
{
    private const string Url1 = "https://dev.azure.com/Org/Proj/_git/Repo/pullrequest/1";
    private const string Url2 = "https://dev.azure.com/Org/Proj/_git/Repo/pullrequest/2";

    [Fact]
    public void 一行一URLのテキストを読み込める()
    {
        var urls = PrUrlFileReader.ExtractUrls($"{Url1}\r\n\r\n  {Url2}  \r\n");

        Assert.Equal([Url1, Url2], urls);
    }

    [Fact]
    public void コメント行とURL以外の語は無視する()
    {
        var urls = PrUrlFileReader.ExtractUrls($"# 対象 PR 一覧\nメモ {Url1} 対応済み\n#{Url2}\n");

        Assert.Equal([Url1], urls);
    }

    [Fact]
    public void CSVやTSVの列からURLを取り出す()
    {
        var urls = PrUrlFileReader.ExtractUrls($"No,URL,担当\n1,\"{Url1}\",A\n2\t{Url2}\tB\n");

        Assert.Equal([Url1, Url2], urls);
    }

    [Fact]
    public void 重複は大文字小文字を区別せず除く()
    {
        var urls = PrUrlFileReader.ExtractUrls($"{Url1}\n{Url1.ToUpperInvariant()}\n");

        Assert.Equal([Url1], urls);
    }

    [Fact]
    public void BOM付きUTF8ファイルを読み込める()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $"{Url1}\n{Url2}\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Assert.Equal([Url1, Url2], PrUrlFileReader.ReadUrls(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
