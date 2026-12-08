using System.Collections.Specialized;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // 作業領域（タスクバーを除いた画面）より大きいと、CenterScreen で上端（タイトルバー）が画面の外に出て動かせなくなるため、収まる大きさにする。
        // shortcut: プライマリ モニターの作業領域で判定している。別のモニターで開いて切れる人が出たら、開くモニターの作業領域で判定する
        var workArea = SystemParameters.WorkArea;
        Height = Math.Min(Height, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        MinWidth = Math.Min(MinWidth, workArea.Width);

        ((INotifyCollectionChanged)LogList.Items).CollectionChanged += (_, e) =>
        {
            // 新しいログが追加されたら末尾までスクロールする
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                // レイアウト確定後にスクロールしないと最終行の 1 つ手前で止まることがある
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (LogList.Items.Count > 0)
                    {
                        LogList.ScrollIntoView(LogList.Items[^1]);
                    }
                });
            }
        };

        // 保存済みの PAT を PasswordBox に表示する（PasswordBox はバインドできない）
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                PatBox.Password = vm.Pat;
            }
        };

        // 終了時に、最後に入力した PAT を「保存する」の状態に合わせて保存または削除し、出力先フォルダを覚えておく
        Closing += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PersistPat();
                vm.PersistSettings();
            }
        };
    }

    /// <summary>URL 入力欄へのファイルのドラッグを受け付ける（TextBox は既定でファイルを受け付けないため Preview で処理）。</summary>
    private void UrlBox_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DataContext is MainViewModel { IsRunning: false } ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
    }

    /// <summary>URL 入力欄にドロップされたファイルから URL を読み込む。</summary>
    private void UrlBox_PreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && DataContext is MainViewModel { IsRunning: false } vm)
        {
            foreach (var file in files)
            {
                vm.LoadUrlsFromFile(file);
            }

            e.Handled = true;
        }
    }

    /// <summary>PasswordBox はバインドできないため、ここで ViewModel に渡す。</summary>
    private void PatBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.Pat = PatBox.Password;
        }
    }

    // 検索モードの候補は、その欄を使うときに取得する（起動時や入力のたびに Azure DevOps へ問い合わせない）

    private void OrganizationBox_DropDownOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm && (sender as FrameworkElement)?.DataContext is PrSearchViewModel search)
        {
            vm.RefreshOrganizationCandidates(search);
        }
    }

    // DataTemplate の中のイベントは名前で結び付けられ、引数の型が完全に一致しないと読み込みに失敗するため、イベントごとに分けている

    private void ProjectBox_DropDownOpened(object? sender, EventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadProjectsAsync(s));

    private void ProjectBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadProjectsAsync(s));

    private void AuthorBox_DropDownOpened(object sender, RoutedEventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadAuthorCandidatesAsync(s));

    private void AuthorBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadAuthorCandidatesAsync(s));

    private void RepositoryBox_DropDownOpened(object sender, RoutedEventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadRepositoryCandidatesAsync(s));

    private void RepositoryBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => LoadCandidates(sender, (vm, s) => vm.LoadRepositoryCandidatesAsync(s));

    /// <summary>候補を取得する。失敗はビューモデルがログに出すので、ここでは待つだけ。</summary>
    private async void LoadCandidates(object? sender, Func<MainViewModel, PrSearchViewModel, Task> load)
    {
        if (DataContext is MainViewModel vm && (sender as FrameworkElement)?.DataContext is PrSearchViewModel search)
        {
            await load(vm, search);
        }
    }
}
