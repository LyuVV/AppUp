using System.Text.RegularExpressions;

namespace AppUp;

/// <summary>Converts release notes in Markdown to plain text for simple dialogs.</summary>
public static class ChangelogFormatter
{
    private static readonly Regex HorizontalRule = new(
        @"^\s{0,3}(?<mark>[-*_])(?:\s*\k<mark>){2,}\s*$",
        RegexOptions.Compiled);

    private static readonly Regex Heading = new(
        @"^\s{0,3}#{1,6}\s+(?<text>.*?)\s*#*\s*$",
        RegexOptions.Compiled);

    private static readonly Regex BlockQuote = new(
        @"^\s{0,3}>\s?",
        RegexOptions.Compiled);

    private static readonly Regex UnorderedList = new(
        @"^(?<indent>\s*)[-*+]\s+",
        RegexOptions.Compiled);

    private static readonly Regex Link = new(
        @"!?\[(?<text>[^\]]*)\]\((?<url>[^)\s]+)(?:\s+""[^""]*"")?\)",
        RegexOptions.Compiled);

    private static readonly Regex InlineCode = new(
        @"`(?<code>[^`]*)`",
        RegexOptions.Compiled);

    private static readonly Regex Bold = new(
        @"(\*\*|__)(?<text>.+?)\1",
        RegexOptions.Compiled);

    private static readonly Regex Strike = new(
        @"~~(?<text>.+?)~~",
        RegexOptions.Compiled);

    private static readonly Regex Italic = new(
        @"\*(?!\s)(?<text>[^*\n]+?)(?<!\s)\*",
        RegexOptions.Compiled);

    private static readonly Regex Whitespace = new(
        @"[ \t]+$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex BlankLines = new(
        @"\n{3,}",
        RegexOptions.Compiled);

    /// <summary>
    /// Converts Markdown release notes to plain text. The conversion is intentionally simple:
    /// it removes common Markdown markers while keeping headings, lists and link targets readable.
    /// </summary>
    /// <param name="markdown">The Markdown text. <see langword="null"/> or whitespace returns an empty string.</param>
    public static string ToPlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        string text = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = new List<string>();

        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd();
            string trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                continue;
            }

            if (HorizontalRule.IsMatch(line))
            {
                lines.Add(string.Empty);
                continue;
            }

            Match heading = Heading.Match(line);
            if (heading.Success)
            {
                lines.Add(FormatInline(heading.Groups["text"].Value));
                continue;
            }

            line = BlockQuote.Replace(line, string.Empty);
            line = UnorderedList.Replace(line, "${indent}- ");
            lines.Add(FormatInline(line));
        }

        string result = Whitespace.Replace(string.Join('\n', lines), string.Empty);
        result = BlankLines.Replace(result, "\n\n");
        return result.Trim('\n');
    }

    private static string FormatInline(string text)
    {
        // Protect inline code from emphasis and link replacements.
        List<string> codeSpans = [];
        text = InlineCode.Replace(text, match =>
        {
            codeSpans.Add(match.Groups["code"].Value);
            return $"\u0001{codeSpans.Count - 1}\u0001";
        });

        text = Link.Replace(text, match =>
        {
            string label = match.Groups["text"].Value.Trim();
            string url = match.Groups["url"].Value.Trim();
            if (label.Length == 0)
            {
                return url;
            }

            return string.Equals(label, url, StringComparison.OrdinalIgnoreCase)
                ? label
                : $"{label} ({url})";
        });
        text = Bold.Replace(text, "${text}");
        text = Strike.Replace(text, "${text}");
        text = Italic.Replace(text, "${text}");

        for (int i = codeSpans.Count - 1; i >= 0; i--)
        {
            text = text.Replace($"\u0001{i}\u0001", codeSpans[i], StringComparison.Ordinal);
        }

        return text;
    }
}
