using System.Globalization;
using System.Text;

namespace DiffUtils;

/// <summary>
/// The locale model used by GNU diffutils: LC_CTYPE selects the multibyte
/// encoding and character classes, LC_COLLATE the name ordering. UTF-8 and
/// the single-byte charmaps covered by <see cref="LocaleSbcs"/> are
/// supported; other multibyte encodings fall back to C behavior.
/// </summary>
public static class Locale
{
    static Locale()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Chars = BuildChars();
        Space = BuildTable(LocaleSbcs.Space, IsAsciiSpace);
        Print = BuildTable(LocaleSbcs.Print, IsPrintCore);
        Width = BuildWidth();
        Lower = BuildLower();
    }

    // Register the code-page provider before any field probes an encoding.
    // Static field initializers run before the static constructor body.
    private static readonly bool CodePagesRegistered = RegisterCodePages();

    private static bool RegisterCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return true;
    }

    /// <summary>Effective LC_CTYPE value (LC_ALL, LC_CTYPE, LANG, then C).</summary>
    public static readonly string Ctype = Resolve("LC_CTYPE");

    /// <summary>Effective LC_COLLATE value (LC_ALL, LC_COLLATE, LANG, then C).</summary>
    public static readonly string Collate = Resolve("LC_COLLATE");

    /// <summary>True when LC_CTYPE selects UTF-8.</summary>
    public static readonly bool Utf8 = IsUtf8Name(Ctype);

    public static readonly Encoding? Multibyte = DetectMultibyte(Ctype);

    /// <summary>Strict variant used to detect invalid input sequences.</summary>
    private static readonly Encoding? MultibyteStrict = CreateStrict(Multibyte);

    private static Encoding? CreateStrict(Encoding? encoding)
    {
        if (encoding == null)
            return null;
        try
        {
            return Encoding.GetEncoding(encoding.CodePage,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static bool IsUnicodeText => Utf8 || Multibyte != null;

    /// <summary>Canonical single-byte charmap name, or null for C/UTF-8.</summary>
    public static readonly string? SbcsName = DetectSbcsName(Ctype);

    /// <summary>Probed single-byte table, when this charmap has one.</summary>
    internal static readonly LocaleSbcs.Data? SbcsData =
        SbcsName == null ? null : LocaleSbcs.Get(SbcsName);

    /// <summary>A .NET encoding for single-byte charmaps without probed data.</summary>
    public static readonly Encoding? SbcsEncoding = DetectSbcsEncoding(SbcsName);

    /// <summary>True when bytes are characters in a single-byte charmap.</summary>
    public static bool HasSbcs => SbcsName != null;

    /// <summary>True when the LC_COLLATE locale uses plain byte ordering.</summary>
    public static bool CollationIsByteOrder => Collation == null;

    private static readonly CompareInfo? Collation = BuildCollation();

    private static CompareInfo? BuildCollation()
    {
        if (IsCName(Collate))
            return null;

        string name = Collate;
        int at = name.IndexOf('@');
        string? modifier = null;
        if (at >= 0)
        {
            modifier = name[(at + 1)..];
            name = name[..at];
        }
        int dot = name.IndexOf('.');
        if (dot >= 0)
            name = name[..dot];
        if (name.Length == 0 || name is "C" or "POSIX")
            return null;

        string[] parts = name.Split('_');
        string lang = parts[0];
        string region = parts.Length > 1 ? parts[1] : "";
        string? script = modifier?.ToLowerInvariant() switch
        {
            "latin" => "Latn",
            "cyrillic" => "Cyrl",
            "devanagari" => "Deva",
            "adlam" => "Adlm",
            _ => null,
        };

        string languageTag = lang
            + (region.Length != 0 ? "-" + region : "");
        string scriptedTag = lang
            + (script != null ? "-" + script : "")
            + (region.Length != 0 ? "-" + region : "");

        foreach (string candidate in new[] { scriptedTag, languageTag, lang })
        {
            try
            {
                return CultureInfo.GetCultureInfo(candidate).CompareInfo;
            }
            catch (CultureNotFoundException)
            {
            }
        }
        return null;
    }

    /// <summary>
    /// Compare directory names with LC_COLLATE: strcoll for hard locales,
    /// plain UTF-8 byte order for C/POSIX/C.UTF-8.
    /// </summary>
    public static int CompareNames(string a, string b)
    {
        CompareInfo? ci = Collation;
        if (ci == null)
            return CompareCodePoints(a, b);
        return ci.Compare(a, b, CompareOptions.None);
    }

    /// <summary>
    /// UTF-8 byte order, which is code point order, unlike ordinal UTF-16 order.
    /// </summary>
    private static int CompareCodePoints(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            int ca = CodePointAt(a, ref i);
            int cb = CodePointAt(b, ref j);
            if (ca != cb)
                return ca < cb ? -1 : 1;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    private static int CodePointAt(string s, ref int i)
    {
        char c = s[i++];
        if (char.IsHighSurrogate(c) && i < s.Length && char.IsLowSurrogate(s[i]))
            return char.ConvertToUtf32(c, s[i++]);
        return c;
    }

    /// <summary>
    /// mbscasecmp: lowercase in LC_CTYPE and compare. For single-byte
    /// locales this is the byte-wise locale mapping; otherwise Unicode
    /// simple case folding.
    /// </summary>
    public static int CompareCase(string a, string b)
    {
        if (!HasSbcs)
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

        byte[] ea = Encode(a);
        byte[] eb = Encode(b);
        int n = Math.Min(ea.Length, eb.Length);
        for (int i = 0; i < n; i++)
        {
            int x = ToLower(ea[i]);
            int y = ToLower(eb[i]);
            if (x != y)
                return x < y ? -1 : 1;
        }
        return ea.Length.CompareTo(eb.Length);
    }

    private static readonly char[] Chars;
    private static readonly bool[] Space;
    private static readonly bool[] Print;
    private static readonly int[] Width;
    private static readonly byte[] Lower;
    private static readonly Dictionary<int, byte>? Reverse = BuildReverse();

    private static string Resolve(string category)
    {
        string? v = Environment.GetEnvironmentVariable("LC_ALL");
        if (string.IsNullOrEmpty(v))
            v = Environment.GetEnvironmentVariable(category);
        if (string.IsNullOrEmpty(v))
            v = Environment.GetEnvironmentVariable("LANG");
        return string.IsNullOrEmpty(v) ? "C" : v;
    }

    private static string CodesetName(string locale)
    {
        int at = locale.IndexOf('@');
        string bare = at >= 0 ? locale[..at] : locale;
        int dot = bare.IndexOf('.');
        if (dot >= 0 && dot + 1 < bare.Length)
            return bare[(dot + 1)..];
        return LocaleCodesets.Default(locale) ?? LocaleCodesets.Default(bare) ?? "";
    }

    private static bool IsUtf8Name(string locale)
    {
        string cs = CodesetName(locale);
        return cs.Equals("UTF-8", StringComparison.OrdinalIgnoreCase)
            || cs.Equals("UTF8", StringComparison.OrdinalIgnoreCase);
    }

    private static bool DetectAscii(string locale)
    {
        if (locale is "C" or "POSIX")
            return true;
        string cs = CodesetName(locale);
        return cs.Length == 0
            || cs.Equals("ANSI_X3.4-1968", StringComparison.OrdinalIgnoreCase)
            || cs.Equals("US-ASCII", StringComparison.OrdinalIgnoreCase)
            || cs.Equals("ASCII", StringComparison.OrdinalIgnoreCase);
    }

    private static string? DetectSbcsName(string locale)
    {
        if (IsUtf8Name(locale) || DetectAscii(locale))
            return null;
        string cs = CodesetName(locale);
        if (cs.Length == 0 || IsMultibyteName(cs))
            return null;

        string canonical = NormalizeCharmap(cs);
        if (LocaleSbcs.Get(canonical) != null)
            return canonical;
        try
        {
            Encoding enc = Encoding.GetEncoding(NormalizeEncodingName(cs));
            return IsSingleByteEncoding(enc) ? canonical : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Encoding? DetectMultibyte(string locale)
    {
        if (IsUtf8Name(locale) || DetectAscii(locale))
            return null;
        string cs = CodesetName(locale);
        if (!IsMultibyteName(cs))
            return null;
        try
        {
            return Encoding.GetEncoding(NormalizeEncodingName(cs));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Encoding? DetectSbcsEncoding(string? name)
    {
        if (name == null || LocaleSbcs.Get(name) != null)
            return null;
        try
        {
            Encoding enc = Encoding.GetEncoding(NormalizeEncodingName(name));
            return IsSingleByteEncoding(enc) ? enc : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string NormalizeCharmap(string name)
    {
        string upper = name.ToUpperInvariant();
        return upper switch
        {
            "CP1251" => "CP1251",
            "TIS620" or "TIS-620" => "TIS-620",
            "ISO8859-1" or "ISO_8859-1" => "ISO-8859-1",
            _ => upper,
        };
    }

    private static string NormalizeEncodingName(string name)
    {
        if (name.StartsWith("CP", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(2), out int cp))
            return "windows-" + cp;
        if (name.Equals("TIS-620", StringComparison.OrdinalIgnoreCase))
            return "windows-874";
        if (name.Equals("SJIS", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CP932", StringComparison.OrdinalIgnoreCase))
            return "shift_jis";
        return name;
    }

    private static bool IsMultibyteName(string name) =>
        name.Equals("EUC-JP", StringComparison.OrdinalIgnoreCase)
        || name.Equals("EUC-KR", StringComparison.OrdinalIgnoreCase)
        || name.Equals("GB2312", StringComparison.OrdinalIgnoreCase)
        || name.Equals("GBK", StringComparison.OrdinalIgnoreCase)
        || name.Equals("GB18030", StringComparison.OrdinalIgnoreCase)
        || name.Equals("BIG5", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SHIFT_JIS", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SJIS", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CP932", StringComparison.OrdinalIgnoreCase);

    private static bool IsSingleByteEncoding(Encoding enc)
    {
        for (int b = 0; b < 256; b++)
        {
            if (enc.GetString(new[] { (byte)b }).Length != 1)
                return false;
        }
        for (int b = 0x80; b < 0x100; b++)
        {
            if (enc.GetString(new[] { (byte)b, (byte)0xA1 }).Length == 1)
                return false;
        }
        return true;
    }

    private static bool IsCName(string locale) =>
        locale is "C" or "POSIX"
        || locale.StartsWith("C.", StringComparison.Ordinal);

    private static char[] BuildChars()
    {
        var chars = new char[256];
        for (int b = 0; b < 256; b++)
        {
            if (SbcsData != null)
            {
                ushort u = SbcsData.ToUnicode[b];
                chars[b] = u == 0xFFFF ? (char)b : (char)u;
            }
            else if (SbcsEncoding != null)
            {
                chars[b] = SbcsEncoding.GetString(new[] { (byte)b })[0];
            }
            else
            {
                chars[b] = (char)b;
            }
        }
        return chars;
    }

    private static bool[] BuildTable(ushort bit, Func<byte, bool> fallback)
    {
        var table = new bool[256];
        for (int b = 0; b < 256; b++)
        {
            if (SbcsData != null)
                table[b] = (SbcsData.Masks[b] & bit) != 0;
            else if (SbcsEncoding != null)
                table[b] = fallback((byte)b);
            else
                table[b] = fallback((byte)b);
        }
        return table;
    }

    private static bool IsAsciiSpace(byte b) =>
        b is (byte)' ' or (byte)'\t' or (byte)'\n'
          or (byte)'\v' or (byte)'\f' or (byte)'\r';

    private static bool IsPrintCore(byte b)
    {
        if (SbcsData == null && SbcsEncoding == null)
            return b >= 0x20 && b < 0x7f;

        int c = Chars[b];
        if (c < 0x20 || c == 0x7f)
            return false;
        UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory((char)c);
        return cat != UnicodeCategory.Control
            && cat != UnicodeCategory.OtherNotAssigned
            && cat != UnicodeCategory.Surrogate;
    }

    private static int[] BuildWidth()
    {
        var width = new int[256];
        for (int b = 0; b < 256; b++)
        {
            if (SbcsData != null)
            {
                if ((SbcsData.Masks[b] & LocaleSbcs.Print) == 0)
                    continue;
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(Chars[b]);
                width[b] = cat is UnicodeCategory.Format
                    or UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.EnclosingMark ? 0 : 1;
                continue;
            }
            if (SbcsEncoding != null)
            {
                if (!Print[b])
                    continue;
                int w = Unicode.Width(Chars[b]);
                width[b] = w < 0 ? 0 : w;
                continue;
            }
            // In the C locale MSYS gives C1 controls and soft hyphen no width;
            // glibc counts every byte from 0x80 up as one column.
            width[b] = b < 0x80
                ? (b >= 0x20 && b < 0x7f ? 1 : 0)
                : (OperatingSystem.IsWindows() && (b < 0xa0 || b == 0xad) ? 0 : 1);
        }
        return width;
    }

    private static byte[] BuildLower()
    {
        var lower = new byte[256];
        for (int b = 0; b < 256; b++)
        {
            if (SbcsData == null && SbcsEncoding == null)
            {
                lower[b] = b >= (byte)'A' && b <= (byte)'Z' ? (byte)(b + 32) : (byte)b;
                continue;
            }

            char c = Chars[b];
            char l = char.ToLowerInvariant(c);
            if (l == c)
            {
                lower[b] = (byte)b;
                continue;
            }
            lower[b] = TryEncodeChar(l, out byte e) ? e : (byte)b;
        }
        return lower;
    }

    private static Dictionary<int, byte>? BuildReverse()
    {
        if (SbcsData == null)
            return null;
        var map = new Dictionary<int, byte>(256);
        for (int b = 0; b < 256; b++)
        {
            ushort u = SbcsData.ToUnicode[b];
            if (u != 0xFFFF && !map.ContainsKey(u))
                map[u] = (byte)b;
        }
        return map;
    }

    private static bool TryEncodeChar(char c, out byte value)
    {
        if (Reverse != null)
            return Reverse.TryGetValue(c, out value);
        if (SbcsEncoding != null)
        {
            byte[] bytes = SbcsEncoding.GetBytes(new[] { c });
            if (bytes.Length == 1)
            {
                value = bytes[0];
                return true;
            }
        }
        value = 0;
        return false;
    }

    /// <summary>Decode one byte as a character in the LC_CTYPE codeset.</summary>
    public static int Char(byte b) => HasSbcs ? Chars[b] : b;

    public static bool IsSpace(byte b) => Space[b];

    public static bool IsPrint(byte b) => Print[b];

    public static int DisplayWidth(byte b) => Width[b];

    public static byte ToLower(byte b) => Lower[b];

    /// <summary>Encode text in the LC_CTYPE codeset (UTF-8 for C).</summary>
    public static byte[] Encode(string s)
    {
        if (Multibyte != null)
            return Multibyte.GetBytes(s);
        if (SbcsData == null && SbcsEncoding == null)
            return Encoding.UTF8.GetBytes(s);

        var bytes = new List<byte>(s.Length);
        foreach (char c in s)
        {
            if (TryEncodeChar(c, out byte b))
                bytes.Add(b);
            else
                bytes.Add((byte)'?');
        }
        return bytes.ToArray();
    }

    /// <summary>
    /// The byte-level rendering of a pattern for the regex engine. For a
    /// single-byte locale the pattern is encoded in the charmap and then
    /// treated as one Latin-1 character per byte, matching the same view of
    /// the input line. Multibyte and UTF-8 patterns stay as Unicode text and
    /// the input line is decoded the same way.
    /// </summary>
    public static string PatternText(string s)
    {
        if (Utf8 || Multibyte != null)
            return s;
        byte[] bytes = HasSbcs ? Encode(s) : Encoding.UTF8.GetBytes(s);
        return Encoding.Latin1.GetString(bytes);
    }

    /// <summary>Decode a line for regex matching.</summary>
    public static string DecodeLine(ReadOnlySpan<byte> line)
    {
        if (Multibyte != null)
            return Multibyte.GetString(line);
        if (Utf8)
            return Encoding.UTF8.GetString(line);
        return Encoding.Latin1.GetString(line);
    }

    public static Mcel ScanEncoded(ReadOnlySpan<byte> data, int pos)
    {
        if (Utf8)
            return Unicode.Scan(data, pos);
        if (Multibyte == null || pos >= data.Length)
            return new Mcel(data.Length == 0 ? '\n' : data[pos], 0, 1);

        // The shortest valid prefix is exactly one character: lead bytes of
        // these encodings are not valid on their own.
        for (int len = 1; len <= 4 && pos + len <= data.Length; len++)
        {
            try
            {
                string s = (MultibyteStrict ?? Multibyte).GetString(data.Slice(pos, len));
                if (s.Length == 0)
                    continue;
                int ch = s.Length >= 2
                    ? char.ConvertToUtf32(s[0], s[1])
                    : s[0];
                return new Mcel(ch, 0, len);
            }
            catch (DecoderFallbackException)
            {
            }
        }
        return new Mcel(0, data[pos], 1);
    }

    public static Mcel ScanEncoded(byte[] data, int pos, int limit)
        => ScanEncoded(data.AsSpan(0, limit), pos);

    /// <summary>Encoding used for console text output.</summary>
    public static Encoding TextEncoding
    {
        get
        {
            if (Multibyte != null)
                return Multibyte;
            if (SbcsEncoding != null)
                return SbcsEncoding;
            if (SbcsName != null)
            {
                try
                {
                    return Encoding.GetEncoding(NormalizeEncodingName(SbcsName));
                }
                catch (ArgumentException)
                {
                    // No managed encoding for this charmap; the stream path
                    // (Locale.Encode) still produces the right bytes.
                }
            }
            return new UTF8Encoding(false);
        }
    }

    /// <summary>Class bits for a POSIX character class, or 0 if unknown.</summary>
    public static ushort ClassBit(string name) => name switch
    {
        "alpha" => LocaleSbcs.Alpha,
        "alnum" => LocaleSbcs.Alnum,
        "upper" => LocaleSbcs.Upper,
        "lower" => LocaleSbcs.Lower,
        "space" => LocaleSbcs.Space,
        "blank" => LocaleSbcs.Blank,
        "print" => LocaleSbcs.Print,
        "graph" => LocaleSbcs.Graph,
        "punct" => LocaleSbcs.Punct,
        "cntrl" => LocaleSbcs.Cntrl,
        "digit" => LocaleSbcs.Digit,
        "xdigit" => LocaleSbcs.XDigit,
        _ => 0,
    };

    /// <summary>
    /// Character-class contents for a POSIX class over locale bytes (for use
    /// inside a bracket expression), or null when the locale has no probed
    /// single-byte table.
    /// </summary>
    public static string? ClassContent(string name)
    {
        if (SbcsData == null)
            return null;
        ushort bit = ClassBit(name);
        if (bit == 0)
            return null;

        var sb = new StringBuilder(256);
        for (int b = 0; b < 256; b++)
        {
            if ((SbcsData.Masks[b] & bit) != 0)
                sb.Append("\\u").Append(b.ToString("x4", CultureInfo.InvariantCulture));
        }
        return sb.Length == 0 ? "\\uffff" : sb.ToString();
    }
}
