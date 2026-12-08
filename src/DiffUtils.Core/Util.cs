// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace DiffUtils;

internal static class ByteUtil
{
    public static bool IsSpace(byte c) => Locale.IsSpace(c);

    public static bool IsPrint(byte c) => Locale.IsPrint(c);

    /// <summary>
    /// Display column width for a byte as GNU diff computes it for output.
    /// In a unibyte locale GNU maps the byte through the locale's charmap and
    /// uses wcwidth; in the C locale 0x80..0xff are U+0080..U+00FF.
    /// Comparison code must keep using <see cref="IsPrint"/> instead.
    /// </summary>
    public static int DisplayWidth(byte c) => Locale.DisplayWidth(c);

    public static int FloorLog2(long n)
    {
        if (n <= 0) return -1;
        int r = 0;
        if (n >= 1L << 32) { n >>= 32; r += 32; }
        if (n >= 1L << 16) { n >>= 16; r += 16; }
        if (n >= 1L << 8) { n >>= 8; r += 8; }
        if (n >= 1L << 4) { n >>= 4; r += 4; }
        if (n >= 1L << 2) { n >>= 2; r += 2; }
        if (n >= 1L << 1) { r += 1; }
        return r;
    }

    public static int CountNewlines(ReadOnlySpan<byte> s)
    {
        int n = 0;
        foreach (byte b in s) if (b == (byte)'\n') n++;
        return n;
    }

    public static int IndexOf(ReadOnlySpan<byte> s, byte value)
    {
        int i = s.IndexOf(value);
        return i;
    }

    public static string Latin1(ReadOnlySpan<byte> s) =>
        Encoding.Latin1.GetString(s);
}

internal static class Quote
{
    // GNU sees argument bytes, not UTF-16, so quote over those bytes.
    private static byte[] Bytes(string s) => DiffUtils.Locale.Encode(s);

    /// <summary>
    /// One non-ASCII item: its byte length, whether the locale prints it, and
    /// the character to emit when it is printable.
    /// </summary>
    private static (int Len, bool Print, int Ch) High(byte[] b, int i)
    {
        if (DiffUtils.Locale.IsUnicodeText)
        {
            Mcel g = DiffUtils.Locale.ScanEncoded(b, i, b.Length);
            return (g.Len, !g.IsError && Unicode.IsPrint(g.Ch), g.Ch);
        }
        if (DiffUtils.Locale.HasSbcs)
            return (1, ByteUtil.IsPrint(b[i]), DiffUtils.Locale.Char(b[i]));

        // C/ASCII: the bytes are the UTF-8 transport form and never print.
        Mcel c = Unicode.Scan(b, i, b.Length);
        return (c.Len, false, 0);
    }

    private static void AppendPrintable(StringBuilder sb, byte[] b, int i, int len, int ch)
    {
        if (DiffUtils.Locale.KeepsBytes)
        {
            for (int k = 0; k < len; k++)
                sb.Append(DiffUtils.Locale.RawByte(b[i + k]));
        }
        else
        {
            sb.Append(char.ConvertFromUtf32(ch));
        }
    }

    private static bool IsShellSafe(byte c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
        (c >= '0' && c <= '9') || c is (byte)'_' or (byte)'-' or (byte)'.' or
        (byte)'/' or (byte)'+' or (byte)'%' or (byte)',' or (byte)':' or
        (byte)']';

    // gnulib calls this "c_and_shell_quote_compat": characters for which the
    // C style is interchangeable with shell single quotes.
    private static bool IsCShellCompatible(byte c) =>
        IsShellSafe(c) || c == (byte)' ' || c == (byte)'\'' || c == (byte)'@';

    private static string? NamedEscape(byte c) => c switch
    {
        (byte)'\a' => "a",
        (byte)'\b' => "b",
        (byte)'\f' => "f",
        (byte)'\n' => "n",
        (byte)'\r' => "r",
        (byte)'\t' => "t",
        (byte)'\v' => "v",
        _ => null,
    };

    private static void AppendOctalDigits(StringBuilder sb, byte c)
    {
        sb.Append((char)('0' + ((c >> 6) & 7)));
        sb.Append((char)('0' + ((c >> 3) & 7)));
        sb.Append((char)('0' + (c & 7)));
    }

    private static void AppendOctal(StringBuilder sb, byte c)
    {
        sb.Append('\\');
        AppendOctalDigits(sb, c);
    }

    private static bool ShellMustQuote(byte[] b)
    {
        LocaleState loc = Host.LocaleState;
        if (b.Length == 0) return true;
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, _) = High(b, i);
                if (!print) return true;
                i += len - 1;
                continue;
            }
            if (c == 0 || c == (byte)'?' || c == (byte)'\\' || c == (byte)'\'')
                return true;
            if (!loc.IsPrint(c))
                return true; // named escapes and other controls
            if (c == (byte)' ')
                return true;
            if (c is (byte)'!' or (byte)'"' or (byte)'$' or (byte)'&' or
                (byte)'(' or (byte)')' or (byte)'*' or (byte)';' or
                (byte)'<' or (byte)'=' or (byte)'>' or (byte)'[' or
                (byte)'^' or (byte)'`' or (byte)'|')
                return true;
            if ((c is (byte)'{' or (byte)'}') && b.Length == 1)
                return true;
            if ((c is (byte)'#' or (byte)'~') && i == 0)
                return true;
        }
        return false;
    }

    /// <summary>gnulib shell_escape_quoting_style, used by squote in messages.</summary>
    public static string Shell(string s)
    {
        LocaleState loc = Host.LocaleState;
        byte[] b = Bytes(s);
        if (!ShellMustQuote(b)) return s;

        bool hasQuote = false;
        bool allCompatible = true;
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, _) = High(b, i);
                if (!print) allCompatible = false;
                i += len - 1;
                continue;
            }
            if (c == (byte)'\'') hasQuote = true;
            if (!IsCShellCompatible(c)) allCompatible = false;
        }
        if (hasQuote && allCompatible)
            return RenderC(b);

        var sb = new StringBuilder(b.Length + 8);
        sb.Append('\'');
        bool pendingShellEscapeEnd = false;

        void StartEsc()
        {
            if (!pendingShellEscapeEnd)
            {
                sb.Append("'$'");
                pendingShellEscapeEnd = true;
            }
            sb.Append('\\');
        }

        void EndEsc(bool escaping)
        {
            if (pendingShellEscapeEnd && !escaping)
            {
                sb.Append("''");
                pendingShellEscapeEnd = false;
            }
        }

        for (int i = 0; i < b.Length;)
        {
            byte c = b[i];
            if (c == (byte)'\'')
            {
                // Shell-safe spelling of one quote; also terminates a
                // pending $'...' segment.  gnulib stores both the shell
                // idiom and the character itself.
                sb.Append("'\\''");
                pendingShellEscapeEnd = false;
                i++;
                continue;
            }

            if (c >= 0x80)
            {
                var (len, print, ch) = High(b, i);
                if (print)
                {
                    EndEsc(false);
                    AppendPrintable(sb, b, i, len, ch);
                }
                else
                {
                    StartEsc();
                    for (int k = 0; k < len; k++)
                    {
                        if (k != 0) sb.Append('\\');
                        AppendOctalDigits(sb, b[i + k]);
                    }
                    EndEsc(true);
                }
                i += len;
                continue;
            }

            bool escaping = false;
            if (c == (byte)'\\')
            {
                // Never escaped in shell style.
            }
            else if (NamedEscape(c) is string esc)
            {
                StartEsc();
                escaping = true;
                sb.Append(esc);
            }
            else if (!loc.IsPrint(c))
            {
                StartEsc();
                escaping = true;
                AppendOctalDigits(sb, c);
            }

            EndEsc(escaping);
            if (!escaping)
                sb.Append((char)c);
            i++;
        }

        sb.Append('\'');
        return sb.ToString();
    }

    /// <summary>
    /// gnulib shell_quoting_style, used by shell_quote/option_list for the
    /// "diff ..." header.  Unlike squote it never emits $'...' escapes and
    /// leaves control bytes such as \a and \b unquoted and literal.
    /// </summary>
    public static string ShellQuote(string s)
    {
        byte[] b = Bytes(s);
        if (!ShellQuoteMustQuote(b)) return s;

        bool hasQuote = false;
        bool allCompatible = true;
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, _) = High(b, i);
                if (!print) allCompatible = false;
                i += len - 1;
                continue;
            }
            if (c == (byte)'\'') hasQuote = true;
            if (!IsCShellCompatible(c)) allCompatible = false;
        }
        if (hasQuote && allCompatible)
            return RenderC(b);

        var sb = new StringBuilder(s.Length + 2);
        sb.Append('\'');
        foreach (char ch in s)
        {
            if (ch == '\'')
                sb.Append("'\\''");
            else
                sb.Append(ch);
        }
        sb.Append('\'');
        return sb.ToString();
    }

    // Characters that force outer quoting in shell_quoting_style.  Other
    // nonprintable bytes are stored literally, unquoted.
    private static bool ShellQuoteMustQuote(byte[] b)
    {
        if (b.Length == 0) return true;
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c == (byte)' ' || c == (byte)'\t' || c == (byte)'\n' ||
                c == (byte)'\r' || c == (byte)'\\' || c == (byte)'?' ||
                c == (byte)'\'' ||
                c is (byte)'!' or (byte)'"' or (byte)'$' or (byte)'&' or
                (byte)'(' or (byte)')' or (byte)'*' or (byte)';' or
                (byte)'<' or (byte)'=' or (byte)'>' or (byte)'[' or
                (byte)'^' or (byte)'`' or (byte)'|')
                return true;
            if ((c is (byte)'{' or (byte)'}') && b.Length == 1)
                return true;
            if ((c is (byte)'#' or (byte)'~') && i == 0)
                return true;
        }
        return false;
    }

    private static string RenderC(byte[] b)
    {
        LocaleState loc = Host.LocaleState;
        var sb = new StringBuilder(b.Length + 2);
        sb.Append('"');
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, ch) = High(b, i);
                if (print)
                    AppendPrintable(sb, b, i, len, ch);
                else
                    for (int k = 0; k < len; k++)
                        AppendOctal(sb, b[i + k]);
                i += len - 1;
            }
            else if (c == (byte)'"') sb.Append("\\\"");
            else if (c == (byte)'\\') sb.Append("\\\\");
            else if (NamedEscape(c) is string esc) sb.Append('\\').Append(esc);
            else if (!loc.IsPrint(c)) AppendOctal(sb, c);
            else sb.Append((char)c);
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// gnulib locale_quoting_style as used by quote().  In the C locale the
    /// delimiters are ASCII apostrophes; UTF-8 locales use U+2018/U+2019.
    /// </summary>
    public static string Locale(string s)
    {
        LocaleState loc = Host.LocaleState;
        byte[] b = Bytes(s);
        var sb = new StringBuilder(b.Length + 2);
        bool utf8 = loc.Utf8;
        sb.Append(utf8 ? '\u2018' : '\'');
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, ch) = High(b, i);
                if (print)
                {
                    if (ch == 0x2019)
                        sb.Append('\\');
                    AppendPrintable(sb, b, i, len, ch);
                }
                else
                {
                    for (int k = 0; k < len; k++)
                        AppendOctal(sb, b[i + k]);
                }
                i += len - 1;
            }
            else if (c == (byte)'\'' && !utf8) sb.Append("\\'");
            else if (c == (byte)'\\') sb.Append("\\\\");
            else if (NamedEscape(c) is string esc) sb.Append('\\').Append(esc);
            else if (!loc.IsPrint(c)) AppendOctal(sb, c);
            else sb.Append((char)c);
        }
        sb.Append(utf8 ? '\u2019' : '\'');
        return sb.ToString();
    }

    /// <summary>gnulib c_maybe_quoting_style, used for diff headers.</summary>
    public static string Header(string s)
    {
        LocaleState loc = Host.LocaleState;
        byte[] b = Bytes(s);
        bool hasSpace = false;
        bool need = b.Length == 0;
        for (int i = 0; i < b.Length; i++)
        {
            byte c = b[i];
            if (c >= 0x80)
            {
                var (len, print, _) = High(b, i);
                if (!print)
                    need = true;
                i += len - 1;
                continue;
            }
            if (c == (byte)' ') hasSpace = true;
            // c_maybe leaves a lone backslash unescaped, but anything
            // unprintable or a double quote needs the full C style.
            if (c == (byte)'"' || (c != (byte)'\\' && !loc.IsPrint(c)))
                need = true;
        }

        if (!need && !hasSpace) return s;
        return RenderC(b);
    }

    public static string C(string s) => Header(s);
}

internal static class TimeFormat
{
    public static (DateTime local, TimeSpan offset) LocalTime(DateTime utc)
    {
        utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        TimeSpan offset = Host.Settings.UtcOffset(utc);
        return (DateTime.SpecifyKind(utc + offset, DateTimeKind.Unspecified), offset);
    }

    public static string Format(DateTime utc)
    {
        var (local, offset) = LocalTime(utc);
        long fracTicks = local.Ticks % TimeSpan.TicksPerSecond;
        // .NET has 100 ns resolution; GNU prints 9 digits.
        string frac = (fracTicks * 100).ToString("D9", CultureInfo.InvariantCulture);
        char sign = offset < TimeSpan.Zero ? '-' : '+';
        int totalMinutes = Math.Abs((int)offset.TotalMinutes);
        string zone = sign
            + (totalMinutes / 60).ToString("D2", CultureInfo.InvariantCulture)
            + (totalMinutes % 60).ToString("D2", CultureInfo.InvariantCulture);
        // The host culture must not change the separator or the calendar.
        return local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
               $".{frac} {zone}";
    }

    private static readonly string[] CTimeDays =
        { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    private static readonly string[] CTimeMonths =
        { "Jan", "Feb", "Mar", "Apr", "May", "Jun",
          "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

    /// <summary>GNU's "%a %b %e %T %Y" format used for context diffs in the C locale.</summary>
    public static string FormatCTime(DateTime utc)
    {
        var (local, _) = LocalTime(utc);
        return $"{CTimeDays[(int)local.DayOfWeek]} {CTimeMonths[local.Month - 1]} " +
               $"{local.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2)} " +
               $"{local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} " +
               $"{local.Year.ToString("D4", CultureInfo.InvariantCulture)}";
    }
}
