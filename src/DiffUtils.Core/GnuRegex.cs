// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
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
internal sealed class GnuRegex
{
    public static readonly TimeSpan BacktrackingTimeout = TimeSpan.FromSeconds(2);

    private readonly Regex? _regex;

    public GnuRegex(string pattern)
    {
        pattern = Locale.PatternText(pattern);
        int groupCount = CountGroups(pattern);
        string translated = Translate(pattern, groupCount, out bool needsBacktracking);
        _regex = Compile(translated, needsBacktracking);
    }

    private static Regex Compile(string translated, bool needsBacktracking)
    {
        if (!needsBacktracking)
        {
            try
            {
                return new Regex(translated,
                                 RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
            }
            catch (NotSupportedException)
            {
                // The pattern needs the backtracking engine after all.
            }
            catch (RegexParseException ex)
            {
                throw new GnuRegexException(MapError(ex));
            }
        }
        try
        {
            return new Regex(translated, RegexOptions.CultureInvariant, BacktrackingTimeout);
        }
        catch (RegexParseException ex)
        {
            throw new GnuRegexException(MapError(ex));
        }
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
                                sb.Append($"(?<!{Word()})(?={Word()})");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case '>':
                                sb.Append($"(?<={Word()})(?!{Word()})");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'b':
                                sb.Append($"(?:(?<={Word()})(?!{Word()})"
                                          + $"|(?<!{Word()})(?={Word()}))");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'B':
                                sb.Append($"(?:(?<={Word()})(?={Word()})"
                                          + $"|{NotMidPair()}(?<!{Word()})(?!{Word()}))");
                                canRepeat = false;
                                backtracking = true;
                                lastWasStar = false;
                                break;
                            case 'w':
                                Literal(Word());
                                break;
                            case 'W':
                                Literal(NotWord());
                                break;
                            case 's':
                                Literal(Space(false));
                                break;
                            case 'S':
                                Literal(Space(true));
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
                        sb.Append(AstralClasses
                            ? "(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[^\n\uFFFF\uDC00-\uDFFF])"
                            : "(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[^\n\uFFFF])");
                        canRepeat = true;
                    }
                    else if (AstralClasses && char.IsSurrogatePair(p, i))
                    {
                        Literal($"(?:{p.AsSpan(i, 2)})");
                        i++;
                    }
                    else
                    {
                        Literal(c.ToString());
                    }
                    i++;
                    break;
            }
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
        => Glibc ? TranslateGlibcBracket(p, start, sb) : TranslateWindowsBracket(p, start, sb);

    private static int TranslateWindowsBracket(string p, int start, StringBuilder sb)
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

    private static GnuRegexException UnmatchedBracket() => new("Unmatched [, [^, [:, [., or [=");
    private static GnuRegexException InvalidRangeEnd() => new("Invalid range end");
    private static GnuRegexException InvalidCollation() => new("Invalid collation character");

    private enum ElementKind { Char, Class, Equivalence, Symbol }

    private readonly record struct Element(ElementKind Kind, int Char, string Name);

    // glibc keeps at most 31 bytes of a [:name:], [.name.] or [=name=].
    private const int BracketNameMax = 32;

    /// <summary>
    /// Parse a bracket expression one element at a time, as glibc regcomp
    /// does, so that errors are found in the same order and with the same
    /// text. Without collation rules (C and C.UTF-8) a range endpoint or
    /// collating element must be a single byte.
    /// </summary>
    private static int TranslateGlibcBracket(string p, int start, StringBuilder sb)
    {
        int i = start + 1;
        bool negated = i < p.Length && p[i] == '^';
        if (negated) i++;
        if (i >= p.Length)
            throw new GnuRegexException("Invalid regular expression");

        var content = new StringBuilder();
        var astral = new List<(int Lo, int Hi)>();
        bool first = true;
        while (true)
        {
            Element element = ParseElement(p, ref i, first);
            first = false;

            Element? end = null;
            if (element.Kind is not (ElementKind.Class or ElementKind.Equivalence))
            {
                if (i >= p.Length)
                    throw UnmatchedBracket();
                if (p[i] == '-')
                {
                    if (i + 1 >= p.Length)
                        throw UnmatchedBracket();
                    if (p[i + 1] != ']')
                    {
                        i++;
                        end = ParseElement(p, ref i, true);
                    }
                }
            }

            if (end is Element last)
            {
                if (last.Kind is ElementKind.Class or ElementKind.Equivalence)
                    throw InvalidRangeEnd();
                int lo = CollatingValue(element);
                int hi = CollatingValue(last);
                if (lo > hi)
                    throw InvalidRangeEnd();
                AddRange(content, astral, lo, hi);
            }
            else if (element.Kind == ElementKind.Class)
            {
                var (units, members) = ClassParts(element.Name);
                content.Append(units);
                astral.AddRange(members);
            }
            else
            {
                int c = element.Kind == ElementKind.Char
                    ? element.Char
                    : SingleCollatingChar(element.Name);
                AddRange(content, astral, c, c);
            }

            if (i >= p.Length)
                throw UnmatchedBracket();
            if (p[i] == ']')
                break;
        }

        if (negated)
            content.Append("\\uffff");
        sb.Append(Class(content.ToString(), astral, negated));
        return i + 1;
    }

    private static Element ParseElement(string p, ref int i, bool acceptHyphen)
    {
        int len = char.IsSurrogatePair(p, i) ? 2 : 1;
        int c = char.ConvertToUtf32(p.Substring(i, len), 0);
        if (IsMultibyte(c))
        {
            i += len;
            return new Element(ElementKind.Char, c, "");
        }
        if (c == '[' && i + 1 < p.Length && p[i + 1] is '.' or '=' or ':')
            return ParseBracketName(p, ref i);

        i++;
        // A '-' that does not start a range may only come last.
        if (c == '-' && !acceptHyphen && (i >= p.Length || p[i] != ']'))
            throw InvalidRangeEnd();
        return new Element(ElementKind.Char, c, "");
    }

    private static Element ParseBracketName(string p, ref int i)
    {
        char delimiter = p[i + 1];
        i += 2;
        if (i >= p.Length)
            throw UnmatchedBracket();

        var name = new StringBuilder();
        int bytes = 0;
        while (true)
        {
            int len = char.IsSurrogatePair(p, i) ? 2 : 1;
            string ch = p.Substring(i, len);
            int size = ByteLength(ch);
            if (bytes + size > BracketNameMax)
                throw UnmatchedBracket();
            i += len;
            if (i >= p.Length)
                throw UnmatchedBracket();
            if (ch[0] == delimiter && p[i] == ']')
                break;
            name.Append(ch);
            bytes += size;
        }
        i++;

        ElementKind kind = delimiter switch
        {
            ':' => ElementKind.Class,
            '=' => ElementKind.Equivalence,
            _ => ElementKind.Symbol,
        };
        return new Element(kind, 0, name.ToString());
    }

    private static bool IsMultibyte(int c) => ByteLength(char.ConvertFromUtf32(c)) > 1;

    // Outside multibyte locales the pattern holds one character per byte.
    private static int ByteLength(string s)
        => Locale.IsUnicodeText ? Locale.EncodeCharset(s).Length : s.Length;

    private static int CollatingValue(Element element)
    {
        if (element.Kind == ElementKind.Symbol)
            return SingleCollatingChar(element.Name);
        if (Locale.CollationIsByteOrder && IsMultibyte(element.Char))
            throw InvalidCollation();
        return element.Char;
    }

    /// <summary>
    /// The character named by [.NAME.] or [=NAME=]. Without collation rules
    /// glibc accepts a single byte only; elsewhere a single character
    /// stands for itself.
    /// </summary>
    private static int SingleCollatingChar(string name)
    {
        if (Locale.CollationIsByteOrder)
        {
            if (ByteLength(name) != 1)
                throw InvalidCollation();
            return name[0];
        }
        if (name.Length == 0 || name.Length != (char.IsSurrogatePair(name, 0) ? 2 : 1))
            throw InvalidCollation();
        return char.ConvertToUtf32(name, 0);
    }

    private static void AddRange(StringBuilder content, List<(int Lo, int Hi)> astral, int lo, int hi)
    {
        if (lo < FirstAstral)
            content.Append(Unit(lo, Math.Min(hi, 0xffff)));
        if (hi >= FirstAstral)
            astral.Add((Math.Max(lo, FirstAstral), hi));
    }

    private static string Unit(int lo, int hi) => lo == hi ? $"\\u{lo:x4}" : $"\\u{lo:x4}-\\u{hi:x4}";

    private static bool Glibc => Host.Settings.Flavor == Flavor.Glibc;

    // glibc classifies supplementary characters, which .NET classes never
    // match as they are surrogate pairs. MSYS has a 16-bit wchar_t and
    // classifies none of them.
    private static bool AstralClasses => Glibc && Locale.IsUnicodeText;

    private const int FirstAstral = 0x10000;
    private const int LastAstral = 0x10ffff;

    private static readonly ConcurrentDictionary<string, (string Units, (int Lo, int Hi)[] Astral)>
        GlibcClassCache = new();

    private static string Word()
    {
        var (units, astral) = ClassParts("alnum");
        return Class(units + "_", astral, false);
    }

    private static string NotWord()
    {
        var (units, astral) = ClassParts("alnum");
        return Class(units + "_", astral, true);
    }

    private static string Space(bool negated)
    {
        var (units, astral) = ClassParts("space");
        return Class(units, astral, negated);
    }

    private static string NotMidPair()
        => AstralClasses ? "(?!(?<=[\\ud800-\\udbff])[\\udc00-\\udfff])" : "";

    private static string Class(string content, IEnumerable<(int Lo, int Hi)> members, bool negated)
    {
        if (!AstralClasses)
            return negated ? $"[^{content}]" : $"[{content}]";

        var ranges = Merge(members);
        string units = negated ? $"[^{content}\\ud800-\\udfff]"
            : content.Length == 0 ? "" : $"[{content}]";
        string pairs = SurrogatePairs(negated ? Complement(ranges) : ranges);
        if (pairs.Length == 0)
            return units.Length == 0 ? "(?!)" : units;
        return units.Length == 0 ? $"(?:{pairs})" : $"(?:{units}|{pairs})";
    }

    private static (string Units, (int Lo, int Hi)[] Astral) ClassParts(string name)
    {
        if (AstralClasses)
            return GlibcClassCache.GetOrAdd(name, GlibcClass);
        // The glibc C locale has no C1 controls.
        if (Glibc && name == "cntrl" && Locale.ClassContent(name) == null)
            return ("\\x00-\\x1f\\x7f", []);
        return (PosixClass(name), []);
    }

    private static (string Units, (int Lo, int Hi)[] Astral) GlibcClass(string name)
    {
        Range[] table = name switch
        {
            "alpha" => GlibcClasses.Alpha,
            "upper" => GlibcClasses.Upper,
            "lower" => GlibcClasses.Lower,
            "digit" => GlibcClasses.Digit,
            "xdigit" => GlibcClasses.Xdigit,
            "space" => GlibcClasses.Space,
            "print" => GlibcClasses.Print,
            "graph" => GlibcClasses.Graph,
            "blank" => GlibcClasses.Blank,
            "cntrl" => GlibcClasses.Cntrl,
            "punct" => GlibcClasses.Punct,
            "alnum" => GlibcClasses.Alnum,
            _ => throw new GnuRegexException("Invalid character class name"),
        };
        var units = new StringBuilder();
        var astral = new List<(int Lo, int Hi)>();
        foreach (Range r in table)
            AddRange(units, astral, r.Start, r.End);
        return (units.ToString(), astral.ToArray());
    }

    private static List<(int Lo, int Hi)> Merge(IEnumerable<(int Lo, int Hi)> ranges)
    {
        var merged = new List<(int Lo, int Hi)>();
        foreach (var (lo, hi) in ranges.OrderBy(r => r.Lo))
        {
            if (merged.Count > 0 && lo <= merged[^1].Hi + 1)
                merged[^1] = (merged[^1].Lo, Math.Max(merged[^1].Hi, hi));
            else
                merged.Add((lo, hi));
        }
        return merged;
    }

    private static List<(int Lo, int Hi)> Complement(List<(int Lo, int Hi)> ranges)
    {
        var result = new List<(int Lo, int Hi)>();
        int next = FirstAstral;
        foreach (var (lo, hi) in ranges)
        {
            if (lo > next)
                result.Add((next, lo - 1));
            next = hi + 1;
        }
        if (next <= LastAstral)
            result.Add((next, LastAstral));
        return result;
    }

    private static string SurrogatePairs(List<(int Lo, int Hi)> ranges)
    {
        var partial = new SortedDictionary<int, List<(int Lo, int Hi)>>();
        var full = new List<(int Lo, int Hi)>();

        void Add(int high, int lowLo, int lowHi)
        {
            if (lowLo == 0xdc00 && lowHi == 0xdfff)
            {
                if (full.Count > 0 && full[^1].Hi + 1 == high)
                    full[^1] = (full[^1].Lo, high);
                else
                    full.Add((high, high));
                return;
            }
            if (!partial.TryGetValue(high, out var lows))
                partial[high] = lows = new List<(int Lo, int Hi)>();
            lows.Add((lowLo, lowHi));
        }

        foreach (var (lo, hi) in ranges)
        {
            int highLo = 0xd800 + ((lo - FirstAstral) >> 10);
            int highHi = 0xd800 + ((hi - FirstAstral) >> 10);
            int lowLo = 0xdc00 + ((lo - FirstAstral) & 0x3ff);
            int lowHi = 0xdc00 + ((hi - FirstAstral) & 0x3ff);
            if (highLo == highHi)
            {
                Add(highLo, lowLo, lowHi);
                continue;
            }
            Add(highLo, lowLo, 0xdfff);
            for (int h = highLo + 1; h < highHi; h++)
                Add(h, 0xdc00, 0xdfff);
            Add(highHi, 0xdc00, lowHi);
        }

        var sb = new StringBuilder();
        foreach (var (lo, hi) in full)
        {
            if (sb.Length > 0) sb.Append('|');
            sb.Append('[').Append(Unit(lo, hi)).Append("][\\udc00-\\udfff]");
        }
        foreach (var (high, lows) in partial)
        {
            if (sb.Length > 0) sb.Append('|');
            sb.Append($"\\u{high:x4}[");
            foreach (var (lo, hi) in lows)
                sb.Append(Unit(lo, hi));
            sb.Append(']');
        }
        return sb.ToString();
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

internal sealed class GnuRegexException : Exception
{
    public GnuRegexException(string message) : base(message)
    {
    }
}
