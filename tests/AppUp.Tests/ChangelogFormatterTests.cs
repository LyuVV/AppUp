using AppUp;

namespace AppUp.Tests;

public sealed class ChangelogFormatterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void ToPlainText_NullOrWhitespace_ReturnsEmpty(string? markdown)
    {
        Assert.Equal(string.Empty, ChangelogFormatter.ToPlainText(markdown));
    }

    [Fact]
    public void ToPlainText_RemovesMarkdownMarkersAndKeepsReadableText()
    {
        const string markdown = """
            ## What's new
            - **Bold** and *italic* text
            - See [docs](https://example.com/docs) and `code`
            > Note with ~~old~~ text

            ```csharp
            var x = 1;
            ```
            ---
            """;

        string plainText = ChangelogFormatter.ToPlainText(markdown);

        Assert.Equal(
            """
            What's new
            - Bold and italic text
            - See docs (https://example.com/docs) and code
            Note with old text

            var x = 1;
            """.Replace("\r\n", "\n"),
            plainText);
    }

    [Fact]
    public void ToPlainText_FormattingInsideInlineCode_IsPreserved()
    {
        string plainText = ChangelogFormatter.ToPlainText("Run `**not bold**` and `a_b_c` now.");

        Assert.Equal("Run **not bold** and a_b_c now.", plainText);
    }

    [Fact]
    public void ToPlainText_LinkWithoutLabel_KeepsUrl()
    {
        Assert.Equal(
            "https://example.com/file.zip",
            ChangelogFormatter.ToPlainText("[](https://example.com/file.zip)"));
    }

    [Fact]
    public void ToPlainText_LinkWithLabelEqualToUrl_DoesNotDuplicateUrl()
    {
        Assert.Equal(
            "https://example.com",
            ChangelogFormatter.ToPlainText("[https://example.com](https://example.com)"));
    }

    [Fact]
    public void ToPlainText_Image_KeepsAltTextAndUrl()
    {
        Assert.Equal(
            "Logo (https://example.com/logo.png)",
            ChangelogFormatter.ToPlainText("![Logo](https://example.com/logo.png)"));
    }

    [Fact]
    public void ToPlainText_NestedAndOrderedLists_PreserveIndentation()
    {
        const string markdown = "  * nested\n1. first\n2) second";

        string plainText = ChangelogFormatter.ToPlainText(markdown);

        Assert.Equal("  - nested\n1. first\n2) second", plainText);
    }

    [Fact]
    public void ToPlainText_HeadingWithClosingHashes_RemovesHashes()
    {
        Assert.Equal("Version 2.0", ChangelogFormatter.ToPlainText("### Version 2.0 ###"));
    }

    [Fact]
    public void ToPlainText_LineEndingsAreNormalizedAndBlankLinesCollapsed()
    {
        string plainText = ChangelogFormatter.ToPlainText("First\r\n\r\n\r\n\r\nSecond  \r\n");

        Assert.Equal("First\n\nSecond", plainText);
    }

    [Fact]
    public void ToPlainText_MultiplicationSigns_AreNotTreatedAsItalic()
    {
        Assert.Equal("2 * 3 * 4", ChangelogFormatter.ToPlainText("2 * 3 * 4"));
    }
}
