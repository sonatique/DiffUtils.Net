// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace DiffUtils;

/// <summary>
/// The locale model used by GNU diffutils: LC_CTYPE selects the multibyte
/// encoding and character classes, LC_COLLATE the name ordering. UTF-8 and
/// the single-byte charmaps covered by <see cref="LocaleSbcs"/> are
/// supported; other multibyte encodings fall back to C behavior.
/// </summary>
internal static class Locale
{
    private static LocaleState State => Host.LocaleState;

    public static string Ctype => State.Ctype;
    public static string Collate => State.Collate;
    public static bool Utf8 => State.Utf8;
    public static Encoding? Multibyte => State.Multibyte;
    public static bool IsUnicodeText => State.IsUnicodeText;
    public static string? SbcsName => State.SbcsName;
    public static Encoding? SbcsEncoding => State.SbcsEncoding;
    public static bool HasSbcs => State.HasSbcs;
    public static bool CollationIsByteOrder => State.CollationIsByteOrder;
    public static int CompareNames(string a, string b) => State.CompareNames(a, b);
    public static int CompareCase(string a, string b) => State.CompareCase(a, b);
    public static int Char(byte b) => State.Char(b);
    public static bool IsSpace(byte b) => State.IsSpace(b);
    public static bool IsPrint(byte b) => State.IsPrint(b);
    public static int DisplayWidth(byte b) => State.DisplayWidth(b);
    public static byte ToLower(byte b) => State.ToLower(b);
    public static byte[] Encode(string s) => State.Encode(s);
    public static byte[] EncodeCharset(string s) => State.EncodeCharset(s);
    public static bool KeepsBytes => State.KeepsBytes;
    public static char RawByte(byte b) => LocaleState.RawByte(b);
    public static string PatternText(string s) => State.PatternText(s);
    public static string DecodeLine(ReadOnlySpan<byte> line) => State.DecodeLine(line);
    public static Mcel ScanEncoded(ReadOnlySpan<byte> data, int pos) => State.ScanEncoded(data, pos);
    public static Mcel ScanEncoded(byte[] data, int pos, int limit) => State.ScanEncoded(data, pos, limit);
    public static Encoding TextEncoding => State.TextEncoding;
    public static ushort ClassBit(string name) => LocaleState.ClassBit(name);
    public static string? ClassContent(string name) => State.ClassContent(name);
}

internal sealed class LocaleState
{
    static LocaleState()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private readonly HostSettings _settings;

    public LocaleState(HostSettings settings)
    {
        _settings = settings;
        Ctype = settings.Locale.Ctype;
        Collate = settings.Locale.Collate;
        Utf8 = IsUtf8Name(Ctype);
        Multibyte = DetectMultibyte(Ctype);
        MultibyteStrict = CreateStrict(Multibyte);
        SbcsName = DetectSbcsName(Ctype);
        SbcsData = SbcsName == null ? null : LocaleSbcs.Get(SbcsName);
        SbcsEncoding = DetectSbcsEncoding(SbcsName);
        Reverse = BuildReverse();
        Chars = BuildChars();
        Space = BuildTable(LocaleSbcs.Space, IsAsciiSpace);
        Print = BuildTable(LocaleSbcs.Print, IsPrintCore);
        Width = BuildWidth();
        Lower = BuildLower();
        UnicodeUtf8 = Utf8;
        HardTimeLocale = Unicode.IsHardLocale(settings.Locale.Time);
        HardMessagesLocale = Unicode.IsHardLocale(settings.Locale.Messages);
    }

    public readonly bool UnicodeUtf8;
    public readonly bool HardTimeLocale;
    public readonly bool HardMessagesLocale;

    public readonly string Ctype;

    public readonly string Collate;

    /// <summary>True when LC_CTYPE selects UTF-8.</summary>
    public readonly bool Utf8;

    public readonly Encoding? Multibyte;

    /// <summary>Strict variant used to detect invalid input sequences.</summary>
    private readonly Encoding? MultibyteStrict;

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

    public bool IsUnicodeText => Utf8 || Multibyte != null;

    /// <summary>Canonical single-byte charmap name, or null for C/UTF-8.</summary>
    public readonly string? SbcsName;

    /// <summary>Probed single-byte table, when this charmap has one.</summary>
    internal readonly LocaleSbcs.Data? SbcsData;

    /// <summary>A .NET encoding for single-byte charmaps without probed data.</summary>
    public readonly Encoding? SbcsEncoding;

    /// <summary>True when bytes are characters in a single-byte charmap.</summary>
    public bool HasSbcs => SbcsName != null;

    /// <summary>True when the LC_COLLATE locale uses plain byte ordering.</summary>
    public bool CollationIsByteOrder => _settings.Collation == null;

    /// <summary>
    /// Compare directory names with LC_COLLATE: strcoll for hard locales,
    /// plain UTF-8 byte order for C/POSIX/C.UTF-8.
    /// </summary>
    public int CompareNames(string a, string b)
    {
        IComparer<string>? collation = _settings.Collation;
        if (collation == null)
            return CompareCodePoints(a, b);
        return collation.Compare(a, b);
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
    public int CompareCase(string a, string b)
    {
        if (!HasSbcs)
        {
            // C/POSIX folds ASCII bytes only; UTF-8 and other multibyte
            // locales lower wide characters, as mbscasecmp does.
            return Utf8 || Multibyte != null
                ? CompareLowered(a, b)
                : CompareAsciiCaseBytes(a, b);
        }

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

    private int CompareAsciiCaseBytes(string a, string b)
    {
        byte[] ea = Encode(a);
        byte[] eb = Encode(b);
        int n = Math.Min(ea.Length, eb.Length);
        for (int i = 0; i < n; i++)
        {
            int x = ea[i] is >= (byte)'A' and <= (byte)'Z' ? ea[i] + 32 : ea[i];
            int y = eb[i] is >= (byte)'A' and <= (byte)'Z' ? eb[i] + 32 : eb[i];
            if (x != y)
                return x < y ? -1 : 1;
        }
        return ea.Length.CompareTo(eb.Length);
    }

    private static int CompareLowered(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            int x = Unicode.Lower(CodePointAt(a, ref i));
            int y = Unicode.Lower(CodePointAt(b, ref j));
            if (x != y)
                return x < y ? -1 : 1;
        }
        return i < a.Length ? 1 : j < b.Length ? -1 : 0;
    }

    private readonly char[] Chars;
    private readonly bool[] Space;
    private readonly bool[] Print;
    private readonly int[] Width;
    private readonly byte[] Lower;
    private readonly Dictionary<int, byte>? Reverse;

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
        // These code pages have no "windows-N" alias in .NET, so they must be
        // mapped before the generic CP branch.
        switch (name.ToUpperInvariant())
        {
            case "CP932":
            case "SJIS":
                return "shift_jis";
            case "CP936":
                return "gb2312";
            case "CP949":
                return "ks_c_5601-1987";
            case "CP950":
                return "big5";
        }
        if (name.StartsWith("CP", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(2), out int cp))
            return "windows-" + cp;
        if (name.Equals("TIS-620", StringComparison.OrdinalIgnoreCase))
            return "windows-874";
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
        || name.Equals("CP932", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CP936", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CP949", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CP950", StringComparison.OrdinalIgnoreCase);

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

    private char[] BuildChars()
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

    private bool[] BuildTable(ushort bit, Func<byte, bool> fallback)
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

    private bool IsPrintCore(byte b)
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

    private int[] BuildWidth()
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
                : (_settings.Flavor == Flavor.Msys && (b < 0xa0 || b == 0xad) ? 0 : 1);
        }
        return width;
    }

    private byte[] BuildLower()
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

    private Dictionary<int, byte>? BuildReverse()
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

    private bool TryEncodeChar(char c, out byte value)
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
    public int Char(byte b) => HasSbcs ? Chars[b] : b;

    public bool IsSpace(byte b) => Space[b];

    public bool IsPrint(byte b) => Print[b];

    public int DisplayWidth(byte b) => Width[b];

    public byte ToLower(byte b) => Lower[b];

    /// <summary>
    /// The bytes of a string: its UTF-8 form for glibc, where arguments and
    /// file names reach the program as the bytes they had, with
    /// <see cref="RawByte"/> characters standing for single bytes; its
    /// LC_CTYPE encoding for MSYS, which converts them to the locale codeset.
    /// </summary>
    public byte[] Encode(string s) =>
        _settings.Flavor == Flavor.Glibc ? RawEncode(s) : EncodeCharset(s);

    public bool KeepsBytes => _settings.Flavor == Flavor.Glibc && (Multibyte != null || HasSbcs);

    public static char RawByte(byte b) => b < 0x80 ? (char)b : (char)(0xDC00 | b);

    private static byte[] RawEncode(string s)
    {
        if (s.AsSpan().IndexOfAnyInRange('\uDC80', '\uDCFF') < 0)
            return Encoding.UTF8.GetBytes(s);

        var bytes = new List<byte>(s.Length);
        Span<byte> buffer = stackalloc byte[4];
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            int n;
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                n = Encoding.UTF8.GetBytes(s.AsSpan(i, 2), buffer);
                i++;
            }
            else if (c is >= '\uDC80' and <= '\uDCFF')
            {
                bytes.Add((byte)c);
                continue;
            }
            else
            {
                n = Encoding.UTF8.GetBytes(s.AsSpan(i, 1), buffer);
            }
            for (int k = 0; k < n; k++)
                bytes.Add(buffer[k]);
        }
        return bytes.ToArray();
    }

    /// <summary>Encode text in the LC_CTYPE codeset (UTF-8 for C).</summary>
    public byte[] EncodeCharset(string s)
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
    public string PatternText(string s)
    {
        if (Utf8)
            return s;
        if (Multibyte != null)
            return _settings.Flavor == Flavor.Glibc ? Multibyte.GetString(Encode(s)) : s;
        byte[] bytes = HasSbcs ? Encode(s) : Encoding.UTF8.GetBytes(s);
        return Encoding.Latin1.GetString(bytes);
    }

    /// <summary>Decode a line for regex matching.</summary>
    public string DecodeLine(ReadOnlySpan<byte> line)
    {
        if (Multibyte != null)
            return Multibyte.GetString(line);
        if (Utf8)
            return Encoding.UTF8.GetString(line);
        return Encoding.Latin1.GetString(line);
    }

    public Mcel ScanEncoded(ReadOnlySpan<byte> data, int pos)
    {
        if (Utf8)
            return Unicode.Scan(data, pos);
        if (Multibyte == null || pos >= data.Length)
            return new Mcel('\n', 0, pos < data.Length ? 1 : 0);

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

    public Mcel ScanEncoded(byte[] data, int pos, int limit)
        => ScanEncoded(data.AsSpan(0, limit), pos);

    /// <summary>Encoding used for console text output.</summary>
    public Encoding TextEncoding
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
    public string? ClassContent(string name)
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
