using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace DeliverableOrganizer.Views;

/// <summary>
/// 複数選べる入力欄。区切り文字で区切って直接入力するか、▼の一覧でチェックして選ぶ。
/// 値は区切った文字列（<see cref="Text"/>）でやり取りする。
/// </summary>
public partial class MultiSelectBox : UserControl
{
    public MultiSelectBox()
    {
        InitializeComponent();
    }

    /// <summary>選んだ値（<see cref="Separator"/> で区切った文字列）。</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MultiSelectBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MultiSelectBox)d).OnSourceChanged()));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>候補。</summary>
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(MultiSelectBox),
        new PropertyMetadata(null, (d, _) => ((MultiSelectBox)d).OnSourceChanged()));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>前回使った値（新しい順）。一覧の一番上に「前回」の印を付けて出す。候補になくても出す。</summary>
    public static readonly DependencyProperty RecentItemsProperty = DependencyProperty.Register(
        nameof(RecentItems), typeof(IEnumerable), typeof(MultiSelectBox),
        new PropertyMetadata(null, (d, _) => ((MultiSelectBox)d).OnSourceChanged()));

    public IEnumerable? RecentItems
    {
        get => (IEnumerable?)GetValue(RecentItemsProperty);
        set => SetValue(RecentItemsProperty, value);
    }

    /// <summary>一覧で選んだときに値をつなぐ文字列。</summary>
    public static readonly DependencyProperty SeparatorProperty = DependencyProperty.Register(
        nameof(Separator), typeof(string), typeof(MultiSelectBox), new PropertyMetadata(", "));

    public string Separator
    {
        get => (string)GetValue(SeparatorProperty);
        set => SetValue(SeparatorProperty, value);
    }

    /// <summary>直接入力された値を区切る文字（どれでも区切りとみなす）。</summary>
    public static readonly DependencyProperty DelimitersProperty = DependencyProperty.Register(
        nameof(Delimiters), typeof(string), typeof(MultiSelectBox), new PropertyMetadata(",、"));

    public string Delimiters
    {
        get => (string)GetValue(DelimitersProperty);
        set => SetValue(DelimitersProperty, value);
    }

    /// <summary>空欄のときに入力欄に薄く出す説明。</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(MultiSelectBox), new PropertyMetadata(""));

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>一覧を開いた（候補を取得するきっかけに使う）。</summary>
    public static readonly RoutedEvent DropDownOpenedEvent = EventManager.RegisterRoutedEvent(
        nameof(DropDownOpened), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MultiSelectBox));

    public event RoutedEventHandler DropDownOpened
    {
        add => AddHandler(DropDownOpenedEvent, value);
        remove => RemoveHandler(DropDownOpenedEvent, value);
    }

    /// <summary>一覧の 1 行。</summary>
    public sealed class Option(string name, bool isChecked, bool isRecent = false)
    {
        public string Name { get; } = name;

        public bool IsChecked { get; set; } = isChecked;

        /// <summary>前回使った値か（一覧で「前回」と表示する）。</summary>
        public bool IsRecent { get; } = isRecent;
    }

    /// <summary>
    /// 一覧に出す行を並べる。前回使った値（新しい順）→ 入力済みで候補にない値 → 残りの候補の順。
    /// 入力済みの値はチェックを付ける。大文字・小文字の違いは同じ値とみなす。
    /// </summary>
    public static IReadOnlyList<Option> BuildOptions(IEnumerable<string> selected, IEnumerable<string> candidates, IEnumerable<string> recent)
    {
        var selectedSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        var recentList = recent.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var candidateList = candidates.Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var options = new List<Option>();
        foreach (var name in recentList)
        {
            if (seen.Add(name))
            {
                options.Add(new Option(name, selectedSet.Contains(name), isRecent: true));
            }
        }

        foreach (var name in selected.Concat(candidateList))
        {
            if (seen.Add(name))
            {
                options.Add(new Option(name, selectedSet.Contains(name)));
            }
        }

        return options;
    }

    private List<Option> _options = [];

    // 一覧を作り直している間・一覧から値を書き戻している間は、チェックの変化や値の変化に反応しない
    private bool _updating;

    /// <summary>入力された値を区切って返す（空・重複は除く。大文字・小文字は区別しない）。</summary>
    public static IReadOnlyList<string> Split(string? text, string delimiters) =>
        (text ?? "").Split(delimiters.ToCharArray(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void DropDown_Opened(object? sender, EventArgs e)
    {
        RaiseEvent(new RoutedEventArgs(DropDownOpenedEvent, this));
        RebuildOptions();
    }

    private void OnSourceChanged()
    {
        if (!_updating && DropDown?.IsOpen == true)
        {
            RebuildOptions();
        }
    }

    /// <summary>前回使った値・入力済みの値・候補から一覧を作る（並びは <see cref="BuildOptions"/>）。</summary>
    private void RebuildOptions()
    {
        _updating = true;
        try
        {
            _options = BuildOptions(
                Split(Text, Delimiters),
                ItemsSource?.OfType<string>() ?? [],
                RecentItems?.OfType<string>() ?? []).ToList();
            OptionList.ItemsSource = _options;
            EmptyText.Text = _options.Count == 0 ? "候補がありません（直接入力できます）" : $"{_options.Count} 件";
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>チェックを変えたら値に反映する。入力済みの順番は保ち、新しくチェックしたものは後ろに足す。</summary>
    private void Option_Toggled(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        // バインディングが値を書き戻す前にイベントが来ることがあるので、チェックボックスの状態を直接写す
        if (sender is CheckBox { DataContext: Option option } box)
        {
            option.IsChecked = box.IsChecked == true;
        }

        var checkedNames = _options.Where(o => o.IsChecked).Select(o => o.Name).ToList();
        var checkedSet = new HashSet<string>(checkedNames, StringComparer.OrdinalIgnoreCase);
        var current = Split(Text, Delimiters);
        var result = current.Where(checkedSet.Contains)
            .Concat(checkedNames.Where(n => !current.Contains(n, StringComparer.OrdinalIgnoreCase)))
            .ToList();

        _updating = true;
        try
        {
            Text = string.Join(Separator, result);
        }
        finally
        {
            _updating = false;
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        Text = "";
        RebuildOptions();
    }
}
