// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace DiffUtils;

/// <summary>Port of GNU diff's ifdef.c.</summary>
internal static class IfdefOutput
{
    private sealed class Group
    {
        public FileData File = new();
        public long From;
        public long Upto;
    }

    public static void PrintScript(Session s, Change? script)
    {
        long next0 = -s.Curr.File[0].PrefixLines;
        long next1 = -s.Curr.File[1].PrefixLines;

        OutputRoutines.PrintScript(script, OutputRoutines.FindChange, hunk =>
        {
            var changes = OutputRoutines.AnalyzeHunk(s, hunk, out long first0,
                out long last0, out long first1, out long last1);
            if (changes == Changes.Unchanged) return;

            OutputRoutines.BeginOutput(s);

            if (next0 < first0 || next1 < first1)
                FormatIfdef(s, s.Opt.GroupFormat[(int)Changes.Unchanged]!,
                    next0, first0, next1, first1);

            next0 = last0 + 1;
            next1 = last1 + 1;
            FormatIfdef(s, s.Opt.GroupFormat[(int)changes]!,
                first0, next0, first1, next1);
        });

        if (next0 < s.Curr.File[0].ValidLines || next1 < s.Curr.File[1].ValidLines)
        {
            OutputRoutines.BeginOutput(s);
            FormatIfdef(s, s.Opt.GroupFormat[(int)Changes.Unchanged]!,
                next0, s.Curr.File[0].ValidLines, next1, s.Curr.File[1].ValidLines);
        }
    }

    private static void FormatIfdef(Session s, string format,
                                    long beg0, long end0, long beg1, long end1)
    {
        var groups = new[]
        {
            new Group { File = s.Curr.File[0], From = beg0, Upto = end0 },
            new Group { File = s.Curr.File[1], From = beg1, Upto = end1 },
        };
        FormatGroup(s, s.Out, format, 0, '\0', groups);
    }

    private static int FormatGroup(Session s, Output? output, string format, int start,
                                   char endChar, Group[] groups)
    {
        int f = start;
        while (f < format.Length && format[f] != endChar)
        {
            char c = format[f];
            int f1 = f + 1;
            f = f1;

            if (c == '%')
            {
                if (f >= format.Length)
                {
                    c = '%';
                    f = f1;
                }
                else
                {
                    char d = format[f++];
                    switch (d)
                    {
                        case '%':
                            break;

                        case '(':
                            {
                                long[] value = new long[2];
                                bool bad = false;
                                for (int i = 0; i < 2; i++)
                                {
                                    if (f < format.Length && char.IsAsciiDigit(format[f]))
                                    {
                                        int begin = f;
                                        while (f < format.Length && char.IsAsciiDigit(format[f])) f++;
                                        if (!long.TryParse(format.AsSpan(begin, f - begin),
                                                NumberStyles.None, CultureInfo.InvariantCulture,
                                                out value[i]))
                                        {
                                            bad = true;
                                            break;
                                        }
                                    }
                                    else
                                    {
                                        value[i] = GroupsLetterValue(groups,
                                            f < format.Length ? format[f] : '\0');
                                        if (value[i] < 0)
                                        {
                                            bad = true;
                                            break;
                                        }
                                        f++;
                                    }

                                    char expect = i == 0 ? '=' : '?';
                                    if (f >= format.Length || format[f++] != expect)
                                    {
                                        bad = true;
                                        break;
                                    }
                                }

                                if (bad)
                                {
                                    c = '%';
                                    f = f1;
                                    break;
                                }

                                bool equal = value[0] == value[1];
                                Output? thenOut = equal ? output : null;
                                Output? elseOut = equal ? null : output;
                                f = FormatGroup(s, thenOut, format, f, ':', groups);
                                if (f < format.Length)
                                {
                                    f = FormatGroup(s, elseOut, format, f + 1, ')', groups);
                                    if (f < format.Length) f++;
                                }
                            }
                            continue;

                        case '<':
                            PrintLines(s, output, s.Opt.LineFormat[(int)Changes.Old]!,
                                groups[0]);
                            continue;

                        case '=':
                            PrintLines(s, output, s.Opt.LineFormat[(int)Changes.Unchanged]!,
                                groups[0]);
                            continue;

                        case '>':
                            PrintLines(s, output, s.Opt.LineFormat[(int)Changes.New]!,
                                groups[1]);
                            continue;

                        default:
                            {
                                int end = DoPrintfSpec(s, output, format, f - 2,
                                    null, 0, groups);
                                if (end >= 0)
                                {
                                    f = end;
                                    continue;
                                }
                                c = '%';
                                f = f1;
                            }
                            break;
                    }
                }
            }

            output?.Byte((byte)c);
        }

        return f;
    }

    private static long GroupsLetterValue(Group[] groups, char letter)
    {
        int g = 0;
        switch (letter)
        {
            case 'E': letter = 'e'; g = 1; break;
            case 'F': letter = 'f'; g = 1; break;
            case 'L': letter = 'l'; g = 1; break;
            case 'M': letter = 'm'; g = 1; break;
            case 'N': letter = 'n'; g = 1; break;
        }

        var group = groups[g];
        return letter switch
        {
            'e' => group.File.TranslateLineNumber(group.From) - 1,
            'f' => group.File.TranslateLineNumber(group.From),
            'l' => group.File.TranslateLineNumber(group.Upto) - 1,
            'm' => group.File.TranslateLineNumber(group.Upto),
            'n' => group.Upto - group.From,
            _ => -1,
        };
    }

    private static void PrintLines(Session s, Output? output, string format, Group group)
    {
        if (output == null) return;

        for (long line = group.From; line < group.Upto; line++)
        {
            int f = 0;
            while (f < format.Length)
            {
                char c = format[f];
                int f1 = f + 1;
                f = f1;

                if (c == '%')
                {
                    if (f >= format.Length)
                    {
                        output.Byte((byte)'%');
                        continue;
                    }
                    char d = format[f++];
                    switch (d)
                    {
                        case '%':
                            break;

                        case 'l':
                            OutputRoutines.Output1Line(s, group.File.Buffer,
                                group.File.LineStart(line),
                                group.File.LineLimit(line) -
                                    (group.File.Buffer[group.File.LineLimit(line) - 1] == (byte)'\n'
                                        ? 1 : 0),
                                "", null);
                            continue;

                        case 'L':
                            OutputRoutines.Output1Line(s, group.File.Buffer,
                                group.File.LineStart(line), group.File.LineLimit(line),
                                "", null);
                            continue;

                        default:
                            {
                                int end = DoPrintfSpec(s, output, format, f - 2,
                                    group.File, line, null);
                                if (end >= 0)
                                {
                                    f = end;
                                    continue;
                                }
                                output.Byte((byte)'%');
                                f = f1;
                                continue;
                            }
                    }
                }

                output.Byte((byte)c);
            }
        }
    }

    /// <summary>
    /// Parse a printf-style specification beginning at SPEC_START (a '%').
    /// Returns the index just past it, or -1 if the spec is not valid.
    /// </summary>
    private static int DoPrintfSpec(Session s, Output? output, string format, int specStart,
                                    FileData? file, long n, Group[]? groups)
    {
        int f = specStart;
        if (f >= format.Length || format[f] != '%') return -1;
        f++;

        int flagsStart = f;
        while (f < format.Length && (format[f] == '-' || format[f] == '\'' || format[f] == '0'))
            f++;
        int widthStart = f;
        while (f < format.Length && char.IsAsciiDigit(format[f])) f++;
        int precisionStart = -1, precisionLength = 0;
        if (f < format.Length && format[f] == '.')
        {
            f++;
            precisionStart = f;
            while (f < format.Length && char.IsAsciiDigit(format[f])) f++;
            precisionLength = f - precisionStart;
        }

        if (f >= format.Length) return -1;
        char conv = format[f++];
        if (f >= format.Length) return -1;
        char c1 = format[f++];

        long value;
        switch (conv)
        {
            case 'c':
                {
                    if (c1 != '\'') return -1;
                    int pos = ScanCharLiteral(format, f, out byte ch);
                    if (pos < 0) return -1;
                    output?.Byte(ch);
                    return pos;
                }

            case 'd':
            case 'o':
            case 'x':
            case 'X':
                if (file != null)
                {
                    if (c1 != 'n') return -1;
                    value = file.TranslateLineNumber(n);
                }
                else
                {
                    value = GroupsLetterValue(groups!, c1);
                    if (value < 0) return -1;
                }
                break;

            default:
                return -1;
        }

        if (output != null)
        {
            string flagText = format[flagsStart..widthStart];
            string widthText = format[widthStart..(precisionStart >= 0
                ? precisionStart - 1 : f - 2)];
            int width = widthText.Length == 0
                ? 0
                : int.Parse(widthText, CultureInfo.InvariantCulture);
            int precision = precisionLength == 0
                ? 0
                : int.Parse(format.AsSpan(precisionStart, precisionLength),
                    CultureInfo.InvariantCulture);
            bool left = flagText.Contains('-');
            bool zero = flagText.Contains('0') && !left;

            string digits = conv switch
            {
                'd' => value.ToString(CultureInfo.InvariantCulture),
                'o' => Convert.ToString(value, 8),
                'x' => value.ToString("x", CultureInfo.InvariantCulture),
                'X' => value.ToString("X", CultureInfo.InvariantCulture),
                _ => value.ToString(CultureInfo.InvariantCulture),
            };

            if (precision > digits.Length)
                digits = new string('0', precision - digits.Length) + digits;

            if (width > digits.Length)
            {
                int pad = width - digits.Length;
                if (left)
                    digits += new string(' ', pad);
                else if (zero)
                    digits = new string('0', pad) + digits;
                else
                    digits = new string(' ', pad) + digits;
            }

            output.Ascii(digits);
        }

        return f;
    }

    private static int ScanCharLiteral(string format, int start, out byte value)
    {
        value = 0;
        int p = start;
        if (p >= format.Length) return -1;
        char c = format[p++];

        if (c == '\\')
        {
            int valueInt = 0;
            while (p < format.Length && (c = format[p++]) != '\'')
            {
                int digit = c - '0';
                if (digit < 0 || 8 <= digit) return -1;
                valueInt = 8 * valueInt + digit;
            }
            if (p > format.Length) return -1;
            int digits = p - start - 2;
            if (digits < 1 || digits > 3) return -1;
            value = (byte)valueInt;
            return p;
        }

        value = (byte)c;
        if (p >= format.Length || format[p++] != '\'') return -1;
        return p;
    }
}
