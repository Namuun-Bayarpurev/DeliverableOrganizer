using System.IO;
using System.Text;
using System.Windows.Threading;
using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer;

/// <summary>
/// 画面を出さずに［実行］と同じ出力をする（コマンドライン）。
/// <code>
/// DeliverableOrganizer.exe --urls &lt;URL のファイル&gt; --out &lt;出力先&gt; [--combine code,spec,test] [--local &lt;ローカルリポジトリ&gt;]...
///     [--existing recreate|overwrite|skip] [--no-prinfo] [--no-zip] [--links] [--log &lt;ログ&gt;]
/// </code>
/// <list type="bullet">
/// <item>--links：出力先に「レビュー議事録リンク集.xlsx」も出す</item>
/// <item>--no-zip：コードを PR ごとの zip にしない（既定は zip にする。画面の「コードを zip に」と同じ）</item>
/// <item>--log：ログの保存先（既定は %TEMP%\DeliverableOrganizer_cli.log）。出力先には書かない</item>
/// </list>
/// PAT は画面と同じ（資格情報マネージャーに保存したもの → 環境変数 AZDO_PAT）。画面の設定（settings.json）は読み書きしない。
/// 終了コード：0 = エラーなし、1 = エラーあり、2 = 引数が正しくない。
/// </summary>
public static class CommandLine
{
    public static async Task<int> RunAsync(string[] args)
    {
        string log = Path.Combine(Path.GetTempPath(), "DeliverableOrganizer_cli.log");
        MainViewModel? vm = null;
        try
        {
            var options = Parse(args);
            log = options.GetValueOrDefault("log")?.Single() ?? log;
            string urls = Required(options, "urls");
            string output = Required(options, "out");

            vm = new MainViewModel(new NoDialogService(), new WindowsCredentialPatStore(), settings: null)
            {
                OutputFolder = output,
                LocalRepository = string.Join(Environment.NewLine, options.GetValueOrDefault("local") ?? []),
                WritePrInfo = !options.ContainsKey("no-prinfo"),
                ZipCode = !options.ContainsKey("no-zip"),
                ExistingFolder = Enum.Parse<ExistingFolderMode>(options.GetValueOrDefault("existing")?.Single() ?? "recreate", ignoreCase: true),
            };
            foreach (var c in (options.GetValueOrDefault("combine")?.Single() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (c.ToLowerInvariant())
                {
                    case "code": vm.CombineSource = true; break;
                    case "spec": vm.CombineSpec = true; break;
                    case "test": vm.CombineTest = true; break;
                    default: throw new ArgumentException($"--combine に使えない値です: {c}（code, spec, test）");
                }
            }

            vm.LoadUrlsFromFile(urls);
            string? links = options.ContainsKey("links") ? Path.Combine(output, ReviewLinkListExporter.DefaultFileName) : null;
            bool ok = await vm.RunFromCommandLineAsync(links);

            // 別スレッドから送られたログが画面スレッドに届くのを待つ
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            return ok && !vm.Logs.Any(l => l.Level == LogLevel.Error) ? 0 : 1;
        }
        catch (ArgumentException ex)
        {
            File.WriteAllText(log, $"引数が正しくありません: {ex.Message}{Environment.NewLine}", new UTF8Encoding(true));
            vm = null;
            return 2;
        }
        finally
        {
            if (vm is not null)
            {
                File.WriteAllLines(log, vm.Logs.Select(l => $"{l.Time:HH:mm:ss} [{l.Level}] {l.Message}"), new UTF8Encoding(true));
            }
        }
    }

    /// <summary>「--名前 値」を読む。値のない --links・--no-prinfo・--no-zip は空のリストにする。--local は何度でも書ける。</summary>
    public static Dictionary<string, List<string>> Parse(string[] args)
    {
        string[] flags = ["links", "no-prinfo", "no-zip"];
        string[] valued = ["urls", "out", "combine", "local", "existing", "log"];
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i][2..].ToLowerInvariant() : throw new ArgumentException($"不明な引数です: {args[i]}");
            var list = result.TryGetValue(name, out var l) ? l : result[name] = [];
            if (flags.Contains(name))
            {
                continue;
            }

            if (!valued.Contains(name))
            {
                throw new ArgumentException($"不明な引数です: --{name}");
            }

            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"--{name} の値がありません");
            }

            if (name != "local" && list.Count > 0)
            {
                throw new ArgumentException($"--{name} が 2 回あります");
            }

            list.Add(args[++i]);
        }

        return result;
    }

    private static string Required(Dictionary<string, List<string>> options, string name) =>
        options.GetValueOrDefault(name)?.Single() ?? throw new ArgumentException($"--{name} は必須です");

    /// <summary>画面を出さない。エラーはログに出ているので何もしない。</summary>
    private sealed class NoDialogService : IDialogService
    {
        public string? PickFolder(string title, string? initialFolder) => null;

        public string? PickFile(string title, string filter) => null;

        public bool ShowPreview(PreviewViewModel viewModel) => false;

        public void ShowError(string message)
        {
        }

        public void OpenInExplorer(string folder)
        {
        }

        public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder) => null;
    }
}
