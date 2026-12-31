using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsDock.Core;

/// <summary>Reads the URL representations commonly supplied by browsers during a drag.</summary>
internal static class WebLinkDrop
{
    public static readonly string[] Formats =
    ["UniformResourceLocatorW", "UniformResourceLocator", "text/x-moz-url", "text/uri-list", "UnicodeText", "Text", "HTML Format"];
    const int MaxBytes = 64 * 1024;
    static readonly Regex Href = new(@"<a\b[^>]*?\s+href\s*=\s*(?:""([^""]+)""|'([^']+)'|([^\s>]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static bool TryRead(Func<string, object?> read, out string url)
    {
        url = "";
        foreach (string format in Formats)
        {
            string? text;
            try { text = AsText(read(format), format); }
            catch (Exception) { continue; } // Drag sources may decline or invalidate a stream.
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (format == "HTML Format")
            {
                try
                {
                    foreach (Match match in Href.Matches(text))
                    {
                        string href = match.Groups[1].Success ? match.Groups[1].Value
                            : match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
                        if (TryUrl(WebUtility.HtmlDecode(href), out url)) return true;
                    }
                }
                catch (RegexMatchTimeoutException) { }
            }
            else
            {
                string first = text.TrimStart('\uFEFF', '\0', ' ', '\t', '\r', '\n').Split(['\r', '\n', '\0'], 2)[0];
                if (format == "text/uri-list")
                    first = text.Split(['\r', '\n', '\0'], StringSplitOptions.RemoveEmptyEntries)
                        .Select(line => line.Trim()).FirstOrDefault(line => !line.StartsWith('#')) ?? "";
                if (TryUrl(first, out url)) return true;
            }
        }
        return false;
    }

    static bool TryUrl(string text, out string url)
    {
        url = "";
        text = text.Trim();
        if (!(text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
              || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))) return false;
        return WebApps.TryNormalizeUrl(text, out url);
    }

    static string? AsText(object? value, string format)
    {
        if (value is string text) return text.Length <= MaxBytes ? text : null;
        if (value is not Stream stream || !stream.CanRead) return null;
        long position = stream.CanSeek ? stream.Position : 0;
        try
        {
            if (stream.CanSeek) stream.Position = 0;
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[4096];
            while (buffer.Length <= MaxBytes)
            {
                int count = stream.Read(chunk, 0, chunk.Length);
                if (count == 0) break;
                buffer.Write(chunk, 0, count);
            }
            if (buffer.Length > MaxBytes) return null;
            var encoding = format is "UniformResourceLocatorW" or "text/x-moz-url" or "UnicodeText"
                ? Encoding.Unicode : Encoding.UTF8;
            return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }
        finally { if (stream.CanSeek) stream.Position = position; }
    }
}
