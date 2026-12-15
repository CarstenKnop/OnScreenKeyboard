using OnScreenKeyboard.Core.Startup;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="SignedBuildCommandLine.Filter"/>: the signed copy acts on --hidden only.</summary>
public class SignedBuildCommandLineTests
{
    [Fact]
    public void Hidden_is_honoured()
    {
        FilteredArguments result = SignedBuildCommandLine.Filter(["--hidden"]);

        Assert.Equal(["--hidden"], result.Honoured);
        Assert.Empty(result.Ignored);
    }

    [Fact]
    public void Hidden_is_matched_without_regard_to_case_like_every_option()
    {
        FilteredArguments result = SignedBuildCommandLine.Filter(["--HIDDEN", "--Hidden"]);

        Assert.Equal(["--HIDDEN", "--Hidden"], result.Honoured);
        Assert.Empty(result.Ignored);
    }

    [Fact]
    public void Every_test_and_diagnostic_option_is_ignored_with_its_value()
    {
        string[] args =
        [
            "--test-mode", "--bounds", "0,0,800,300", "--dump-state", @"C:\temp\state.json", "--screenshot", "shot.png",
            "--layout", "en-US", "--show", "settings", "--hide", "nav", "--theme", "dark", "--placement", "floating", "--auto-show",
        ];

        FilteredArguments result = SignedBuildCommandLine.Filter(args);

        Assert.Empty(result.Honoured);
        Assert.Equal(args, result.Ignored);
    }

    [Fact]
    public void Hidden_among_other_arguments_is_kept_and_the_others_keep_their_order()
    {
        FilteredArguments result = SignedBuildCommandLine.Filter(["--test-mode", "--hidden", "--dump-state", "x.json"]);

        Assert.Equal(["--hidden"], result.Honoured);
        Assert.Equal(["--test-mode", "--dump-state", "x.json"], result.Ignored);
    }

    [Theory]
    [InlineData("-hidden")]
    [InlineData("/hidden")]
    [InlineData("--hidden ")]
    [InlineData(" --hidden")]
    [InlineData("--hidden=true")]
    [InlineData("hidden")]
    [InlineData("")]
    public void Anything_that_only_looks_like_hidden_is_ignored(string arg)
    {
        FilteredArguments result = SignedBuildCommandLine.Filter([arg]);

        Assert.Empty(result.Honoured);
        Assert.Equal([arg], result.Ignored);
    }

    [Fact]
    public void No_arguments_give_nothing_to_honour_or_ignore()
    {
        FilteredArguments result = SignedBuildCommandLine.Filter([]);

        Assert.Empty(result.Honoured);
        Assert.Empty(result.Ignored);
    }
}
