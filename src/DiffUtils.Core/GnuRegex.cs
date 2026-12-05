using System.Text;
using System.Text.RegularExpressions;

namespace DiffUtils;

/// <summary>
/// A small translator from GNU grep basic regular expressions (the syntax
/// used by diff's -I and -F, i.e. RE_SYNTAX_GREP) to .NET regular
/// expressions.  Matching is done on bytes interpreted as Latin-1 so that
/// ASCII classes behave as in the C locale.
///
/// Invalid patterns raise <see cref="GnuRegexException"/> whose message is
/// the text GNU's regex compiler reports, because diff prints it verbatim.
///
/// Patterns without back references or word anchors run on the linear-time
/// engine. The others need backtracking and get a match timeout, which
/// surfaces as <see cref="RegexMatchTimeoutException"/>.
/// </summary>
public sealed class GnuRegex
{
    public static readonly TimeSpan BacktrackingTimeout = TimeSpan.FromSeconds(2);

    private readonly Regex? _regex;

    public GnuRegex(string pattern)
    {
        pattern = Locale.PatternText(pattern);
        int groupCount = CountGroups(pattern);
        string translated = Translate(pattern, groupCount, out bool needsBacktracking);
        if (!needsBacktracking)
        {
            try
            {
                _regex = new Regex(translated,
                                   RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
                return;
            }
            catch (NotSupportedException)
            {
            }
        }
        _regex = new Regex(translated, RegexOptions.CultureInvariant, BacktrackingTimeout);
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public bool IsMatch(ReadOnlySpan<byte> line)
    {
        if (_regex is null) return false;
        if (Locale.Multibyte != null)
            return _regex.IsMatch(Locale.DecodeLine(line));
        if (!Locale.IsUnicodeText)
            return _regex.IsMatch(Locale.DecodeLine(line));

        string s;
        try
        {
            s = StrictUtf8.GetString(line);
        }
        catch (DecoderFallbackException)
        {
            s = DecodeLenient(line);
        }
        return _regex.IsMatch(s);
    }

    /// <summary>
    /// GNU's regex engine sees malformed bytes as characters that match
    /// neither "." nor any class, while structurally complete but invalid
    /// scalars (lone surrogates) decode to a wide character. U+FFFF stands in
    /// for the former; the translated pattern excludes it from "." and from
    /// negated classes.
    /// </summary>
    private static string DecodeLenient(ReadOnlySpan<byte> line)
    {
        var sb = new StringBuilder(line.Length);
        int p = 0;
        while (p < line.Length)
        {
            Mcel g = Unicode.Scan(line, p);
            if (!g.IsError)
            {
                sb.Append(char.ConvertFromUtf32(g.Ch));
                p += g.Len;
                continue;
            }

            if (line[p] == 0xED && p + 2 < line.Length
                && line[p + 1] >= 0xA0 && line[p + 1] <= 0xBF
                && (line[p + 2] & 0xC0) == 0x80)
            {
                int ch = ((line[p] & 0x0F) << 12)
                       | ((line[p + 1] & 0x3F) << 6)
                       | (line[p + 2] & 0x3F);
                sb.Append((char)ch);
                p += 3;
                continue;
            }

            sb.Append('\uFFFF');
            p++;
        }
        return sb.ToString();
    }

    private static int CountGroups(string p)
    {
        int count = 0;
        for (int i = 0; i < p.Length;)
        {
            if (p[i] == '\\')
            {
                if (i + 1 < p.Length && p[i + 1] == '(') count++;
                i += 2;
            }
            else if (p[i] == '[')
            {
                i = SkipBracket(p, i);
            }
            else
            {
                i++;
            }
        }
        return count;
    }

    private static int SkipBracket(string p, int start)
    {
        int i = start + 1;
        if (i < p.Length && p[i] == '^') i++;
        if (i < p.Length && p[i] == ']') i++;
        while (i < p.Length)
        {
            if (p[i] == ']') return i + 1;
            if (p[i] == '[' && i + 1 < p.Length
                && p[i + 1] is ':' or '.' or '=')
            {
                char close = p[i + 1] == ':' ? ':' : p[i + 1];
                int k = i + 2;
                while (k + 1 < p.Length && !(p[k] == close && p[k + 1] == ']'))
                    k++;
                if (k + 1 >= p.Length) return p.Length;
                i = k + 2;
                continue;
            }
            i++;
        }
        return p.Length;
    }

    private static string Translate(string p, int groupCount, out bool needsBacktracking)
    {
        var sb = new StringBuilder(p.Length + 8);
        int i = 0;
        bool canRepeat = false;
        bool lastWasStar = false;
        bool backtracking = false;
        // '^' is an anchor only at the start of the pattern or of a group or
        // alternative (POSIX basic syntax without RE_CONTEXT_INDEP_ANCHORS).
        bool anchorContext = true;

        void Literal(string escaped)
        {
            sb.Append(escaped);
            canRepeat = true;
            lastWasStar = false;
        }

        while (i < p.Length)
        {
            char c = p[i];
            bool atAnchorContext = anchorContext;
            anchorContext = false;
            switch (c)
            {
                case '\\':
                    {
                        i++;
                        if (i >= p.Length)
                            throw new GnuRegexException("Trailing backslash");
                        char e = p[i++];
                        switch (e)
                        {
                            case '(':
                                sb.Append('(');
                                canRepeat = false;
                                lastWasStar = false;
                                anchorContext = true;
                                break;
                            case ')':
                                if (groupCount == 0)
                                    throw new GnuRegexException("Unmatched ) or \\)");
                                sb.Append(')');
                                canRepeat = true;
                                lastWasStar = false;
                                break;
                            case '|':
                                sb.Append('|');
                                canRepeat = false;
                                lastWasStar = false;
                                anchorContext = true;
                                break;
                            case '{':
                                if (canRepeat)
                                    i = AppendInterval(p, i, sb);
                                else
                                    Literal("\\{");
                                canRepeat = true;
                                lastWasStar = false;
                                break;
                            case '+':
                            case '?':
                                if (canRepeat)
                                {
                                    sb.Append(e);
                                    lastWasStar = false;
                                }
                                else
                                {
                                    Literal(Regex.Escape(e.ToString()));
                                }
                                break;
                            case '*':
                                Literal("\\*");
                                break;
                            case '1':
                            case '2':
                            case '3':
                            case '4':
                            case '5':
                            case '6':
                            case '7':
                            case '8':
                            case '9':
                                if (e - '0' > groupCount)
                                    throw new GnuRegexException("Invalid back reference");
                                sb.Append('\\').Append(e);
                                canRepeat = true;
                                lastWasStar = false;
                                backtracking = true;
                                break;
                            case '<':
                                sb.Append($"(?<![{WordClass()}])(?=[{WordClass()}])");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case '>':
                                sb.Append($"(?<=[{WordClass()}])(?![{WordClass()}])");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'b':
                                sb.Append($"(?:(?<=[{WordClass()}])(?![{WordClass()}])"
                                          + $"|(?<![{WordClass()}])(?=[{WordClass()}]))");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'B':
                                sb.Append($"(?:(?<=[{WordClass()}])(?=[{WordClass()}])"
                                          + $"|(?<![{WordClass()}])(?![{WordClass()}]))");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'w':
                                Literal($"[{WordClass()}]");
                                break;
                            case 'W':
                                Literal($"[^{WordClass()}]");
                                break;
                            case 's':
                                Literal($"[{SpaceClass()}]");
                                break;
                            case 'S':
                                Literal($"[^{SpaceClass()}]");
                                break;
                            case '`':
                                sb.Append(@"\A");
                                canRepeat = false;
                                lastWasStar = false;
                                break;
                            case '\'':
                                sb.Append(@"\z");
                                canRepeat = false;
                                lastWasStar = false;
                                break;
                            default:
                                Literal(Regex.Escape(e.ToString()));
                                break;
                        }
                    }
                    break;

                case '[':
                    i = TranslateBracket(p, i, sb);
                    canRepeat = true;
                    lastWasStar = false;
                    break;

                case '*':
                    if (lastWasStar)
                    {
                        i++;
                    }
                    else if (canRepeat)
                    {
                        sb.Append('*');
                        lastWasStar = true;
                        i++;
                    }
                    else
                    {
                        Literal("\\*");
                        i++;
                    }
                    break;

                case '(':
                case ')':
                case '|':
                case '+':
                case '?':
                case '{':
                case '}':
                    Literal("\\" + c);
                    i++;
                    break;

                case '\n':
                    // RE_NEWLINE_ALT: a newline separates alternatives.
                    sb.Append('|');
                    canRepeat = false;
                    lastWasStar = false;
                    anchorContext = true;
                    i++;
                    break;

                case '^':
                    if (atAnchorContext)
                    {
                        sb.Append('^');
                        canRepeat = false;
                    }
                    else
                    {
                        Literal("\\^");
                    }
                    lastWasStar = false;
                    i++;
                    break;

                case '$':
                    if (i == p.Length - 1
                        || p[i + 1] == '\n'
                        || (p[i + 1] == '\\' && i + 2 < p.Length && p[i + 2] is ')' or '|'))
                    {
                        sb.Append('$');
                        canRepeat = false;
                    }
                    else
                    {
                        Literal("\\$");
                    }
                    lastWasStar = false;
                    i++;
                    break;

                default:
                    if (c == '.' && Locale.IsUnicodeText)
                    {
                        // One Unicode scalar rather than one UTF-16 unit.
                        // U+FFFF marks an undecodable byte and never matches.
                        sb.Append("(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[^\n\uFFFF])");
                        canRepeat = true;
                    }
                    else
                    {
                        Literal(c.ToString());
                    }
                    i++;
                    break;
            }
        }

        try
        {
            _ = new Regex(sb.ToString(), RegexOptions.CultureInvariant);
        }
        catch (RegexParseException ex)
        {
            throw new GnuRegexException(MapError(ex));
        }

        needsBacktracking = backtracking;
        return sb.ToString();
    }

    private static string MapError(RegexParseException ex) => ex.Error.ToString() switch
    {
        "UnterminatedBracket" => "Invalid regular expression",
        "InsufficientClosingParentheses" => "Unmatched ( or \\(",
        "TooManyClosingParentheses" => "Unmatched ) or \\)",
        "ReversedCharacterRange" => "Invalid range end",
        "ReversedQuantifierRange" => "Invalid content of \\{\\}",
        "InsufficientClosingBrace" or "MissingClosingBrace" =>
            "Invalid content of \\{\\}",
        "UndefinedNumberedReference" or "UndefinedNamedReference" =>
            "Invalid back reference",
        "UnrecognizedEscape" => "Trailing backslash",
        "UnterminatedComment" => "Unmatched ( or \\(",
        _ => "Invalid regular expression",
    };

    /// <summary>Translate \{...\} at P (just after the open brace).</summary>
    private static int AppendInterval(string p, int pos, StringBuilder sb)
    {
        int close = pos;
        while (close < p.Length)
        {
            if (p[close] == '\\')
            {
                if (close + 1 < p.Length && p[close + 1] == '}') break;
                close += 2;
            }
            else
            {
                close++;
            }
        }

        if (close >= p.Length)
            throw new GnuRegexException("Unmatched \\{");

        string content = p[pos..close];
        if (!IsValidInterval(content))
            throw new GnuRegexException("Invalid content of \\{\\}");

        // GNU allows an omitted lower bound (\{,n\}); .NET needs the zero.
        if (content.Length > 0 && content[0] == ',')
            content = "0" + content;
        sb.Append('{').Append(content).Append('}');
        return close + 2;
    }

    private static bool IsValidInterval(string s)
    {
        if (s.Length == 0) return false;
        int comma = -1;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == ',')
            {
                if (comma >= 0) return false;
                comma = i;
            }
            else if (s[i] < '0' || s[i] > '9')
            {
                return false;
            }
        }
        if (comma < 0) return s.Length > 0;
        // Either side may be omitted: \{,n\}, \{m,\}, and \{m,n\} are valid.
        return true;
    }

    private static int TranslateBracket(string p, int start, StringBuilder sb)
    {
        // Find the closing ']', allowing ']' as the first member and
        // skipping POSIX [::], [..] and [==] groups.
        int i = start + 1;
        if (i < p.Length && p[i] == '^') i++;
        if (i < p.Length && p[i] == ']') i++;
        while (i < p.Length)
        {
            if (p[i] == ']') break;
            if (p[i] == '[' && i + 1 < p.Length
                && p[i + 1] is ':' or '.' or '=')
            {
                char close = p[i + 1] == ':' ? ':' : p[i + 1];
                int k = i + 2;
                while (k + 1 < p.Length && !(p[k] == close && p[k + 1] == ']'))
                    k++;
                if (k + 1 >= p.Length) { i = p.Length; break; }
                i = k + 2;
                continue;
            }
            i++;
        }
        if (i >= p.Length)
            throw new GnuRegexException("Invalid regular expression");

        string body = p[(start + 1)..i];
        sb.Append('[');
        int j = 0;
        bool negated = body.StartsWith('^');
        if (negated) { sb.Append('^'); j = 1; }

        while (j < body.Length)
        {
            if (body[j] == '[' && j + 1 < body.Length && body[j + 1] == ':')
            {
                int end = body.IndexOf(":]", j + 2, StringComparison.Ordinal);
                if (end >= 0)
                {
                    string name = body[(j + 2)..end];
                    sb.Append(PosixClass(name));
                    j = end + 2;
                    continue;
                }
            }

            char c = body[j];
            if (c == '\\')
            {
                // Backslash is an ordinary character inside a bracket expression.
                sb.Append("\\\\");
                j++;
            }
            else if (c == ']')
            {
                sb.Append("\\]");
                j++;
            }
            else if (c is '[' or '^')
            {
                sb.Append('\\').Append(c);
                j++;
            }
            else
            {
                sb.Append(c);
                j++;
            }
        }

        if (negated)
            sb.Append("\\uffff");
        sb.Append(']');
        return i + 1;
    }

    private static string WordClass()
    {
        string? local = Locale.ClassContent("alnum");
        if (local != null)
            return local + "_";
        return Locale.IsUnicodeText ? "\\p{L}\\p{N}_" : "A-Za-z0-9_";
    }

    private static string SpaceClass()
    {
        string? local = Locale.ClassContent("space");
        if (local != null)
            return local;
        return Locale.IsUnicodeText
            ? "\\x09\\x0b\\x0c\\x0d\\x20\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000"
            : " \\t\\n\\r\\f\\v";
    }

    private static string PosixClass(string name)
    {
        string? local = Locale.ClassContent(name);
        if (local != null)
            return local;
        return name switch
        {
            "alpha" => Locale.IsUnicodeText ? "\\p{L}" : "A-Za-z",
            "digit" => "0-9",
            "alnum" => Locale.IsUnicodeText ? "\\p{L}\\p{N}" : "A-Za-z0-9",
            "upper" => Locale.IsUnicodeText ? "\\p{Lu}" : "A-Z",
            "lower" => Locale.IsUnicodeText ? "\\p{Ll}" : "a-z",
            "space" => Locale.IsUnicodeText
                ? "\\x09\\x0b\\x0c\\x0d\\x20\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000"
                : " \\t\\n\\r\\f\\v",
            "blank" => Locale.IsUnicodeText
                ? "\\x09\\x20\\u00a0\\u1680\\u2000-\\u200a\\u202f\\u205f\\u3000"
                : " \\t",
            "punct" => Locale.IsUnicodeText
                ? "\\p{P}\\p{S}"
                : "!-/:-@\\[-`{-~",
            "xdigit" => "0-9A-Fa-f",
            "cntrl" => "\\p{Cc}",
            "print" => Locale.IsUnicodeText
                ? "\\p{L}\\p{M}\\p{N}\\p{P}\\p{S}\\p{Zs}"
                : "\\x20-\\x7e",
            "graph" => Locale.IsUnicodeText
                ? "\\p{L}\\p{M}\\p{N}\\p{P}\\p{S}"
                : "\\x21-\\x7e",
            _ => throw new GnuRegexException("Invalid character class name"),
        };
    }
}

public sealed class GnuRegexException : Exception
{
    public GnuRegexException(string message) : base(message)
    {
    }
}
