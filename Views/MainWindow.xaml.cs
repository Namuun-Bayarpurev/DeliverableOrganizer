using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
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
}
