using System.Net;
using System.Text;

namespace FbExpert.Udr.Html;

/// <summary>
/// Options de nettoyage. Toutes les suppressions optionnelles sont désactivées par
/// défaut : les liens et images sûrs sont conservés, les tableaux/listes/titres aussi.
/// Les éléments dangereux (scripts, styles, iframes, formulaires, gestionnaires
/// d'événements, URL javascript:/data:…) sont toujours supprimés.
/// </summary>
public sealed record HtmlSanitizeOptions(
    bool SuppressImages = false,
    bool SuppressLinks = false,
    bool SuppressTables = false,
    bool SuppressLists = false,
    bool SuppressHeadings = false,
    bool TextOnly = false);

/// <summary>
/// Nettoyage HTML « HTML 3/4 » : conserve une liste blanche de balises de structure,
/// supprime scripts, styles, liens/images dangereux, formulaires, gestionnaires
/// d'événements et attributs de présentation, déroule les balises inconnues en
/// gardant leur texte.
/// </summary>
public static class HtmlSanitizer
{
    /// <summary>Nombre maximal de chiffres acceptés pour <c>colspan</c>/<c>rowspan</c>.</summary>
    internal const int MaxCellSpanDigits = 3;

    /// <summary>Balises de structure conservées (liste blanche « HTML 3/4 »).</summary>
    internal static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "p", "br", "hr", "b", "strong", "i", "em", "u", "s", "strike", "del", "ins",
        "sub", "sup", "small", "big", "blockquote", "q", "cite", "code", "pre", "kbd",
        "samp", "var", "tt", "ul", "ol", "li", "dl", "dt", "dd", "h1", "h2", "h3",
        "h4", "h5", "h6", "table", "caption", "thead", "tbody", "tfoot", "tr", "th",
        "td", "div", "span", "center", "address", "abbr", "acronym"
    };

    /// <summary>Balises sans contenu ni fermeture en HTML (<c>br</c>, <c>hr</c>).</summary>
    internal static readonly HashSet<string> VoidTags = new(StringComparer.Ordinal)
    {
        "br", "hr"
    };

    /// <summary>
    /// Balises inline qui ne servent à rien vides : elles sont retirées quand leur
    /// contenu a disparu (par exemple <c>&lt;i class="flag"&gt;&lt;/i&gt;</c> après
    /// suppression des images/liens). Les cellules et blocs structurants sont exclus.
    /// </summary>
    internal static readonly HashSet<string> InlineRemovableTags = new(StringComparer.Ordinal)
    {
        "b", "strong", "i", "em", "u", "s", "strike", "del", "ins", "sub", "sup",
        "small", "big", "span", "q", "cite", "code", "kbd", "samp", "var", "tt",
        "abbr", "acronym"
    };

    internal static readonly HashSet<string> UnwrappedTags = new(StringComparer.Ordinal)
    {
        "font", "section", "article", "header", "footer", "main", "nav", "aside",
        "figure", "figcaption", "details", "summary", "time", "mark"
    };

    internal static readonly HashSet<string> TableTags = new(StringComparer.Ordinal)
    {
        "table", "caption", "thead", "tbody", "tfoot", "tr", "th", "td"
    };

    internal static readonly HashSet<string> ListTags = new(StringComparer.Ordinal)
    {
        "ul", "ol", "li", "dl", "dt", "dd"
    };

    internal static readonly HashSet<string> HeadingTags = new(StringComparer.Ordinal)
    {
        "h1", "h2", "h3", "h4", "h5", "h6"
    };

    internal static readonly HashSet<string> VoidDroppedTags = new(StringComparer.Ordinal)
    {
        "meta", "link", "base", "input", "area", "source", "track", "frame"
    };

    // Le contenu de ces éléments est supprimé avec la balise.
    internal static readonly HashSet<string> DroppedElements = new(StringComparer.Ordinal)
    {
        "script", "style", "noscript", "iframe", "object", "embed", "applet", "svg",
        "math", "form", "select", "textarea", "button", "option", "optgroup", "video",
        "audio", "canvas", "map", "frameset", "template", "xml", "head",
        "title", "meta", "link", "base", "input", "area", "source", "track"
    };

    /// <summary>
    /// Nettoie une chaîne HTML complète (pratique pour les tests). Le module UDR, lui,
    /// utilise <see cref="HtmlStreamSanitizer"/> pour traiter les BLOB par segments.
    /// </summary>
    public static string Clean(string html, HtmlSanitizeOptions? options = null)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        // Une seule implémentation : le sanitizer incrémental. Il gère aussi la
        // suppression des balises inline vides et les fragments HTML incomplets.
        var output = new StringBuilder(html.Length);
        var sanitizer = new HtmlStreamSanitizer(options, text => output.Append(text));
        sanitizer.Write(html.AsSpan());
        sanitizer.Flush();
        return output.ToString();
    }

    internal static bool IsSuppressed(string tag, HtmlSanitizeOptions options)
        => (options.SuppressTables && TableTags.Contains(tag))
           || (options.SuppressLists && ListTags.Contains(tag))
           || (options.SuppressHeadings && HeadingTags.Contains(tag));

    /// <summary>
    /// Balises qui séparent deux blocs de texte : une espace est insérée à leur place
    /// pour éviter « A » + « lien » → « Alien ».
    /// </summary>
    private static readonly HashSet<string> BlockSeparatorTags = new(StringComparer.Ordinal)
    {
        "p", "div", "br", "hr", "li", "ul", "ol", "dl", "dt", "dd", "table", "caption",
        "thead", "tbody", "tfoot", "tr", "th", "td", "h1", "h2", "h3", "h4", "h5", "h6",
        "blockquote", "pre", "section", "article", "header", "footer", "main", "nav", "aside"
    };

    /// <summary>
    /// Extrait le texte d'un HTML déjà nettoyé : toutes les balises sont retirées, les
    /// entités décodées et les blancs normalisés. Une espace sépare les blocs, pour ne
    /// pas coller deux mots que des balises séparaient.
    /// </summary>
    public static string ToPlainText(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(html.Length);
        var index = 0;

        while (index < html.Length)
        {
            var current = html[index];

            if (current == '<')
            {
                var end = html.IndexOf('>', index + 1);
                if (end < 0)
                {
                    break;
                }

                var start = index + 1;
                if (start < end && html[start] == '/')
                {
                    start++;
                }

                var name = ParseTagName(html, start, end);
                if (name.Length > 0 && BlockSeparatorTags.Contains(name))
                {
                    builder.Append(' ');
                }

                index = end + 1;
                continue;
            }

            builder.Append(current);
            index++;
        }

        var decoded = WebUtility.HtmlDecode(builder.ToString());
        var text = new StringBuilder(decoded.Length);
        var pendingSpace = false;

        foreach (var character in decoded)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && text.Length > 0)
            {
                text.Append(' ');
            }

            pendingSpace = false;
            text.Append(character);
        }

        return text.ToString();
    }

    internal static bool StartsWith(string text, int index, string value)
        => index + value.Length <= text.Length
           && string.CompareOrdinal(text, index, value, 0, value.Length) == 0;

    internal static bool IsNameStart(char c)
        => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    internal static bool IsNameChar(char c)
        => IsNameStart(c)
           || c is >= '0' and <= '9' or '-' or '_' or ':' or '.';

    internal static string ParseTagName(string html, int start, int end)
    {
        var i = start;

        while (i < end && IsNameChar(html[i]))
        {
            i++;
        }

        if (i == start)
        {
            return string.Empty;
        }

        return html[start..i].ToLowerInvariant();
    }

    /// <summary>Index du '>' de fin, en ignorant les '>' entre guillemets.</summary>
    internal static int FindTagEnd(string html, int start)
    {
        var quote = '\0';

        for (var i = start; i < html.Length; i++)
        {
            var c = html[i];

            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    internal static string? GetAttribute(string html, int start, int end, string wanted)
    {
        var i = start;

        while (i < end)
        {
            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i >= end || html[i] == '/' || html[i] == '>')
            {
                break;
            }

            var nameStart = i;

            while (i < end && (char.IsLetterOrDigit(html[i]) || html[i] is '-' or '_' or ':'))
            {
                i++;
            }

            if (i == nameStart)
            {
                i++;
                continue;
            }

            var name = html[nameStart..i];

            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i >= end || html[i] != '=')
            {
                continue;
            }

            i++;
            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            var quote = '\0';

            if (i < end && html[i] is '"' or '\'')
            {
                quote = html[i++];
            }

            var valueStart = i;

            if (quote != '\0')
            {
                while (i < end && html[i] != quote)
                {
                    i++;
                }
            }
            else
            {
                while (i < end && !char.IsWhiteSpace(html[i]) && html[i] != '>')
                {
                    i++;
                }
            }

            var value = html[valueStart..i];

            if (quote != '\0' && i < end)
            {
                i++;
            }

            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    internal static bool IsSafeUrl(string url, bool allowMailto)
    {
        var decoded = WebUtility.HtmlDecode(url).Trim();

        if (decoded.Length == 0)
        {
            return false;
        }

        var normalized = new string(decoded.Where(c => !char.IsControl(c)).ToArray());
        var lower = normalized.ToLowerInvariant();

        if (lower.StartsWith("javascript:", StringComparison.Ordinal)
            || lower.StartsWith("vbscript:", StringComparison.Ordinal)
            || lower.StartsWith("data:", StringComparison.Ordinal)
            || lower.StartsWith("file:", StringComparison.Ordinal))
        {
            return false;
        }

        if (lower.StartsWith('#')
            || lower.StartsWith('/')
            || lower.StartsWith("./", StringComparison.Ordinal)
            || lower.StartsWith("../", StringComparison.Ordinal)
            || lower.StartsWith('?'))
        {
            return true;
        }

        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                   || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                   || (allowMailto && uri.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase));
        }

        // Une valeur contenant un schéma non reconnu est refusée ; sinon URL relative.
        var colon = normalized.IndexOf(':');
        var slash = normalized.IndexOfAny(new[] { '/', '?', '#' });

        return colon < 0 || (slash >= 0 && slash < colon);
    }

    internal static string EscapeAttribute(string value)
    {
        var builder = new StringBuilder(value.Length + 8);

        foreach (var c in value)
        {
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    internal static void AppendCellAttributes(StringBuilder output, string html, int start, int end)
    {
        var i = start;

        while (i < end)
        {
            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i >= end || html[i] == '/' || html[i] == '>')
            {
                break;
            }

            var nameStart = i;

            while (i < end && (char.IsLetterOrDigit(html[i]) || html[i] is '-' or '_' or ':'))
            {
                i++;
            }

            if (i == nameStart)
            {
                i++;
                continue;
            }

            var name = html[nameStart..i];

            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            if (i >= end || html[i] != '=')
            {
                continue;
            }

            i++;
            while (i < end && char.IsWhiteSpace(html[i]))
            {
                i++;
            }

            var quote = '\0';

            if (i < end && html[i] is '"' or '\'')
            {
                quote = html[i++];
            }

            var valueStart = i;

            if (quote != '\0')
            {
                while (i < end && html[i] != quote)
                {
                    i++;
                }
            }
            else
            {
                while (i < end && !char.IsWhiteSpace(html[i]) && html[i] != '>')
                {
                    i++;
                }
            }

            var value = html[valueStart..i];

            if (quote != '\0' && i < end)
            {
                i++;
            }

            if (!name.Equals("colspan", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("rowspan", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (value.Length is 0 or > MaxCellSpanDigits || !value.All(char.IsAsciiDigit))
            {
                continue;
            }

            output.Append(' ')
                .Append(name.ToLowerInvariant())
                .Append("=\"")
                .Append(value)
                .Append('"');
        }
    }
}

/// <summary>
/// Version incrémentale du nettoyeur : accepte des fragments de texte (segments BLOB),
/// conserve l'état des balises ouvertes et des éléments dangereux à ignorer. Le résultat
/// est écrit au fur et à mesure, sans charger la page complète en mémoire.
/// </summary>
public sealed class HtmlStreamSanitizer
{
    /// <summary>
    /// Marge conservée en fin de tampon quand une balise à ignorer n'est pas encore
    /// refermée : elle couvre le nom de la balise (<c>&lt;/script&gt;</c>) réparti sur
    /// deux segments.
    /// </summary>
    private const int SkipTailMargin = 16;

    private readonly HtmlSanitizeOptions _options;
    private readonly Action<string> _write;
    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _inlineBuffer = new();
    private readonly Stack<OpenElement> _openTags = new();
    private string? _skipTag;
    private bool _finished;

    /// <summary>Balise ouverte suivie pour savoir si elle a reçu du contenu.</summary>
    private sealed class OpenElement
    {
        public OpenElement(string tag, bool inline, int bufferStart, bool committed)
        {
            Tag = tag;
            Inline = inline;
            BufferStart = bufferStart;
            Committed = committed;
        }

        public string Tag { get; }

        /// <summary>Balise inline différée (candidate à la suppression si vide).</summary>
        public bool Inline { get; }

        /// <summary>Position de la balise dans le tampon inline différé.</summary>
        public int BufferStart { get; }

        public bool Committed { get; set; }
    }

    public HtmlStreamSanitizer(HtmlSanitizeOptions? options, Action<string> write)
    {
        _options = options ?? new HtmlSanitizeOptions();
        _write = write ?? throw new ArgumentNullException(nameof(write));
    }

    /// <summary>Alimente le nettoyeur avec un fragment de texte (segment de BLOB décodé).</summary>
    public void Write(ReadOnlySpan<char> chars)
    {
        if (_finished)
        {
            throw new InvalidOperationException("Le sanitizer est déjà terminé.");
        }

        _pending.Append(chars);
        Process(final: false);
    }

    /// <summary>
    /// Termine le flux : écrit le texte en attente, jette un tampon inline resté vide et
    /// referme les balises encore ouvertes (fragment incomplet).
    /// </summary>
    public void Flush()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        Process(final: true);

        if (_pending.Length > 0)
        {
            _write(_pending.ToString());
            _pending.Clear();
        }

        // Une balise inline restée ouverte sans contenu (ou seulement des blancs)
        // n'a jamais été écrite : on jette le tampon différé.
        _inlineBuffer.Clear();

        // Un fragment tronqué reste exploitable : on referme les balises encore
        // ouvertes, de la plus interne à la plus externe.
        CloseOpenTags();
    }

    /// <summary>Referme les balises autorisées laissées ouvertes par un fragment incomplet.</summary>
    private void CloseOpenTags()
    {
        while (_openTags.Count > 0)
        {
            var element = _openTags.Pop();

            // Une balise inline vide n'a pas été écrite : inutile de la fermer.
            if (element.Inline && !element.Committed)
            {
                continue;
            }

            _write($"</{element.Tag}>");
        }
    }

    private void Process(bool final)
    {
        while (_pending.Length > 0)
        {
            if (_skipTag is { } skip)
            {
                var skipped = FindClosingTag(_pending.ToString(), skip);

                if (skipped < 0)
                {
                    if (final)
                    {
                        _pending.Clear();
                    }
                    else
                    {
                        KeepTail(skip.Length + SkipTailMargin);
                    }

                    return;
                }

                _pending.Remove(0, skipped);
                _skipTag = null;
                continue;
            }

            var text = _pending.ToString();
            var lt = text.IndexOf('<');

            if (lt < 0)
            {
                WriteText(text);
                _pending.Clear();
                return;
            }

            if (lt > 0)
            {
                WriteText(text[..lt]);
                _pending.Remove(0, lt);
                continue;
            }

            if (HtmlSanitizer.StartsWith(text, 0, "<!--"))
            {
                var endComment = text.IndexOf("-->", 4, StringComparison.Ordinal);

                if (endComment < 0)
                {
                    if (final)
                    {
                        _pending.Clear();
                    }

                    return;
                }

                _pending.Remove(0, endComment + 3);
                continue;
            }

            if (text.Length < 2)
            {
                if (final)
                {
                    WriteText("&lt;");
                    _pending.Clear();
                }

                return;
            }

            var next = text[1];

            if (next is '!' or '?')
            {
                var end = text.IndexOf('>', 2);

                if (end < 0)
                {
                    if (final)
                    {
                        _pending.Clear();
                    }

                    return;
                }

                _pending.Remove(0, end + 1);
                continue;
            }

            if (next == '/')
            {
                var end = HtmlSanitizer.FindTagEnd(text, 2);

                if (end < 0)
                {
                    if (final)
                    {
                        WriteText("&lt;");
                        WriteText(text[1..]);
                        _pending.Clear();
                    }

                    return;
                }

                var name = HtmlSanitizer.ParseTagName(text, 2, end);
                CloseTag(name);
                _pending.Remove(0, end + 1);
                continue;
            }

            if (!HtmlSanitizer.IsNameStart(next))
            {
                WriteText("&lt;");
                _pending.Remove(0, 1);
                continue;
            }

            var tagEnd = HtmlSanitizer.FindTagEnd(text, 1);

            if (tagEnd < 0)
            {
                if (final)
                {
                    WriteText("&lt;");
                    WriteText(text[1..]);
                    _pending.Clear();
                }

                return;
            }

            var tag = HtmlSanitizer.ParseTagName(text, 1, tagEnd);

            if (tag.Length == 0)
            {
                WriteText("&lt;");
                _pending.Remove(0, 1);
                continue;
            }

            var tagText = text[..(tagEnd + 1)];

            if (tag == "a")
            {
                var link = BuildLink(tagText);

                if (link is not null)
                {
                    OpenInline("a", link);
                }

                _pending.Remove(0, tagEnd + 1);
                continue;
            }

            if (tag == "img")
            {
                var image = BuildImage(tagText);

                if (image is not null)
                {
                    WriteContent(image);
                }

                _pending.Remove(0, tagEnd + 1);
                continue;
            }

            if (HtmlSanitizer.VoidDroppedTags.Contains(tag))
            {
                _pending.Remove(0, tagEnd + 1);
                continue;
            }

            if (HtmlSanitizer.DroppedElements.Contains(tag))
            {
                if (!IsSelfClosing(tagText))
                {
                    _skipTag = tag;
                }

                _pending.Remove(0, tagEnd + 1);
                continue;
            }

            if (HtmlSanitizer.UnwrappedTags.Contains(tag)
                || HtmlSanitizer.IsSuppressed(tag, _options))
            {
                _pending.Remove(0, tagEnd + 1);
                continue;
            }

            if (HtmlSanitizer.AllowedTags.Contains(tag))
            {
                var builder = new StringBuilder(tagText.Length + 8);
                builder.Append('<').Append(tag);

                if (tag is "td" or "th")
                {
                    HtmlSanitizer.AppendCellAttributes(
                        builder,
                        tagText,
                        1 + tag.Length,
                        tagEnd);
                }

                builder.Append('>');
                var opening = builder.ToString();

                if (HtmlSanitizer.VoidTags.Contains(tag))
                {
                    WriteContent(opening);
                }
                else if (HtmlSanitizer.InlineRemovableTags.Contains(tag))
                {
                    OpenInline(tag, opening);
                }
                else
                {
                    WriteBlock(tag, opening);
                }
            }

            _pending.Remove(0, tagEnd + 1);
        }
    }

    private void CloseTag(string name)
    {
        if (name == "a")
        {
            if (_options.SuppressLinks)
            {
                return;
            }
        }
        else if (!HtmlSanitizer.AllowedTags.Contains(name)
                 || HtmlSanitizer.VoidTags.Contains(name)
                 || HtmlSanitizer.IsSuppressed(name, _options))
        {
            return;
        }

        if (!_openTags.TryPeek(out var top) || top.Tag != name)
        {
            return;
        }

        // Balise inline jamais alimentée : on annule son ouverture et les blancs
        // éventuellement accumulés depuis.
        if (top.Inline && !top.Committed)
        {
            _inlineBuffer.Length = top.BufferStart;
            _openTags.Pop();
            return;
        }

        CommitPendingInline();
        _write($"</{name}>");
        _openTags.Pop();
    }

    /// <summary>Écrit du texte, en différant les blancs tant que la balise inline parente est vide.</summary>
    private void WriteText(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (_inlineBuffer.Length > 0)
        {
            if (IsWhiteSpace(text))
            {
                _inlineBuffer.Append(text);
                return;
            }

            CommitPendingInline();
        }

        _write(text);
    }

    /// <summary>Écrit un contenu non textuel (balise void, image) : il rend les parents non vides.</summary>
    private void WriteContent(string html)
    {
        CommitPendingInline();
        _write(html);
    }

    /// <summary>Écrit une balise structurante (div, p, td…) et l'empile comme non inline.</summary>
    private void WriteBlock(string tag, string opening)
    {
        CommitPendingInline();
        _write(opening);
        _openTags.Push(new OpenElement(tag, inline: false, bufferStart: 0, committed: true));
    }

    /// <summary>Ouvre une balise inline sans l'écrire tant qu'elle n'a pas de contenu.</summary>
    private void OpenInline(string tag, string opening)
    {
        _openTags.Push(new OpenElement(
            tag,
            inline: true,
            bufferStart: _inlineBuffer.Length,
            committed: false));
        _inlineBuffer.Append(opening);
    }

    /// <summary>Écrit les ouvertures inline différées et les marque comme ayant du contenu.</summary>
    private void CommitPendingInline()
    {
        if (_inlineBuffer.Length == 0)
        {
            return;
        }

        foreach (var element in _openTags)
        {
            if (element.Inline)
            {
                element.Committed = true;
            }
        }

        _write(_inlineBuffer.ToString());
        _inlineBuffer.Clear();
    }

    private static bool IsWhiteSpace(string text)
    {
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    private string? BuildLink(string tagText)
    {
        if (_options.SuppressLinks)
        {
            return null;
        }

        var href = HtmlSanitizer.GetAttribute(tagText, 2, tagText.Length - 1, "href");

        if (href is null || !HtmlSanitizer.IsSafeUrl(href, allowMailto: true))
        {
            return null;
        }

        return $"<a href=\"{HtmlSanitizer.EscapeAttribute(href)}\">";
    }

    private string? BuildImage(string tagText)
    {
        if (_options.SuppressImages)
        {
            return null;
        }

        var src = HtmlSanitizer.GetAttribute(tagText, 2, tagText.Length - 1, "src");

        if (src is null || !HtmlSanitizer.IsSafeUrl(src, allowMailto: false))
        {
            return null;
        }

        var builder = new StringBuilder();
        builder.Append("<img src=\"").Append(HtmlSanitizer.EscapeAttribute(src)).Append('"');

        var alt = HtmlSanitizer.GetAttribute(tagText, 2, tagText.Length - 1, "alt");

        if (!string.IsNullOrEmpty(alt))
        {
            builder.Append(" alt=\"").Append(HtmlSanitizer.EscapeAttribute(alt)).Append('"');
        }

        return builder.Append('>').ToString();
    }

    private static bool IsSelfClosing(string tagText)
        => tagText.Length >= 2 && tagText[^2] == '/';

    private static int FindClosingTag(string text, string tag)
    {
        var search = "</" + tag;
        var index = 0;

        while (index < text.Length)
        {
            var found = text.IndexOf(search, index, StringComparison.OrdinalIgnoreCase);

            if (found < 0)
            {
                return -1;
            }

            var after = found + search.Length;

            if (after >= text.Length
                || char.IsWhiteSpace(text[after])
                || text[after] == '>')
            {
                var end = HtmlSanitizer.FindTagEnd(text, after);
                return end < 0 ? -1 : end + 1;
            }

            index = found + 2;
        }

        return -1;
    }

    private void KeepTail(int length)
    {
        if (_pending.Length > length)
        {
            _pending.Remove(0, _pending.Length - length);
        }
    }
}
/// <summary>
/// Résolution des noms de jeux de caractères Firebird vers les encodages .NET.
///
/// <para>
/// Le module demande <c>NONE</c> à Firebird (octets bruts) : la conversion est donc de
/// sa responsabilité. Les noms acceptés sont ceux de Firebird : <c>UTF8</c>,
/// <c>WIN1250…1258</c>, <c>ISO8859_x</c>, <c>KOI8R/U</c>, <c>BIG_5</c>, <c>SJIS</c>,
/// <c>EUCJ</c>, <c>GB_2312</c>, <c>ASCII</c>, <c>NONE</c>/<c>OCTETS</c> (Latin-1).
/// </para>
/// </summary>
public static class CharsetResolver
{
    /// <summary>Préfixe Firebird des jeux ISO-8859 (le numéro suit).</summary>
    private const string IsoPrefix = "ISO8859_";

    static CharsetResolver()
    {
        // Les pages de code Windows/ISO ne sont pas dans .NET par défaut.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Résout un nom de jeu Firebird ; un nom inconnu est confié à .NET.</summary>
    public static Encoding Resolve(string name)
    {
        var upper = name.Trim().ToUpperInvariant();

        if (upper.StartsWith(IsoPrefix, StringComparison.Ordinal))
        {
            return Encoding.GetEncoding("iso-8859-" + upper[IsoPrefix.Length..]);
        }

        return upper switch
        {
            "UTF8" or "UTF-8" or "UNICODE_FSS" => Encoding.UTF8,
            "NONE" or "OCTETS" => Encoding.Latin1,
            "ASCII" => Encoding.ASCII,
            "ISO8859_1" or "ISO-8859-1" => Encoding.Latin1,
            "WIN1250" => Encoding.GetEncoding("windows-1250"),
            "WIN1251" => Encoding.GetEncoding("windows-1251"),
            "WIN1252" => Encoding.GetEncoding("windows-1252"),
            "WIN1253" => Encoding.GetEncoding("windows-1253"),
            "WIN1254" => Encoding.GetEncoding("windows-1254"),
            "WIN1255" => Encoding.GetEncoding("windows-1255"),
            "WIN1256" => Encoding.GetEncoding("windows-1256"),
            "WIN1257" => Encoding.GetEncoding("windows-1257"),
            "WIN1258" => Encoding.GetEncoding("windows-1258"),
            "KOI8R" => Encoding.GetEncoding("koi8-r"),
            "KOI8U" => Encoding.GetEncoding("koi8-u"),
            "BIG_5" => Encoding.GetEncoding("big5"),
            "SJIS" => Encoding.GetEncoding("shift_jis"),
            "EUCJ" => Encoding.GetEncoding("euc-jp"),
            "GB_2312" => Encoding.GetEncoding("gb2312"),
            _ => Encoding.GetEncoding(name)
        };
    }
}
