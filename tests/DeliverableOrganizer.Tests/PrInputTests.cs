using DeliverableOrganizer.Models;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;

namespace DeliverableOrganizer.Tests;

/// <summary>改善⑦ タブを無くし、PR の分類をリポジトリ名で決める。</summary>
public sealed class PrInputTests
{
    private const string Base = "https://dev.azure.com/Sysmac/SDD_Projects/_git";

    [Theory]
    [InlineData("NEX", Category.Source)]
    [InlineData("NEX_Doc", Category.Spec)]
    [InlineData("nex_doc", Category.Spec)]
    [InlineData("NEX_Test", Category.Test)]
    [InlineData("NEX_TestTool", Category.Source)]
    public void リポジトリ名で分類を決める(string repository, Category expected) =>
        Assert.Equal(expected, Categories.Of(repository));

    [Fact]
    public void PR一覧の分類はリポジトリから出力先のフォルダ名を出す()
    {
        var item = new PrItemViewModel();
        Assert.Equal("", item.CategoryText);

        item.Repository = "NEX_Test";
        Assert.Equal("デバッグ", item.CategoryText);
    }

    [Fact]
    public void プレビューはリポジトリ名で決めた分類ごとにPRをまとめる()
    {
        var dialogs = new PreviewDialogs();
        var vm = new MainViewModel(dialogs, new NoPat()) { OutputFolder = @"C:\out", WritePrInfo = false };
        vm.Input.UrlText = string.Join("\n",
            $"{Base}/NEX_Test/pullrequest/3",
            $"{Base}/NEX/pullrequest/1",
            "not a url",
            $"{Base}/NEX_Doc/pullrequest/2");

        vm.PreviewCommand.Execute(null);

        var root = Assert.Single(dialogs.Shown!.Roots);
        Assert.Equal(["（URL 不正）not a url", "コード", "仕様書", "デバッグ", "_log"], root.Children.Select(c => c.Name));
        Assert.Equal("Pull Request 1.zip", root.Children[1].Children.Single().Name);
        Assert.Equal("Pull Request 2", root.Children[2].Children.Single().Name);
        Assert.Equal("Pull Request 3", root.Children[3].Children.Single().Name);

        // zip にしなければ before／after のフォルダ
        vm.ZipCode = false;
        vm.PreviewCommand.Execute(null);
        Assert.Equal(["before", "after"], dialogs.Shown!.Roots.Single().Children[1].Children.Single().Children.Select(c => c.Name));
    }

    private sealed class PreviewDialogs : IDialogService
    {
        public PreviewViewModel? Shown { get; private set; }

        public string? PickFolder(string title, string? initialFolder) => null;

        public string? PickFile(string title, string filter) => null;

        public string? PickSaveFile(string title, string filter, string fileName, string? initialFolder) => null;

        public bool ShowPreview(PreviewViewModel viewModel)
        {
            Shown = viewModel;
            return false;
        }

        public void ShowError(string message) { }

        public void OpenInExplorer(string folder) { }
    }

    private sealed class NoPat : IPatStore
    {
        public string? Load() => null;

        public void Save(string pat) { }

        public void Delete() { }
    }
}
