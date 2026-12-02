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
