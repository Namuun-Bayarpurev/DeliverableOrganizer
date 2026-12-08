using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DeliverableOrganizer.Services;

/// <summary>次回起動時に復元する画面の設定（C7）。PAT は含めない（資格情報マネージャーに保存する）。</summary>
public sealed record AppSettings
{
    /// <summary>前回の出力先フォルダ。</summary>
    public string OutputFolder { get; init; } = "";

    /// <summary>前回のローカルリポジトリ（複数）。</summary>
    public IReadOnlyList<string> LocalRepositories { get; init; } = [];

    /// <summary>前回の PR 検索の組織。</summary>
    public string SearchOrganization { get; init; } = "";

    /// <summary>前回の PR 検索のプロジェクト。</summary>
    public string SearchProject { get; init; } = "";

    /// <summary>前回の PR 検索の作成者。</summary>
    public string SearchAuthor { get; init; } = "";

    /// <summary>前回の PR 検索のリポジトリ（カンマ区切り）。</summary>
    public string SearchRepository { get; init; } = "";

    /// <summary>検索に使ったプロジェクト（新しい順）。候補の一番上に出す。</summary>
    public IReadOnlyList<string> RecentProjects { get; init; } = [];

    /// <summary>検索に使った作成者（新しい順）。</summary>
    public IReadOnlyList<string> RecentAuthors { get; init; } = [];

    /// <summary>検索に使ったリポジトリ（「組織の URL/プロジェクト」ごと、新しい順）。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RecentRepositories { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>();
}

/// <summary>画面の設定の保存先。</summary>
public interface ISettingsStore
{
    /// <summary>保存済みの設定。なければ既定値。</summary>
    AppSettings Load();

    void Save(AppSettings settings);
}

/// <summary><c>%APPDATA%\納品物整理ツール\settings.json</c>（UTF-8）に保存する。</summary>
public sealed class JsonSettingsStore(string? path = null) : ISettingsStore
{
    // 日本語のパスを \uXXXX にせず、そのまま読める形で書く
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "納品物整理ツール", "settings.json");

    private readonly string _path = path ?? DefaultPath;

    /// <exception cref="IOException">読めない、または JSON が壊れている。</exception>
    public AppSettings Load()
    {
        if (!File.Exists(_path))
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path, Encoding.UTF8), JsonOptions) ?? new AppSettings();
        }
        catch (JsonException ex)
        {
            throw new IOException($"設定ファイルの形式が正しくありません（{_path}）: {ex.Message}", ex);
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // 書き込み途中で落ちても前回の設定が壊れないよう、一時ファイルに書いてから置き換える
        string temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, _path, overwrite: true);
    }
}
