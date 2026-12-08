// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace DiffUtils;

/// <summary>
/// Port of the subset of GNU coreutils pr that diff -l uses: a single
/// column with the default page length of 66 lines, a five-line centred
/// header, five footer lines, no line truncation, and form feeds in the
/// input starting new pages.  (Called as "pr -h NAME".)
/// </summary>
internal static class Paginator
{
    public static void Write(Output output, byte[] data, string header, DateTime time)
    {
        if (data.Length == 0)
            return;
        new Worker(output, header, time).Run(data);
    }

    private enum Status
    {
        Open,
        OnHold,
        Closed,
    }

    private sealed class Worker
    {
        private const int LinesPerPage = 66;
        private const int LinesPerHeader = 5;
        private const int LinesPerFooter = 5;
        private const int LinesPerBody = LinesPerPage - LinesPerHeader - LinesPerFooter;
        private const int PageWidth = 72;
        private const int NoPushback = -2;

        private readonly Output _out;
        private readonly byte[] _header;
        private readonly int _headerWidth;
        private readonly string _dateText;

        private byte[] _input = Array.Empty<byte>();
        private int _pos;
        private int _pushback = NoPushback;
        private int _pageNumber = 1;
        private bool _printHeader = true;
        private bool _fullPagePrinted;
        private Status _status = Status.Open;

        public Worker(Output output, string header, DateTime time)
        {
            _out = output;
            _header = Encoding.UTF8.GetBytes(header);
            _headerWidth = MeasureWidth(_header);
            _dateText = FormatDate(time);
        }

        /// <summary>
        /// gnulib mbswidth(text, 0): printable characters count their display
        /// width, controls count zero, encoding errors count one per byte.
        /// </summary>
        private static int MeasureWidth(byte[] text)
        {
            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                byte b = text[i];
                if (b < 0x80)
                {
                    if (b >= 0x20 && b != 0x7f)
                        width++;
                    continue;
                }
                if (!Locale.IsUnicodeText)
                {
                    width++;
                    continue;
                }
                Mcel g = Locale.ScanEncoded(text, i, text.Length);
                if (g.IsError)
                    width++;
                else if (Unicode.IsPrint(g.Ch))
                    width += Unicode.Width(g.Ch);
                i += g.Len - 1;
            }
            return width;
        }

        private static string FormatDate(DateTime time)
        {
            if (Host.Settings.PosixlyCorrect && !Unicode.HardTimeLocale)
            {
                // pr's fallback format when LC_TIME is not a "hard" locale:
                // "%b %e %H:%M %Y", with %e space padded.
                return time.ToString("MMM", CultureInfo.InvariantCulture) + " " +
                       time.Day.ToString(CultureInfo.InvariantCulture).PadLeft(2) + " " +
                       time.ToString("HH:mm", CultureInfo.InvariantCulture) + " " +
                       time.ToString("yyyy", CultureInfo.InvariantCulture);
            }
            return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public void Run(byte[] data)
        {
            _input = data;
            while (PrintPage())
            {
            }
        }

        /// <summary>Port of pr.c print_page for one column, extremities on.</summary>
        private bool PrintPage()
        {
            if (_status == Status.Closed)
                return false;

            _printHeader = true;
            bool printedAnything = false;
            int linesLeft = LinesPerBody;

            while (linesLeft > 0 && _status == Status.Open)
            {
                bool padVertically = ReadLine();
                printedAnything |= padVertically;
                if (padVertically)
                {
                    _out.Byte((byte)'\n');
                    linesLeft--;
                }
            }

            if (linesLeft == 0 && _status == Status.Open)
                _fullPagePrinted = true;

            if (printedAnything)
                PadDown(linesLeft + LinesPerFooter);

            _pageNumber++;
            if (_status == Status.OnHold)
                _status = Status.Open;
            return true;
        }

        /// <summary>
        /// Port of pr.c read_line for a single, non-truncating column.  Returns
        /// whether a line was actually emitted (pad_vertically).
        /// </summary>
        private bool ReadLine()
        {
            int c = Getc();
            if (c == '\f' && _fullPagePrinted)
            {
                // Ignore a form feed immediately following a full page.
                c = Getc();
                if (c == '\n')
                    c = Getc();
            }
            _fullPagePrinted = false;

            if (c == '\f')
            {
                int next = Getc();
                if (next != '\n')
                    Ungetc(next);
                bool printed = _printHeader;
                if (printed)
                    PrintHeader();
                _status = Status.OnHold;
                return printed;
            }

            if (c == -1)
            {
                _status = Status.Closed;
                return false;
            }

            if (_printHeader)
                PrintHeader();
            if (c == '\n')
                return true;

            _out.Byte((byte)c);
            while (true)
            {
                c = Getc();
                if (c == '\n')
                    return true;
                if (c == -1)
                {
                    _status = Status.Closed;
                    return true;
                }
                if (c == '\f')
                {
                    int next = Getc();
                    if (next != '\n')
                        Ungetc(next);
                    _status = Status.OnHold;
                    return true;
                }
                _out.Byte((byte)c);
            }
        }

        /// <summary>Port of pr.c print_header: five lines, centred text.</summary>
        private void PrintHeader()
        {
            _printHeader = false;

            _out.Ascii("\n\n");
            _out.Text(_dateText);

            string pageText = "Page " +
                _pageNumber.ToString(CultureInfo.InvariantCulture);
            int available = PageWidth - _dateText.Length - _headerWidth - pageText.Length;
            if (available < 0)
                available = 0;
            int lhs = available >> 1;
            int rhs = available - lhs;

            WriteSpaces(Math.Max(lhs, 1));
            _out.Bytes(_header);
            WriteSpaces(Math.Max(rhs, 1));
            _out.Text(pageText);
            _out.Ascii("\n\n\n");
        }

        private void PadDown(int lines)
        {
            for (int i = 0; i < lines; i++)
                _out.Byte((byte)'\n');
        }

        private void WriteSpaces(int count)
        {
            for (int i = 0; i < count; i++)
                _out.Byte((byte)' ');
        }

        private int Getc()
        {
            if (_pushback != NoPushback)
            {
                int c = _pushback;
                _pushback = NoPushback;
                return c;
            }
            return _pos < _input.Length ? _input[_pos++] : -1;
        }

        private void Ungetc(int c)
        {
            if (c != -1)
                _pushback = c;
        }
    }
}
