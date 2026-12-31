using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ComicDeck.Core.Archives;

/// <summary>
/// Pure helpers for extracting ordered raster image references from EPUB XHTML/HTML documents,
/// detecting non-font encryption in META-INF/encryption.xml, and stripping HTML from summaries.
/// </summary>
public static partial class EpubPageExtractor
{
    private const int MaxXmlCharacters = 5_000_000;

    // Standard EPUB font obfuscation algorithms are NOT DRM and must not block reading.
    private static readonly HashSet<string> FontObfuscationAlgorithms = new(StringComparer.OrdinalIgnoreCase)
    {
        "http://www.idpf.org/2008/embedding",
        "http://ns.adobe.com/pdf/enc#RC"
    };

    private static readonly XmlReaderSettings StrictXmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxXmlCharacters,
        CheckCharacters = false,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true
    };

    private static readonly XmlReaderSettings LenientXhtmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        MaxCharactersInDocument = MaxXmlCharacters,
        CheckCharacters = false,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true
    };

    /// <summary>
    /// Extracts unique archive-relative image paths referenced by an EPUB XHTML/HTML document,
    /// preserving document order.
    /// </summary>
    public static IReadOnlyList<string> ExtractImagePaths(string xhtmlContent, string documentArchivePath)
    {
        if (string.IsNullOrWhiteSpace(xhtmlContent))
            return [];

        var rawRefs = TryExtractWithXmlReader(xhtmlContent) ?? ExtractWithRegexFallback(xhtmlContent);
        if (rawRefs.Count == 0)
            return [];

        var results = new List<string>(rawRefs.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawRefs)
        {
            var resolved = ResolveRelativePath(documentArchivePath, raw);
            if (resolved is not null && seen.Add(resolved))
                results.Add(resolved);
        }

        return results;
    }

    /// <summary>
    /// Resolves a relative URI reference found inside <paramref name="documentArchivePath"/>
    /// to a normalized archive path. Returns null for empty, data:, or external URLs.
    /// </summary>
    public static string? ResolveRelativePath(string documentArchivePath, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return null;

        var trimmed = WebUtility.HtmlDecode(reference).Trim();
        if (trimmed.Length == 0)
            return null;

        // Skip fragment-only refs, data URIs, and remote URLs (http:, https:, mailto:, etc.).
        if (trimmed.StartsWith('#') || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return null;

        if (HasUriScheme(trimmed))
            return null;

        var cutoff = trimmed.IndexOfAny(['#', '?']);
        if (cutoff >= 0)
            trimmed = trimmed[..cutoff];

        if (trimmed.Length == 0)
            return null;

        trimmed = SafeUnescape(trimmed).Replace('\\', '/');

        string combined;
        if (trimmed.StartsWith('/'))
        {
            combined = trimmed;
        }
        else
        {
            var normalizedDoc = NormalizePath(documentArchivePath);
            var lastSlash = normalizedDoc.LastIndexOf('/');
            var baseDir = lastSlash >= 0 ? normalizedDoc[..lastSlash] : string.Empty;
            combined = baseDir.Length > 0 ? $"{baseDir}/{trimmed}" : trimmed;
        }

        var normalized = NormalizePath(combined);
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>
    /// Normalizes an archive path to forward slashes, collapsing "." and ".." segments and
    /// stripping any leading slash.
    /// </summary>
    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(parts.Length);

        foreach (var part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                continue;
            }
            stack.Add(part);
        }

        return string.Join('/', stack);
    }

    /// <summary>
    /// Inspects META-INF/encryption.xml and returns true if any entry uses encryption other
    /// than standard EPUB font obfuscation.
    /// </summary>
    public static bool IsEncryptedContentPresent(string encryptionXml)
    {
        if (string.IsNullOrWhiteSpace(encryptionXml))
            return false;

        try
        {
            using var reader = XmlReader.Create(new StringReader(encryptionXml), StrictXmlSettings);
            var doc = XDocument.Load(reader);
            var root = doc.Root;
            if (root is null) return false;

            foreach (var encryptedData in root.Descendants().Where(e =>
                         e.Name.LocalName.Equals("EncryptedData", StringComparison.OrdinalIgnoreCase)))
            {
                var method = encryptedData.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("EncryptionMethod", StringComparison.OrdinalIgnoreCase));
                var algorithm = method?.Attribute("Algorithm")?.Value?.Trim();

                if (algorithm is not null && FontObfuscationAlgorithms.Contains(algorithm))
                    continue;

                var cipherRef = encryptedData.Descendants().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("CipherReference", StringComparison.OrdinalIgnoreCase));
                var uri = cipherRef?.Attribute("URI")?.Value?.Trim();
                if (!string.IsNullOrEmpty(uri))
                    return true;
            }

            return false;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    /// <summary>Strips HTML/XHTML markup and decodes entities into clean plain text.</summary>
    public static string StripHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var text = ScriptOrStyleRegex().Replace(html, " ");
        text = BlockBreakRegex().Replace(text, "\n");
        text = TagRegex().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = HorizontalWhitespaceRegex().Replace(text, " ");
        text = MultipleNewlinesRegex().Replace(text, "\n\n");
        return text.Trim();
    }

    private static List<string>? TryExtractWithXmlReader(string xhtmlContent)
    {
        try
        {
            var refs = new List<string>();
            using var reader = XmlReader.Create(new StringReader(xhtmlContent), LenientXhtmlSettings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;

                var localName = reader.LocalName;
                if (localName.Equals("img", StringComparison.OrdinalIgnoreCase))
                {
                    AddIfPresent(refs, reader.GetAttribute("src"));
                }
                else if (localName.Equals("image", StringComparison.OrdinalIgnoreCase))
                {
                    // SVG 2 uses href; SVG 1.1 / EPUB 2/3 wrappers commonly use xlink:href.
                    var href = reader.GetAttribute("href")
                               ?? reader.GetAttribute("href", "http://www.w3.org/1999/xlink")
                               ?? reader.GetAttribute("xlink:href");
                    AddIfPresent(refs, href);
                }
                else if (localName.Equals("object", StringComparison.OrdinalIgnoreCase))
                {
                    AddIfPresent(refs, reader.GetAttribute("data"));
                }
            }

            return refs;
        }
        catch (XmlException)
        {
            // Fall back to regex scanning for HTML5 or entity-heavy documents (e.g., &nbsp;).
            return null;
        }
    }

    private static List<string> ExtractWithRegexFallback(string html)
    {
        var cleaned = CommentRegex().Replace(html, string.Empty);
        cleaned = ScriptOrStyleRegex().Replace(cleaned, string.Empty);

        var refs = new List<string>();
        foreach (Match tag in MediaTagRegex().Matches(cleaned))
        {
            var name = tag.Groups["name"].Value;
            var attrs = tag.Groups["attrs"].Value;

            string? value = null;
            if (name.Equals("img", StringComparison.OrdinalIgnoreCase))
                value = FindAttribute(attrs, "src");
            else if (name.Equals("image", StringComparison.OrdinalIgnoreCase))
                value = FindAttribute(attrs, "href") ?? FindAttribute(attrs, "xlink:href");
            else if (name.Equals("object", StringComparison.OrdinalIgnoreCase))
                value = FindAttribute(attrs, "data");

            AddIfPresent(refs, value);
        }

        return refs;
    }

    private static string? FindAttribute(string attributes, string targetName)
    {
        foreach (Match match in AttributeRegex().Matches(attributes))
        {
            if (match.Groups["name"].Value.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                return match.Groups["dq"].Success ? match.Groups["dq"].Value
                     : match.Groups["sq"].Success ? match.Groups["sq"].Value
                     : match.Groups["uq"].Value;
        }

        return null;
    }

    private static void AddIfPresent(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            list.Add(value);
    }

    private static bool HasUriScheme(string value)
    {
        var colon = value.IndexOf(':');
        if (colon <= 0) return false;

        // Treat single-letter prefixes only if followed by a known scheme; otherwise reject RFC 3986 schemes.
        var scheme = value[..colon];
        if (!char.IsAsciiLetter(scheme[0])) return false;

        for (var i = 1; i < scheme.Length; i++)
        {
            var c = scheme[i];
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '-' && c != '.')
                return false;
        }

        return true;
    }

    private static string SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptOrStyleRegex();

    [GeneratedRegex(@"<(br|/?p|/?div|/?li)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreakRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Singleline)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[^\S\r\n]+")]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"(\r?\n\s*){2,}")]
    private static partial Regex MultipleNewlinesRegex();

    [GeneratedRegex(@"<(?<name>img|image|object)\b(?<attrs>[^>]*?)/?>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex MediaTagRegex();

    [GeneratedRegex(@"(?<name>[a-zA-Z_:][\w:.-]*)\s*=\s*(?:""(?<dq>[^""]*)""|'(?<sq>[^']*)'|(?<uq>[^\s""'=<>`]+))", RegexOptions.Singleline)]
    private static partial Regex AttributeRegex();
}
