using System.Text;

namespace DiffUtils;

/// <summary>
/// Multibyte (UTF-8) support matching GNU diffutils 3.12 in a C.UTF-8
/// locale.  GNU decodes with mcel_scan and classifies with c32isspace /
/// c32isprint / c32width / c32tolower.  On the Cygwin-built oracle those
/// use newlib for BMP characters and bundled gnulib tables above the BMP;
/// the generated tables in UnicodeTables.g.cs hold both.
/// </summary>
public static class Unicode
{
    /// <summary>True when the effective locale uses UTF-8, like MB_CUR_MAX &gt; 1.</summary>
    public static readonly bool Utf8 = DetectUtf8();

    /// <summary>True when LC_TIME is a "hard" locale (not C/POSIX).</summary>
    public static readonly bool HardTimeLocale = DetectHardTimeLocale();

    private static bool DetectHardTimeLocale()
    {
        string? locale = Environment.GetEnvironmentVariable("LC_ALL");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LC_TIME");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LANG");
        if (string.IsNullOrEmpty(locale))
            return false;
        return !(locale.Equals("C", StringComparison.Ordinal)
                 || locale.Equals("POSIX", StringComparison.Ordinal));
    }

    /// <summary>True when LC_MESSAGES is a "hard" locale (not C/POSIX).</summary>
    public static readonly bool HardMessagesLocale = DetectHardMessagesLocale();

    private static bool DetectHardMessagesLocale()
    {
        string? locale = Environment.GetEnvironmentVariable("LC_ALL");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LC_MESSAGES");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LANG");
        if (string.IsNullOrEmpty(locale))
            return false;
        return !(locale.Equals("C", StringComparison.Ordinal)
                 || locale.Equals("POSIX", StringComparison.Ordinal));
    }

    private static bool DetectUtf8()
    {
        string? locale = Environment.GetEnvironmentVariable("LC_ALL");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LC_CTYPE");
        if (string.IsNullOrEmpty(locale))
            locale = Environment.GetEnvironmentVariable("LANG");
        if (string.IsNullOrEmpty(locale))
            return false;

        int at = locale.IndexOf('@');
        if (at >= 0)
            locale = locale[..at];
        int dot = locale.IndexOf('.');
        if (dot < 0 || dot + 1 >= locale.Length)
            return false;
        string codeset = locale[(dot + 1)..].ToUpperInvariant();
        return codeset is "UTF-8" or "UTF8";
    }

    public static bool Contains(Range[] ranges, int c)
    {
        int lo = 0, hi = ranges.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            Range r = ranges[mid];
            if (c < r.Start) hi = mid - 1;
            else if (c > r.End) lo = mid + 1;
            else return true;
        }
        return false;
    }

    public static int BmpEffectiveWidth(int c)
    {
        if (Contains(UnicodeTables.BmpWidthTwo, c)) return 2;
        if (Contains(UnicodeTables.BmpWidthZero, c)) return 0;
        return 1;
    }

    private static int BmpWidthRaw(int c)
    {
        // The byte-level special cases never consult this for \t, \b, \r or
        // \n; GNU's wcwidth returns -1 for them.
        if (c == 0)
            return 0;
        if (c == '\t' || c == '\n' || c == '\r' || c == '\b')
            return -1;
        int w = BmpEffectiveWidth(c);
        return IsBmpPrintRaw(c, w) ? w : -1;
    }

    private static bool IsBmpPrintRaw(int c, int effectiveWidth)
    {
        // These were excluded from the width probes and are not printable.
        if (c == 0 || c == '\t' || c == '\n' || c == '\r' || c == '\b')
            return false;
        if (effectiveWidth > 0)
            return true;
        return Contains(UnicodeTables.BmpPrintZero, c);
    }

    public static bool IsPrint(int c)
    {
        if (c < 0x10000)
        {
            int w = BmpEffectiveWidth(c);
            return IsBmpPrintRaw(c, w);
        }
        return Contains(UnicodeTables.AstralPrint, c);
    }

    public static bool IsSpace(int c)
    {
        if (c == '\n')
            return true; // cannot be probed inside a line, but iswspace('\n') is true
        if (c >= 0x10000)
            return false;
        return Contains(UnicodeTables.BmpSpace, c);
    }

    /// <summary>c32width: wcwidth below the BMP, gnulib uc_width above it.</summary>
    public static int Width(int c)
    {
        if (c < 0x10000)
            return BmpWidthRaw(c);
        if (Contains(UnicodeTables.AstralWidthTwo, c))
            return 2;
        if (Contains(UnicodeTables.AstralWidthZero, c))
            return 0;
        return 1;
    }

    /// <summary>Width as used by output_1_line: unprintable characters are 0.</summary>
    public static int OutputWidth(int c) => IsPrint(c) ? Math.Max(Width(c), 0) : 0;

    public static int Lower(int c)
    {
        int lo = 0, hi = UnicodeTables.LowerMappings.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            Pair p = UnicodeTables.LowerMappings[mid];
            if (c < p.From) hi = mid - 1;
            else if (c > p.From) lo = mid + 1;
            else return p.To;
        }
        return c;
    }

    /// <summary>mcel_scan: decode one UTF-8 character or one error byte.</summary>
    public static Mcel Scan(byte[] data, int pos, int limit)
        => Scan(data.AsSpan(0, limit), pos);

    /// <summary>mcel_scan over a span; LIMIT is the span length.</summary>
    public static Mcel Scan(ReadOnlySpan<byte> data, int pos)
    {
        if (pos >= data.Length)
            return new Mcel('\n', 0, 0);

        byte b0 = data[pos];
        if (b0 < 0x80)
            return new Mcel(b0, 0, 1);

        int len;
        int ch;
        if (b0 >= 0xc2 && b0 <= 0xdf)
        {
            len = 2;
            if (pos + len > data.Length || (data[pos + 1] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x1f) << 6) | (data[pos + 1] & 0x3f);
        }
        else if (b0 == 0xe0)
        {
            len = 3;
            if (pos + len > data.Length || data[pos + 1] < 0xa0 || data[pos + 1] > 0xbf
                || (data[pos + 2] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x0f) << 12) | ((data[pos + 1] & 0x3f) << 6)
                 | (data[pos + 2] & 0x3f);
        }
        else if (b0 >= 0xe1 && b0 <= 0xec)
        {
            len = 3;
            if (pos + len > data.Length || (data[pos + 1] & 0xc0) != 0x80
                || (data[pos + 2] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x0f) << 12) | ((data[pos + 1] & 0x3f) << 6)
                 | (data[pos + 2] & 0x3f);
        }
        else if (b0 == 0xed)
        {
            len = 3;
            if (pos + len > data.Length || data[pos + 1] < 0x80 || data[pos + 1] > 0x9f
                || (data[pos + 2] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x0f) << 12) | ((data[pos + 1] & 0x3f) << 6)
                 | (data[pos + 2] & 0x3f);
        }
        else if (b0 >= 0xee && b0 <= 0xef)
        {
            len = 3;
            if (pos + len > data.Length || (data[pos + 1] & 0xc0) != 0x80
                || (data[pos + 2] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x0f) << 12) | ((data[pos + 1] & 0x3f) << 6)
                 | (data[pos + 2] & 0x3f);
        }
        else if (b0 == 0xf0)
        {
            len = 4;
            if (pos + len > data.Length || data[pos + 1] < 0x90 || data[pos + 1] > 0xbf
                || (data[pos + 2] & 0xc0) != 0x80 || (data[pos + 3] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x07) << 18) | ((data[pos + 1] & 0x3f) << 12)
                 | ((data[pos + 2] & 0x3f) << 6) | (data[pos + 3] & 0x3f);
        }
        else if (b0 >= 0xf1 && b0 <= 0xf3)
        {
            len = 4;
            if (pos + len > data.Length || (data[pos + 1] & 0xc0) != 0x80
                || (data[pos + 2] & 0xc0) != 0x80 || (data[pos + 3] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x07) << 18) | ((data[pos + 1] & 0x3f) << 12)
                 | ((data[pos + 2] & 0x3f) << 6) | (data[pos + 3] & 0x3f);
        }
        else if (b0 == 0xf4)
        {
            len = 4;
            if (pos + len > data.Length || data[pos + 1] < 0x80 || data[pos + 1] > 0x8f
                || (data[pos + 2] & 0xc0) != 0x80 || (data[pos + 3] & 0xc0) != 0x80)
                return Error(b0);
            ch = ((b0 & 0x07) << 18) | ((data[pos + 1] & 0x3f) << 12)
                 | ((data[pos + 2] & 0x3f) << 6) | (data[pos + 3] & 0x3f);
        }
        else
        {
            return Error(b0);
        }

        return new Mcel(ch, 0, len);
    }

    private static Mcel Error(byte b) => new(0, b, 1);

    /// <summary>True when the byte span is valid UTF-8 with only printable characters.</summary>
    public static bool IsPrintableString(ReadOnlySpan<byte> bytes)
    {
        int p = 0;
        while (p < bytes.Length)
        {
            byte b = bytes[p];
            if (b < 0x80)
            {
                if (!ByteUtil.IsPrint(b)) return false;
                p++;
                continue;
            }
            Mcel g = Scan(bytes, p);
            if (g.IsError || !IsPrint(g.Ch)) return false;
            p += g.Len;
        }
        return true;
    }
}

public readonly struct Mcel
{
    public readonly int Ch;
    public readonly byte Err;
    public readonly int Len;

    public Mcel(int ch, byte err, int len)
    {
        Ch = ch;
        Err = err;
        Len = len;
    }

    public bool IsError => Err != 0;
}
