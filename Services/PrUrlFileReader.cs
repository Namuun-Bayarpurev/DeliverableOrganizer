using System.IO;

namespace DeliverableOrganizer.Services;

/// <summary>テキストファイル（.txt / .csv など）から PR の URL を取り出す。</summary>
public static class PrUrlFileReader
{
    // CSV・TSV・Excel からの貼り付けを想定して、空白・カンマ・タブ・引用符で区切る
    private static readonly char[] Separators = [' ', '\t', ',', ';', '"', '\''];

    /// <summary>ファイルを読み込み、URL を出現順に返す（重複は除く）。</summary>
    public static IReadOnlyList<string> ReadUrls(string path) =>
        ExtractUrls(File.ReadAllText(path));

    /// <summary>
    /// テキストから http(s):// で始まる語を取り出す。
    /// '#' で始まる行はコメントとして無視する。形式の妥当性はここでは見ない（[確認] でチェックする）。
    /// </summary>
    public static IReadOnlyList<string> ExtractUrls(string text)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            foreach (var token in line.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                if ((token.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                     || token.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    && seen.Add(token))
                {
                    urls.Add(token);
                }
            }
        }

        return urls;
    }
}
