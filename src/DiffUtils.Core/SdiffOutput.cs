// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

/// <summary>Port of GNU diff's side.c (sdiff -y output).</summary>
internal static class SdiffOutput
{
    public static void PrintScript(Session s, Change? script)
    {
        OutputRoutines.BeginOutput(s);

        long next0 = -s.Curr.File[0].PrefixLines;
        long next1 = -s.Curr.File[1].PrefixLines;

        OutputRoutines.PrintScript(script, OutputRoutines.FindChange, hunk =>
        {
            var changes = OutputRoutines.AnalyzeHunk(s, hunk, out long first0,
                out long last0, out long first1, out long last1);
            if (changes == Changes.Unchanged) return;

            PrintCommonLines(s, ref next0, ref next1, first0, first1);

            if (s.Opt.SdiffMergeAssist)
                s.Out.Ascii($"c{last0 - first0 + 1},{last1 - first1 + 1}\n");

            if (changes == Changes.Changed)
            {
                long i = first0, j = first1;
                for (; i <= last0 && j <= last1; i++, j++)
                    Print1SdiffLine(s, s.Curr.File[0], i, (byte)'|', s.Curr.File[1], j);

                changes = (i <= last0 ? Changes.Old : Changes.Unchanged)
                        | (j <= last1 ? Changes.New : Changes.Unchanged);
                next0 = first0 = i;
                next1 = first1 = j;
            }

            if ((changes & Changes.New) != 0)
            {
                long j;
                for (j = first1; j <= last1; ++j)
                    Print1SdiffLine(s, null, 0, (byte)'>', s.Curr.File[1], j);
                next1 = j;
            }

            if ((changes & Changes.Old) != 0)
            {
                long i;
                for (i = first0; i <= last0; ++i)
                    Print1SdiffLine(s, s.Curr.File[0], i, (byte)'<', null, 0);
                next0 = i;
            }
        });

        PrintCommonLines(s, ref next0, ref next1,
            s.Curr.File[0].ValidLines, s.Curr.File[1].ValidLines);
    }

    private static void PrintCommonLines(Session s, ref long next0, ref long next1,
                                         long limit0, long limit1)
    {
        long i0 = next0, i1 = next1;

        if (!s.Opt.SuppressCommonLines && (i0 != limit0 || i1 != limit1))
        {
            if (s.Opt.SdiffMergeAssist)
                s.Out.Ascii($"i{limit0 - i0},{limit1 - i1}\n");

            if (!s.Opt.LeftColumn)
            {
                while (i0 != limit0 && i1 != limit1)
                    Print1SdiffLine(s, s.Curr.File[0], i0++, (byte)' ',
                        s.Curr.File[1], i1++);
                while (i1 != limit1)
                    Print1SdiffLine(s, null, 0, (byte)')', s.Curr.File[1], i1++);
            }
            while (i0 != limit0)
                Print1SdiffLine(s, s.Curr.File[0], i0++, (byte)'(', null, 0);
        }

        next0 = limit0;
        next1 = limit1;
    }

    private static void Print1SdiffLine(Session s, FileData? left, long line0,
                                        byte sep, FileData? right, long line1)
    {
        long halfWidth = s.Opt.SdiffHalfWidth;
        long column2 = s.Opt.SdiffColumn2Offset;
        long col = 0;
        bool putNewline = false;
        bool colorToReset = false;

        if (sep == (byte)'<')
        {
            s.SetColor(ColorContext.Delete);
            colorToReset = true;
        }
        else if (sep == (byte)'>')
        {
            s.SetColor(ColorContext.Add);
            colorToReset = true;
        }

        if (left != null)
        {
            putNewline |= EndsWithNewline(left, line0);
            col = PrintHalfLine(s, left, line0, 0, halfWidth);
        }

        if (sep != (byte)' ')
        {
            col = TabFromTo(s, col, (halfWidth + column2 - 1) >> 1) + 1;
            if (sep == (byte)'|' && putNewline != EndsWithNewline(right!, line1))
                sep = putNewline ? (byte)'/' : (byte)'\\';
            s.Out.Byte(sep);
        }

        if (right != null)
        {
            putNewline |= EndsWithNewline(right, line1);
            if (right.LineStart(line1) < right.Buffer.Length
                && right.Buffer[right.LineStart(line1)] != (byte)'\n')
            {
                col = TabFromTo(s, col, column2);
                PrintHalfLine(s, right, line1, col, halfWidth);
            }
        }

        if (putNewline)
            s.Out.Byte((byte)'\n');

        if (colorToReset)
            s.SetColor(ColorContext.Reset);
    }

    private static bool EndsWithNewline(FileData file, long line)
    {
        int limit = file.LineLimit(line);
        return limit > file.LineStart(line) && file.Buffer[limit - 1] == (byte)'\n';
    }

    private static long TabFromTo(Session s, long from, long to)
    {
        if (!s.Opt.ExpandTabs)
        {
            long tabSize = s.Opt.Tabsize;
            for (long tab = from + tabSize - from % tabSize; tab <= to; tab += tabSize)
            {
                s.Out.Byte((byte)'\t');
                from = tab;
            }
        }
        while (from++ < to)
            s.Out.Byte((byte)' ');
        return to;
    }

    private static long PrintHalfLine(Session s, FileData file, long line,
                                      long indent, long outBound)
    {
        LocaleState loc = Host.LocaleState;
        long inPosition = 0;
        long outPosition = 0;
        int start = file.LineStart(line);
        int limit = file.LineLimit(line);
        int p = start;

        while (p < limit)
        {
            byte c = file.Buffer[p++];

            switch (c)
            {
                case (byte)'\t':
                    {
                        long spaces = s.Opt.Tabsize - inPosition % s.Opt.Tabsize;
                        long tabstop = inPosition + spaces;
                        if (inPosition == outPosition)
                        {
                            if (s.Opt.ExpandTabs)
                            {
                                if (outBound < tabstop) tabstop = outBound;
                                for (; outPosition < tabstop; outPosition++)
                                    s.Out.Byte((byte)' ');
                            }
                            else if (tabstop < outBound)
                            {
                                outPosition = tabstop;
                                s.Out.Byte(c);
                            }
                        }
                        inPosition = tabstop;
                    }
                    break;

                case (byte)'\r':
                    s.Out.Byte(c);
                    TabFromTo(s, 0, indent);
                    inPosition = outPosition = 0;
                    break;

                case (byte)'\b':
                    if (inPosition != 0 && --inPosition < outBound)
                    {
                        if (outPosition <= inPosition)
                            for (; outPosition < inPosition; outPosition++)
                                s.Out.Byte((byte)' ');
                        else
                        {
                            outPosition = inPosition;
                            s.Out.Byte(c);
                        }
                    }
                    break;

                case (byte)'\n':
                    return outPosition;

                case 0:
                case 7:
                case 12:
                case 11:
                    if (inPosition <= outBound)
                        s.Out.Byte(c);
                    break;

                default:
                    {
                        if (loc.IsUnicodeText && c >= 0x80)
                        {
                            int byteStart = p - 1;
                            Mcel g = loc.ScanEncoded(file.Buffer, byteStart, limit);
                            int width = g.Err != 0 ? 1 : Unicode.Width(g.Ch);
                            if (0 < width)
                                inPosition += width;
                            if (inPosition <= outBound)
                            {
                                outPosition = inPosition;
                                s.Out.Bytes(new ReadOnlySpan<byte>(file.Buffer, byteStart, g.Len));
                            }
                            p = byteStart + g.Len;
                        }
                        else
                        {
                            // GNU takes the width from wcwidth; in the unibyte C
                            // locale only printable characters advance the column.
                            int width = loc.DisplayWidth(c);
                            inPosition += width;
                            if (inPosition <= outBound)
                            {
                                outPosition = inPosition;
                                s.Out.Byte(c);
                            }
                        }
                    }
                    break;
            }
        }

        return outPosition;
    }
}
