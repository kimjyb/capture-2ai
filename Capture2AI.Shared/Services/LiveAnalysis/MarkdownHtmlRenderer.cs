using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 外部パッケージ非依存・XSS 安全な軽量 Markdown → HTML レンダラー。
/// 入力文字列を必ず HTML エスケープしてから Markdown 構文を安全な HTML タグへ変換する。
/// </summary>
public static partial class MarkdownHtmlRenderer
{
    public static string ToSafeHtml(string? markdown, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        try
        {
            if (string.IsNullOrWhiteSpace(markdown))
                return string.Empty;

            var normalized = markdown.Replace("\r\n", "\n").Replace("\r", "\n");
            var lines = normalized.Split('\n');
            var sb = new StringBuilder(normalized.Length + 128);

            var i = 0;
            while (i < lines.Length)
            {
                var line = lines[i];

                // フェンスコードブロック (```lang ... ```)
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    var codeSb = new StringBuilder();
                    i++;
                    while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        if (codeSb.Length > 0)
                            codeSb.Append('\n');
                        codeSb.Append(WebUtility.HtmlEncode(lines[i]));
                        i++;
                    }
                    if (i < lines.Length)
                        i++; // 閉じフェンスを消費
                    sb.Append("<pre class=\"md-code-block\"><code>").Append(codeSb).Append("</code></pre>\n");
                    continue;
                }

                // 空行
                if (string.IsNullOrWhiteSpace(line))
                {
                    i++;
                    continue;
                }

                // 水平線
                var trimmed = line.Trim();
                if (HorizontalRuleRegex().IsMatch(trimmed))
                {
                    sb.Append("<hr />\n");
                    i++;
                    continue;
                }

                // 見出し (# .. ######)
                var headingMatch = HeadingRegex().Match(line);
                if (headingMatch.Success)
                {
                    var level = headingMatch.Groups[1].Value.Length;
                    var text = RenderInline(headingMatch.Groups[2].Value.Trim());
                    sb.Append($"<h{level}>").Append(text).Append($"</h{level}>\n");
                    i++;
                    continue;
                }

                // Markdown テーブル（ヘッダ行 + 区切り行）
                if (i + 1 < lines.Length && IsTableHeader(lines[i], lines[i + 1]))
                {
                    sb.Append("<div class=\"md-table-wrap\"><table class=\"md-table\"><thead><tr>");
                    foreach (var cell in SplitTableRow(lines[i]))
                        sb.Append("<th>").Append(RenderInline(cell)).Append("</th>");
                    sb.Append("</tr></thead><tbody>");
                    i += 2;
                    while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                    {
                        sb.Append("<tr>");
                        foreach (var cell in SplitTableRow(lines[i]))
                            sb.Append("<td>").Append(RenderInline(cell)).Append("</td>");
                        sb.Append("</tr>");
                        i++;
                    }
                    sb.Append("</tbody></table></div>\n");
                    continue;
                }

                // 引用 (> ...)
                if (trimmed.StartsWith('>'))
                {
                    var quoteLines = new List<string>();
                    while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                    {
                        var stripped = lines[i].TrimStart();
                        quoteLines.Add(stripped.Length > 1 && stripped[1] == ' ' ? stripped[2..] : stripped[1..]);
                        i++;
                    }
                    sb.Append("<blockquote>");
                    sb.Append(string.Join("<br />", quoteLines.Select(RenderInline)));
                    sb.Append("</blockquote>\n");
                    continue;
                }

                // 箇条書きリスト (- / * / +)
                if (UnorderedListRegex().IsMatch(line))
                {
                    sb.Append("<ul>");
                    while (i < lines.Length)
                    {
                        var m = UnorderedListRegex().Match(lines[i]);
                        if (!m.Success)
                            break;
                        sb.Append("<li>").Append(RenderInline(m.Groups[1].Value.Trim())).Append("</li>");
                        i++;
                    }
                    sb.Append("</ul>\n");
                    continue;
                }

                // 番号付きリスト (1. ...)
                if (OrderedListRegex().IsMatch(line))
                {
                    sb.Append("<ol>");
                    while (i < lines.Length)
                    {
                        var m = OrderedListRegex().Match(lines[i]);
                        if (!m.Success)
                            break;
                        sb.Append("<li>").Append(RenderInline(m.Groups[1].Value.Trim())).Append("</li>");
                        i++;
                    }
                    sb.Append("</ol>\n");
                    continue;
                }

                // 通常段落（連続する通常行をまとめる）
                var paraLines = new List<string>();
                while (i < lines.Length && !IsBlockBoundary(lines, i))
                {
                    paraLines.Add(RenderInline(lines[i]));
                    i++;
                }
                if (paraLines.Count > 0)
                {
                    sb.Append("<p>").Append(string.Join("<br />", paraLines)).Append("</p>\n");
                }
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            StageLog.Error(log, ex, "MarkdownHtmlRenderer.ToSafeHtml failed; falling back to encoded pre block.");
            return $"<pre>{WebUtility.HtmlEncode(markdown ?? string.Empty)}</pre>";
        }
    }

    private static bool IsBlockBoundary(string[] lines, int index)
    {
        var line = lines[index];
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
            return true;
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
            return true;
        if (HorizontalRuleRegex().IsMatch(trimmed))
            return true;
        if (HeadingRegex().IsMatch(line))
            return true;
        if (trimmed.StartsWith('>'))
            return true;
        if (UnorderedListRegex().IsMatch(line) || OrderedListRegex().IsMatch(line))
            return true;
        if (index + 1 < lines.Length && IsTableHeader(lines[index], lines[index + 1]))
            return true;
        return false;
    }

    private static bool IsTableHeader(string headerLine, string separatorLine)
    {
        if (!headerLine.Contains('|') || !separatorLine.Contains('|'))
            return false;
        var cells = SplitTableRow(separatorLine);
        return cells.Count > 0 && cells.All(c => TableSepCellRegex().IsMatch(c.Trim()));
    }

    private static List<string> SplitTableRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
            trimmed = trimmed[1..];
        if (trimmed.EndsWith('|'))
            trimmed = trimmed[..^1];
        return trimmed.Split('|').Select(c => c.Trim()).ToList();
    }

    private static string RenderInline(string raw)
    {
        // プレースホルダ制御文字（\u0001/\u0002）の事前除去で入力由来のプレースホルダ偽装を防止する
        var cleaned = raw.Replace("\u0001", string.Empty, StringComparison.Ordinal)
                         .Replace("\u0002", string.Empty, StringComparison.Ordinal);

        // インラインコードを先に保護しつつ全体を HTML エスケープする
        var codePlaceholders = new List<string>();
        var linkPlaceholders = new List<string>();
        var escaped = WebUtility.HtmlEncode(cleaned);

        escaped = InlineCodeRegex().Replace(escaped, m =>
        {
            var token = $"\u0001CODE{codePlaceholders.Count}\u0002";
            codePlaceholders.Add($"<code>{m.Groups[1].Value}</code>");
            return token;
        });

        // 安全なスキーム（http/https）のみのリンクをプレースホルダ保護する。
        // href 内の '*' や '~' が後続の太字/斜体/取り消し線変換で破壊・HTML崩れするのを防ぐ。
        escaped = LinkRegex().Replace(escaped, m =>
        {
            var formattedLabel = ApplyEmphasis(m.Groups[1].Value);
            var urlDecoded = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            if (Uri.TryCreate(urlDecoded, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                var safeHref = WebUtility.HtmlEncode(uri.AbsoluteUri);
                var token = $"\u0001LINK{linkPlaceholders.Count}\u0002";
                linkPlaceholders.Add($"<a href=\"{safeHref}\" target=\"_blank\" rel=\"noopener noreferrer\">{formattedLabel}</a>");
                return token;
            }
            return formattedLabel;
        });

        // 太字・斜体・取り消し線
        escaped = ApplyEmphasis(escaped);

        for (var idx = 0; idx < linkPlaceholders.Count; idx++)
            escaped = escaped.Replace($"\u0001LINK{idx}\u0002", linkPlaceholders[idx], StringComparison.Ordinal);

        for (var idx = 0; idx < codePlaceholders.Count; idx++)
            escaped = escaped.Replace($"\u0001CODE{idx}\u0002", codePlaceholders[idx], StringComparison.Ordinal);

        return escaped;
    }

    private static string ApplyEmphasis(string text)
    {
        text = BoldRegex().Replace(text, "<strong>$1</strong>");
        text = ItalicRegex().Replace(text, "<em>$1</em>");
        text = StrikeRegex().Replace(text, "<del>$1</del>");
        return text;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^(-{3,}|\*{3,}|_{3,})$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*[-*+]\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UnorderedListRegex();

    [GeneratedRegex(@"^\s*\d+\.\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^:?-{3,}:?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TableSepCellRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"\*\*([^*]+)\*\*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"(?<!\*)\*([^*]+)\*(?!\*)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ItalicRegex();

    [GeneratedRegex(@"~~([^~]+)~~", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StrikeRegex();
}
