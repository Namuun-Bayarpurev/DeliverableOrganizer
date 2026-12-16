namespace DeliverableOrganizer.Tests;

public sealed class CommandLineTests
{
    [Fact]
    public void 値のある引数とフラグを読み_localは何度でも書ける()
    {
        var options = CommandLine.Parse(["--urls", "u.txt", "--OUT", @"C:\out", "--local", "a", "--local", "b", "--links", "--combine", "code,spec"]);

        Assert.Equal(["u.txt"], options["urls"]);
        Assert.Equal([@"C:\out"], options["out"]);
        Assert.Equal(["a", "b"], options["local"]);
        Assert.Empty(options["links"]);
        Assert.Equal(["code,spec"], options["combine"]);
    }

    [Theory]
    [InlineData("urls")]
    [InlineData("--unknown", "x")]
    [InlineData("--out")]
    [InlineData("--out", "a", "--out", "b")]
    public void 正しくない引数は受け付けない(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => CommandLine.Parse(args));
    }
}
