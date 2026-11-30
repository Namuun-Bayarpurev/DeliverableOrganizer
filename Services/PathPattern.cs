using System.Text.RegularExpressions;

namespace DeliverableOrganizer.Services;

/// <summary>対象パターン（⑧）とリポジトリ内パスの一致判定。大文字・小文字は区別しない。</summary>
public static class PathPattern
{
    /// <summary>いずれかのパターンに一致すれば <see langword="true"/>。パターンが空なら全ファイルが対象。</summary>
    /// <param name="repoPath">リポジトリ内パス（例: /docs/テスト仕様書/a.xlsx）</param>
    /// <param name="patterns">
    /// <list type="bullet">
    /// <item><c>/</c> を含まない（<c>*.xlsx</c>）: ファイル名と比べる</item>
    /// <item><c>/</c> で終わる（<c>/テスト仕様書/</c>）: そのフォルダの下にあれば一致</item>
    /// <item>その他の <c>/</c> を含むもの（<c>*/テスト仕様書/*</c>、<c>/docs/*.xlsx</c>）: パス全体と比べる。<c>/</c> で始まらなければどの階層からでもよい</item>
    /// </list>
    /// <c>*</c> は任意の文字列（<c>/</c> も含む）、<c>?</c> は任意の 1 文字。<c>\</c> は <c>/</c> とみなす。
    /// </param>
    public static bool IsMatch(string repoPath, IReadOnlyList<string> patterns) =>
        patterns.Count == 0 || patterns.Any(p => IsMatch(repoPath, p));

    private static bool IsMatch(string repoPath, string pattern)
    {
        pattern = pattern.Trim().Replace('\\', '/');
        string target = repoPath;
        if (!pattern.Contains('/'))
        {
            target = repoPath[(repoPath.LastIndexOf('/') + 1)..];
        }
        else if (pattern.EndsWith('/'))
        {
            pattern = "*" + (pattern.StartsWith('/') ? "" : "/") + pattern + "*";
        }
        else if (!pattern.StartsWith('/') && !pattern.StartsWith('*'))
        {
            pattern = "*/" + pattern;
        }

        string regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return Regex.IsMatch(target, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
