// Copyright (C) Free Software Foundation, Inc. (ported from glibc)
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils.Hosting;

/// <summary>
/// A POSIX TZ string such as "UTC+1", "EST5EDT4" or
/// "CET-1CEST,M3.5.0,M10.5.0/3", read as glibc's tzset reads it, including
/// its handling of malformed strings. A string with daylight saving time but
/// no rules gets the US rules, as glibc gives them without a posixrules file.
/// </summary>
internal sealed class PosixTimeZone
{
    private enum RuleKind { J0, J1, M }

    private struct Rule
    {
        public RuleKind Kind;
        public int D;
        public int M;
        public int N;
        public int Seconds;
        public int Offset;
    }

    private readonly Rule[] _rules = new Rule[2];

    private PosixTimeZone()
    {
    }

    public static PosixTimeZone Parse(string tz)
    {
        var zone = new PosixTimeZone();
        int i = 0;
        if (zone.ParseName(tz, ref i) && zone.ParseOffset(tz, ref i, 0))
        {
            if (i < tz.Length)
            {
                if (zone.ParseName(tz, ref i))
                    zone.ParseOffset(tz, ref i, 1);
                if (zone.ParseRule(tz, ref i, 0))
                    zone.ParseRule(tz, ref i, 1);
            }
            else
            {
                zone._rules[1].Offset = zone._rules[0].Offset;
            }
        }
        return zone;
    }

    public TimeSpan Offset(DateTime utc)
    {
        long t = Seconds(utc);
        long start = Change(_rules[0], utc.Year);
        long end = Change(_rules[1], utc.Year);
        bool dst = start > end
            ? t < end || t >= start
            : t >= start && t < end;
        return TimeSpan.FromSeconds(_rules[dst ? 1 : 0].Offset);
    }

    private static long Seconds(DateTime utc) => (utc.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond;

    private static char At(string tz, int i) => i < tz.Length ? tz[i] : '\0';

    private static bool IsLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    // The name is not kept: only offsets are used.
    private bool ParseName(string tz, ref int i)
    {
        int p = i;
        while (IsLetter(At(tz, p)))
            p++;
        if (p - i < 3)
        {
            p = i;
            if (At(tz, p++) != '<')
                return false;
            int start = p;
            while (IsLetter(At(tz, p)) || IsDigit(At(tz, p)) || At(tz, p) is '+' or '-')
                p++;
            if (At(tz, p++) != '>' || p - 1 - start < 3)
                return false;
        }
        i = p;
        return true;
    }

    private bool ParseOffset(string tz, ref int i, int which)
    {
        char c = At(tz, i);
        if (which == 0 && c != '+' && c != '-' && !IsDigit(c))
            return false;

        // POSIX offsets count west of UTC.
        int sign = -1;
        if (c is '+' or '-')
        {
            sign = c == '-' ? 1 : -1;
            i++;
        }

        int p = i;
        if (Fields(tz, ref p, out int hh, out int mm, out int ss) == 0)
        {
            if (which == 0)
            {
                _rules[0].Offset = 0;
                return false;
            }
            _rules[1].Offset = _rules[0].Offset + 3600;
            return true;
        }
        _rules[which].Offset = sign * (Math.Min(ss, 59) + Math.Min(mm, 59) * 60 + Math.Min(hh, 24) * 3600);
        i = p;
        return true;
    }

    // sscanf "%hu:%hu:%hu": the number of fields read, the end after the last.
    private static int Fields(string tz, ref int i, out int hh, out int mm, out int ss)
    {
        hh = mm = ss = 0;
        int count = 0;
        int p = i;
        for (int field = 0; field < 3; field++)
        {
            if (field > 0)
            {
                if (At(tz, p) != ':')
                    break;
                p++;
            }
            if (!Number(tz, ref p, out int value))
                break;
            if (field == 0) hh = value;
            else if (field == 1) mm = value;
            else ss = value;
            count++;
            i = p;
        }
        return count;
    }

    private static bool Number(string tz, ref int i, out int value)
    {
        value = 0;
        int start = i;
        while (IsDigit(At(tz, i)))
            value = (int)Math.Min(value * 10L + (tz[i++] - '0'), 65535);
        return i > start;
    }

    private bool ParseRule(string tz, ref int i, int which)
    {
        ref Rule rule = ref _rules[which];
        int p = i;
        if (At(tz, p) == ',')
            p++;

        char c = At(tz, p);
        if (c == 'J' || IsDigit(c))
        {
            rule.Kind = c == 'J' ? RuleKind.J1 : RuleKind.J0;
            if (rule.Kind == RuleKind.J1 && !IsDigit(At(tz, ++p)))
                return false;
            if (!Number(tz, ref p, out int d) || d > 365)
                return false;
            if (rule.Kind == RuleKind.J1 && d == 0)
                return false;
            rule.D = d;
        }
        else if (c == 'M')
        {
            rule.Kind = RuleKind.M;
            p++;
            if (!Number(tz, ref p, out rule.M) || At(tz, p++) != '.'
                || !Number(tz, ref p, out rule.N) || At(tz, p++) != '.'
                || !Number(tz, ref p, out rule.D)
                || rule.M is < 1 or > 12 || rule.N is < 1 or > 5 || rule.D > 6)
                return false;
        }
        else if (c == '\0')
        {
            rule.Kind = RuleKind.M;
            (rule.M, rule.N, rule.D) = which == 0 ? (3, 2, 0) : (11, 1, 0);
        }
        else
        {
            return false;
        }

        c = At(tz, p);
        if (c != '\0' && c != '/' && c != ',')
            return false;
        if (c == '/')
        {
            p++;
            if (At(tz, p) == '\0')
                return false;
            bool negative = At(tz, p) == '-';
            if (negative)
                p++;
            int q = p;
            int count = Fields(tz, ref q, out int hh, out int mm, out int ss);
            if (count == 0)
                hh = 2;
            p = q;
            rule.Seconds = (negative ? -1 : 1) * ((60 * hh + mm) * 60 + ss);
        }
        else
        {
            rule.Seconds = 7200;
        }
        i = p;
        return true;
    }

    // glibc's compute_change: the UTC second of the rule's change in YEAR.
    private static long Change(Rule rule, int year)
    {
        long t = Seconds(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        switch (rule.Kind)
        {
            case RuleKind.J1:
                t += (rule.D - 1) * 86400L;
                if (rule.D >= 60 && DateTime.IsLeapYear(year))
                    t += 86400;
                break;
            case RuleKind.J0:
                t += rule.D * 86400L;
                break;
            default:
                int month = Math.Clamp(rule.M, 1, 12);
                var first = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
                int d = rule.D - (int)first.DayOfWeek;
                if (d < 0)
                    d += 7;
                int days = DateTime.DaysInMonth(year, month);
                for (int n = 1; n < rule.N && d + 7 < days; n++)
                    d += 7;
                t = Seconds(first) + d * 86400L;
                break;
        }
        return t - rule.Offset + rule.Seconds;
    }
}
