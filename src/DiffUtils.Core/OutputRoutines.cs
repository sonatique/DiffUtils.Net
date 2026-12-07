// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;

namespace DiffUtils;

/// <summary>Port of GNU diff's normal.c, context.c, ed.c, util.c output paths.</summary>
internal static class OutputRoutines
{
    public static Change FindChange(Change script) => script;

    public static void PrintScript(Change? script, Func<Change, Change> hunkFun, Action<Change> printFun)
    {
        Change? next = script;
        while (next != null)
        {
            Change thisHunk = next;
            Change end = hunkFun(next);
            next = end.Link;
            end.Link = null;
            printFun(thisHunk);
            end.Link = next;
        }
    }

    public static void BeginOutput(Session s)
    {
        if (s.OutputStarted) return;
        s.OutputStarted = true;

        s.UpdateColors();

        var opt = s.Opt;
        for (int f = 0; f < 2; f++)
            s.QuotedName[f] = Quote.Header(s.CurrentName[f]);

        string name = "diff" + opt.SwitchString + " " +
                      s.QuotedName[0] + " " + s.QuotedName[1];
        s.PaginateHeader = name;
        if (opt.Paginate && !s.PaginateStampSet)
        {
            s.PaginateTime = TimeFormat.LocalTime(Host.Settings.Clock.GetUtcNow().UtcDateTime).local;
            s.PaginateStampSet = true;
        }

        // util.c prints the recursive "diff ..." line only when not
        // paginating; with -l the same string is pr's -h argument instead.
        if (s.CurrentlyRecursive && !opt.Paginate)
            s.Out.Text(name + "\n");

        if (opt.Style is OutputStyle.Context or OutputStyle.Unified)
            PrintContextHeader(s, opt.Style == OutputStyle.Unified);
    }

    public static void PrintContextHeader(Session s, bool unidiff)
    {
        var file = s.Curr.File;
        if (unidiff)
        {
            PrintContextLabel(s, "---", file[0], s.QuotedName[0], s.Opt.FileLabel[0], true);
            PrintContextLabel(s, "+++", file[1], s.QuotedName[1], s.Opt.FileLabel[1], true);
        }
        else
        {
            PrintContextLabel(s, "***", file[0], s.QuotedName[0], s.Opt.FileLabel[0], false);
            PrintContextLabel(s, "---", file[1], s.QuotedName[1], s.Opt.FileLabel[1], false);
        }
    }

    private static void PrintContextLabel(Session s, string mark, FileData inf,
                                          string name, string? label, bool unidiff)
    {
        s.SetColor(ColorContext.Header);
        s.Out.Ascii(mark);
        s.Out.Byte((byte)' ');
        if (label != null)
        {
            s.Out.Text(label);
        }
        else
        {
            s.Out.Text(name);
            s.Out.Byte((byte)'\t');
            DateTime time = inf.IsStdin ? Host.Settings.Clock.GetUtcNow().UtcDateTime : inf.LastWriteUtc;
            s.Out.Ascii(unidiff || Unicode.HardTimeLocale
                ? TimeFormat.Format(time)
                : TimeFormat.FormatCTime(time));
        }
        s.SetColor(ColorContext.Reset);
        s.Out.Byte((byte)'\n');
    }

    public static void PrintNumberRange(Session s, byte sep, FileData file, long a, long b)
    {
        file.TranslateRange(a, b, out long ta, out long tb);
        if (tb > ta)
        {
            s.Out.Int(ta);
            s.Out.Byte(sep);
            s.Out.Int(tb);
        }
        else
            s.Out.Int(tb);
    }

    private static void PrintContextNumberRange(Session s, FileData file, long a, long b)
    {
        file.TranslateRange(a, b, out long ta, out long tb);
        if (tb <= ta)
            s.Out.Int(tb);
        else
        {
            s.Out.Int(ta);
            s.Out.Byte((byte)',');
            s.Out.Int(tb);
        }
    }

    private static void PrintUnidiffNumberRange(Session s, FileData file, long a, long b)
    {
        file.TranslateRange(a, b, out long ta, out long tb);
        if (tb <= ta)
        {
            s.Out.Int(tb);
            if (tb < ta) s.Out.Ascii(",0");
        }
        else
        {
            s.Out.Int(ta);
            s.Out.Byte((byte)',');
            s.Out.Int(tb - ta + 1);
        }
    }

    public static void Print1Line(Session s, string? lineFlag, FileData file, long line, bool skipNl)
    {
        int start = file.LineStart(line);
        int limit = file.LineLimit(line);
        string flagFormat = "";

        if (!string.IsNullOrEmpty(lineFlag))
        {
            flagFormat = s.Opt.InitialTab ? "\t" : " ";
            string flag = lineFlag;
            if (s.Opt.SuppressBlankEmpty && start < file.Buffer.Length
                && file.Buffer[start] == (byte)'\n')
            {
                flagFormat = "";
                if (flag.Length > 0 && flag[0] == ' ')
                    flag = flag[1..];
            }
            s.Out.Text(flag);
            s.Out.Text(flagFormat);
        }

        int outLimit = limit;
        if (skipNl && limit > start && file.Buffer[limit - 1] == (byte)'\n')
            outLimit = limit - 1;

        Output1Line(s, file.Buffer, start, outLimit, flagFormat, lineFlag);

        if ((lineFlag == null || lineFlag.Length != 0) && limit > start
            && file.Buffer[limit - 1] != (byte)'\n')
        {
            s.SetColor(ColorContext.Reset);
            s.Out.Ascii("\n\\ No newline at end of file\n");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Output1Line(Session s, byte[] buffer, int start, int limit,
                                   string flagFormat, string? lineFlag)
    {
        LocaleState loc = Host.LocaleState;
        if (!s.Opt.ExpandTabs)
        {
            s.Out.Bytes(new ReadOnlySpan<byte>(buffer, start, limit - start));
            return;
        }

        long tab = 0, column = 0, tabSize = s.Opt.Tabsize;
        int t = start;
        while (t < limit)
        {
            byte c = buffer[t];
            switch (c)
            {
                case (byte)'\t':
                    t++;
                    do
                    {
                        s.Out.Byte((byte)' ');
                    } while (++column < tabSize);
                    tab++;
                    column = 0;
                    break;

                case (byte)'\r':
                    t++;
                    s.Out.Byte((byte)'\r');
                    if (!string.IsNullOrEmpty(flagFormat) && t < limit && buffer[t] != (byte)'\n')
                    {
                        if (lineFlag != null) s.Out.Text(lineFlag);
                        s.Out.Text(flagFormat);
                    }
                    tab = column = 0;
                    break;

                case (byte)'\b':
                    t++;
                    if (0 < column) column--;
                    else if (0 < tab)
                    {
                        tab--;
                        column = tabSize - 1;
                    }
                    else
                        continue;
                    s.Out.Byte((byte)'\b');
                    break;

                default:
                    if (loc.IsUnicodeText && c >= 0x80)
                    {
                        Mcel g = loc.ScanEncoded(buffer, t, limit);
                        column += g.Err != 0 ? 1 : Unicode.OutputWidth(g.Ch);
                        tab += column / tabSize;
                        column %= tabSize;
                        s.Out.Bytes(new ReadOnlySpan<byte>(buffer, t, g.Len));
                        t += g.Len;
                    }
                    else
                    {
                        column += loc.DisplayWidth(c);
                        tab += column / tabSize;
                        column %= tabSize;
                        s.Out.Byte(c);
                        t++;
                    }
                    break;
            }
        }
    }

    public static Changes AnalyzeHunk(Session s, Change hunk,
                                      out long first0, out long last0,
                                      out long first1, out long last1)
    {
        bool trivial = s.Opt.IgnoreBlankLines || s.HasIgnoreRegexp;
        int trivialLength = (s.Opt.IgnoreBlankLines ? 1 : 0) - 1;
        bool skipWhiteSpace = s.Opt.IgnoreBlankLines
                              && WhiteSpace.TrailingSpace <= s.Opt.IgnoreWhiteSpace;
        bool skipLeadingWhiteSpace = skipWhiteSpace
                                     && WhiteSpace.SpaceChange <= s.Opt.IgnoreWhiteSpace;

        var f0 = s.Curr.File[0];
        var f1 = s.Curr.File[1];
        long showFrom = 0, showTo = 0;

        first0 = hunk.Line0;
        first1 = hunk.Line1;
        long l0 = 0, l1 = 0;

        Change? next = hunk;
        do
        {
            l0 = next.Line0 + next.Deleted - 1;
            l1 = next.Line1 + next.Inserted - 1;
            showFrom += next.Deleted;
            showTo += next.Inserted;

            for (long i = next.Line0; i <= l0 && trivial; i++)
            {
                if (!LineIsTrivial(s, f0, i, trivialLength, skipWhiteSpace, skipLeadingWhiteSpace))
                    trivial = false;
            }
            for (long i = next.Line1; i <= l1 && trivial; i++)
            {
                if (!LineIsTrivial(s, f1, i, trivialLength, skipWhiteSpace, skipLeadingWhiteSpace))
                    trivial = false;
            }
        } while ((next = next.Link) != null);

        last0 = l0;
        last1 = l1;

        if (trivial)
            return Changes.Unchanged;

        return (showFrom != 0 ? Changes.Old : Changes.Unchanged)
               | (showTo != 0 ? Changes.New : Changes.Unchanged);
    }

    private static bool LineIsTrivial(Session s, FileData file, long i, int trivialLength,
                                      bool skipWhiteSpace, bool skipLeadingWhiteSpace)
    {
        LocaleState loc = Host.LocaleState;
        int start = file.LineStart(i);
        int limit = file.LineLimit(i);
        int lastByte = limit - 1;
        int newline = lastByte + (file.Buffer[lastByte] != (byte)'\n' ? 1 : 0);
        int len = newline - start;
        int p = start;

        if (skipWhiteSpace)
        {
            while (file.Buffer[p] != (byte)'\n')
            {
                if (!loc.IsSpace(file.Buffer[p]))
                {
                    if (!skipLeadingWhiteSpace)
                        p = start;
                    break;
                }
                p++;
            }
        }

        if (newline - p != trivialLength)
        {
            if (!s.HasIgnoreRegexp)
                return false;
            var span = new ReadOnlySpan<byte>(file.Buffer, start, len);
            foreach (var re in s.IgnoreRegexes)
                if (re.IsMatch(span))
                    return true;
            return false;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void PrintNormalScript(Session s, Change? script)
    {
        PrintScript(script, FindChange, h => PrintNormalHunk(s, h));
    }

    private static void PrintNormalHunk(Session s, Change hunk)
    {
        var changes = AnalyzeHunk(s, hunk, out long first0, out long last0,
                                  out long first1, out long last1);
        if (changes == Changes.Unchanged)
            return;

        BeginOutput(s);

        s.SetColor(ColorContext.Line);
        PrintNumberRange(s, (byte)',', s.Curr.File[0], first0, last0);
        s.Out.Byte((byte)"\0dac"[(int)changes]);
        PrintNumberRange(s, (byte)',', s.Curr.File[1], first1, last1);
        s.SetColor(ColorContext.Reset);
        s.Out.Byte((byte)'\n');

        if ((changes & Changes.Old) != 0)
        {
            for (long i = first0; i <= last0; i++)
            {
                s.SetColor(ColorContext.Delete);
                Print1Line(s, "<", s.Curr.File[0], i, true);
                s.SetColor(ColorContext.Reset);
                if (s.Curr.File[0].Buffer[s.Curr.File[0].LineLimit(i) - 1] == (byte)'\n')
                    s.Out.Byte((byte)'\n');
            }
        }

        if (changes == Changes.Changed)
            s.Out.Ascii("---\n");

        if ((changes & Changes.New) != 0)
        {
            for (long i = first1; i <= last1; i++)
            {
                s.SetColor(ColorContext.Add);
                Print1Line(s, ">", s.Curr.File[1], i, true);
                s.SetColor(ColorContext.Reset);
                if (s.Curr.File[1].Buffer[s.Curr.File[1].LineLimit(i) - 1] == (byte)'\n')
                    s.Out.Byte((byte)'\n');
            }
        }
    }

    public static void PrintEdScript(Session s, Change? script)
    {
        PrintScript(script, FindChange, h => PrintEdHunk(s, h));
    }

    private static void PrintEdHunk(Session s, Change hunk)
    {
        var changes = AnalyzeHunk(s, hunk, out long f0, out long l0, out long f1, out long l1);
        if (changes == Changes.Unchanged)
            return;

        BeginOutput(s);
        PrintNumberRange(s, (byte)',', s.Curr.File[0], f0, l0);
        s.Out.Byte((byte)"\0dac"[(int)changes]);
        s.Out.Byte((byte)'\n');

        if (changes != Changes.Old)
        {
            bool insertMode = true;
            for (long i = f1; i <= l1; i++)
            {
                if (!insertMode)
                {
                    s.Out.Ascii("a\n");
                    insertMode = true;
                }

                int start = s.Curr.File[1].LineStart(i);
                if (s.Curr.File[1].Buffer[start] == (byte)'.'
                    && start + 1 < s.Curr.File[1].Buffer.Length
                    && s.Curr.File[1].Buffer[start + 1] == (byte)'\n')
                {
                    s.Out.Ascii("..\n.\ns/.//\n");
                    insertMode = false;
                }
                else
                    Print1Line(s, "", s.Curr.File[1], i, false);
            }
            if (insertMode)
                s.Out.Ascii(".\n");
        }
    }

    public static void PrintForwardEdScript(Session s, Change? script)
    {
        PrintScript(script, FindChange, h => PrintForwardEdHunk(s, h));
    }

    private static void PrintForwardEdHunk(Session s, Change hunk)
    {
        var changes = AnalyzeHunk(s, hunk, out long f0, out long l0, out long f1, out long l1);
        if (changes == Changes.Unchanged)
            return;

        BeginOutput(s);
        s.Out.Byte((byte)"\0dac"[(int)changes]);
        PrintNumberRange(s, (byte)' ', s.Curr.File[0], f0, l0);
        s.Out.Byte((byte)'\n');

        if (changes == Changes.Old)
            return;

        for (long i = f1; i <= l1; i++)
            Print1Line(s, "", s.Curr.File[1], i, false);
        s.Out.Ascii(".\n");
    }

    public static void PrintRcsScript(Session s, Change? script)
    {
        PrintScript(script, FindChange, h => PrintRcsHunk(s, h));
    }

    private static void PrintRcsHunk(Session s, Change hunk)
    {
        var changes = AnalyzeHunk(s, hunk, out long f0, out long l0, out long f1, out long l1);
        if (changes == Changes.Unchanged)
            return;

        BeginOutput(s);
        s.Curr.File[0].TranslateRange(f0, l0, out long tf0, out long tl0);

        if ((changes & Changes.Old) != 0)
        {
            s.Out.Ascii("d");
            s.Out.Int(tf0);
            s.Out.Byte((byte)' ');
            s.Out.Int(tf0 <= tl0 ? tl0 - tf0 + 1 : 1);
            s.Out.Byte((byte)'\n');
        }

        if ((changes & Changes.New) != 0)
        {
            s.Curr.File[1].TranslateRange(f1, l1, out long tf1, out long tl1);
            s.Out.Ascii("a");
            s.Out.Int(tl0);
            s.Out.Byte((byte)' ');
            s.Out.Int(tf1 <= tl1 ? tl1 - tf1 + 1 : 1);
            s.Out.Byte((byte)'\n');
            for (long i = f1; i <= l1; i++)
                Print1Line(s, "", s.Curr.File[1], i, false);
        }
    }

    public static void PrintContextScript(Session s, Change? script, bool unidiff)
    {
        if (s.Opt.IgnoreBlankLines || s.HasIgnoreRegexp)
            MarkIgnorable(s, script);
        else
            for (Change? e = script; e != null; e = e.Link)
                e.Ignore = false;

        s.FindFunctionLastSearch = -s.Curr.File[0].PrefixLines;
        s.FindFunctionLastMatch = long.MaxValue;

        if (unidiff)
            PrintScript(script, h => FindHunk(s, h), h => PrintUnidiffHunk(s, h));
        else
            PrintScript(script, h => FindHunk(s, h), h => PrintContextHunk(s, h));
    }

    private static void MarkIgnorable(Session s, Change? script)
    {
        while (script != null)
        {
            Change? next = script.Link;
            script.Link = null;
            var changes = AnalyzeHunk(s, script, out _, out _, out _, out _);
            script.Ignore = changes == Changes.Unchanged;
            script.Link = next;
            script = next;
        }
    }

    private static Change FindHunk(Session s, Change script)
    {
        long ignorableThreshold = s.Opt.Context;
        // context.c clamps 2 * context + 1 to LIN_MAX on overflow.
        long nonIgnorableThreshold = s.Opt.Context > (long.MaxValue - 1) / 2
            ? long.MaxValue
            : s.Opt.Context * 2 + 1;

        for (; ; )
        {
            Change? next = script.Link;
            long top0 = script.Line0 + script.Deleted;
            long top1 = script.Line1 + script.Inserted;
            long thresh = next != null && next.Ignore
                ? ignorableThreshold
                : nonIgnorableThreshold;

            if (next == null || thresh <= next.Line0 - top0)
                return script;
            script = next;
        }
    }

    private static void PrintContextFunction(Session s, byte[] functionStart, int length)
    {
        LocaleState loc = Host.LocaleState;
        s.Out.Byte((byte)' ');
        int i = 0;
        while (i < length && loc.IsSpace(functionStart[i]) && functionStart[i] != (byte)'\n')
            i++;
        int j = i;
        while (j < i + 40 && j < length && functionStart[j] != (byte)'\n')
            j++;
        while (i < j && loc.IsSpace(functionStart[j - 1]))
            j--;
        s.Out.Bytes(new ReadOnlySpan<byte>(functionStart, i, j - i));
    }

    private static byte[]? FindFunction(Session s, FileData file, long linenum)
    {
        long i = linenum;
        long last = s.FindFunctionLastSearch;
        s.FindFunctionLastSearch = i;

        while (last <= --i)
        {
            int start = file.LineStart(i);
            int end = file.LineLimit(i);
            int len = end - start - 1;
            if (len < 0) len = 0;
            var span = new ReadOnlySpan<byte>(file.Buffer, start, len);
            foreach (var re in s.FunctionRegexes)
            {
                if (re.IsMatch(span))
                {
                    s.FindFunctionLastMatch = i;
                    return file.Buffer[start..end];
                }
            }
        }

        if (s.FindFunctionLastMatch != long.MaxValue)
        {
            int start = file.LineStart(s.FindFunctionLastMatch);
            int end = file.LineLimit(s.FindFunctionLastMatch);
            return file.Buffer[start..end];
        }

        return null;
    }

    private static void PrintContextHunk(Session s, Change hunk)
    {
        var changes = AnalyzeHunk(s, hunk, out long first0, out long last0,
                                  out long first1, out long last1);
        if (changes == Changes.Unchanged)
            return;

        long minusPrefixLines = -s.Curr.File[0].PrefixLines;
        first0 = Math.Max(first0 - s.Opt.Context, minusPrefixLines);
        first1 = Math.Max(first1 - s.Opt.Context, minusPrefixLines);
        if (last0 < s.Curr.File[0].ValidLines - s.Opt.Context)
            last0 += s.Opt.Context;
        else
            last0 = s.Curr.File[0].ValidLines - 1;
        if (last1 < s.Curr.File[1].ValidLines - s.Opt.Context)
            last1 += s.Opt.Context;
        else
            last1 = s.Curr.File[1].ValidLines - 1;

        byte[]? function = null;
        if (s.HasFunctionRegexp)
            function = FindFunction(s, s.Curr.File[0], first0);

        BeginOutput(s);

        s.Out.Ascii("***************");
        if (function != null)
            PrintContextFunction(s, function, function.Length);
        s.Out.Byte((byte)'\n');

        s.SetColor(ColorContext.Line);
        s.Out.Ascii("*** ");
        PrintContextNumberRange(s, s.Curr.File[0], first0, last0);
        s.Out.Ascii(" ****");
        s.SetColor(ColorContext.Reset);
        s.Out.Byte((byte)'\n');

        if ((changes & Changes.Old) != 0)
        {
            Change? next = hunk;
            for (long i = first0; i <= last0; i++)
            {
                s.SetColor(ColorContext.Delete);
                while (next != null && next.Line0 + next.Deleted <= i)
                    next = next.Link;

                string prefix = " ";
                if (next != null && next.Line0 <= i)
                    prefix = next.Inserted > 0 ? "!" : "-";

                Print1Line(s, prefix, s.Curr.File[0], i, true);
                s.SetColor(ColorContext.Reset);
                if (s.Curr.File[0].Buffer[s.Curr.File[0].LineLimit(i) - 1] == (byte)'\n')
                    s.Out.Byte((byte)'\n');
            }
        }

        s.SetColor(ColorContext.Line);
        s.Out.Ascii("--- ");
        PrintContextNumberRange(s, s.Curr.File[1], first1, last1);
        s.Out.Ascii(" ----");
        s.SetColor(ColorContext.Reset);
        s.Out.Byte((byte)'\n');

        if ((changes & Changes.New) != 0)
        {
            Change? next = hunk;
            for (long i = first1; i <= last1; i++)
            {
                s.SetColor(ColorContext.Add);
                while (next != null && next.Line1 + next.Inserted <= i)
                    next = next.Link;

                string prefix = " ";
                if (next != null && next.Line1 <= i)
                    prefix = next.Deleted > 0 ? "!" : "+";

                Print1Line(s, prefix, s.Curr.File[1], i, true);
                s.SetColor(ColorContext.Reset);
                if (s.Curr.File[1].Buffer[s.Curr.File[1].LineLimit(i) - 1] == (byte)'\n')
                    s.Out.Byte((byte)'\n');
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void PrintUnidiffHunk(Session s, Change hunk)
    {
        if (AnalyzeHunk(s, hunk, out long first0, out long last0,
                        out long first1, out long last1) == Changes.Unchanged)
            return;

        long minusPrefixLines = -s.Curr.File[0].PrefixLines;
        first0 = Math.Max(first0 - s.Opt.Context, minusPrefixLines);
        first1 = Math.Max(first1 - s.Opt.Context, minusPrefixLines);
        if (last0 < s.Curr.File[0].ValidLines - s.Opt.Context)
            last0 += s.Opt.Context;
        else
            last0 = s.Curr.File[0].ValidLines - 1;
        if (last1 < s.Curr.File[1].ValidLines - s.Opt.Context)
            last1 += s.Opt.Context;
        else
            last1 = s.Curr.File[1].ValidLines - 1;

        byte[]? function = null;
        if (s.HasFunctionRegexp)
            function = FindFunction(s, s.Curr.File[0], first0);

        BeginOutput(s);

        s.SetColor(ColorContext.Line);
        s.Out.Ascii("@@ -");
        PrintUnidiffNumberRange(s, s.Curr.File[0], first0, last0);
        s.Out.Ascii(" +");
        PrintUnidiffNumberRange(s, s.Curr.File[1], first1, last1);
        s.Out.Ascii(" @@");
        s.SetColor(ColorContext.Reset);
        if (function != null)
            PrintContextFunction(s, function, function.Length);
        s.Out.Byte((byte)'\n');

        Change? next = hunk;
        long i = first0;
        long j = first1;

        while (i <= last0 || j <= last1)
        {
            if (next == null || i < next.Line0)
            {
                int start = s.Curr.File[0].LineStart(i);
                if (!(s.Opt.SuppressBlankEmpty && start < s.Curr.File[0].Buffer.Length
                      && s.Curr.File[0].Buffer[start] == (byte)'\n'))
                    s.Out.Byte((byte)(s.Opt.InitialTab ? '\t' : ' '));
                Print1Line(s, null, s.Curr.File[0], i++, false);
                j++;
            }
            else
            {
                long k = next.Deleted;
                while (k-- != 0)
                {
                    int start = s.Curr.File[0].LineStart(i);
                    s.SetColor(ColorContext.Delete);
                    s.Out.Byte((byte)'-');
                    if (s.Opt.InitialTab
                        && !(s.Opt.SuppressBlankEmpty && start < s.Curr.File[0].Buffer.Length
                             && s.Curr.File[0].Buffer[start] == (byte)'\n'))
                        s.Out.Byte((byte)'\t');
                    Print1Line(s, null, s.Curr.File[0], i, true);
                    s.SetColor(ColorContext.Reset);
                    i++;
                    if (s.Curr.File[0].Buffer[s.Curr.File[0].LineLimit(i - 1) - 1] == (byte)'\n')
                        s.Out.Byte((byte)'\n');
                }

                k = next.Inserted;
                while (k-- != 0)
                {
                    int start = s.Curr.File[1].LineStart(j);
                    s.SetColor(ColorContext.Add);
                    s.Out.Byte((byte)'+');
                    if (s.Opt.InitialTab
                        && !(s.Opt.SuppressBlankEmpty && start < s.Curr.File[1].Buffer.Length
                             && s.Curr.File[1].Buffer[start] == (byte)'\n'))
                        s.Out.Byte((byte)'\t');
                    Print1Line(s, null, s.Curr.File[1], j, true);
                    s.SetColor(ColorContext.Reset);
                    j++;
                    if (s.Curr.File[1].Buffer[s.Curr.File[1].LineLimit(j - 1) - 1] == (byte)'\n')
                        s.Out.Byte((byte)'\n');
                }

                next = next.Link;
            }
        }
    }
}
