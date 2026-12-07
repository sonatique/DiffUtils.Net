// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace DiffUtils;

/// <summary>
/// File reading, prefix/suffix detection, and equivalence-class construction.
/// This is a byte-for-byte port of GNU diff's io.c (C locale, unibyte path).
/// </summary>
internal static class Io
{
    private const int BinaryProbeSize = 65536;

    private static readonly byte[] PrimeOffset =
    {
        0, 0, 1, 1, 3, 1, 3, 1, 5, 3, 3, 9, 3, 1, 3, 19, 15, 1, 5, 1, 3, 9, 3,
        15, 3, 39, 5, 39, 57, 3, 35, 1, 5, 9, 41, 31, 5, 25, 45, 7, 87, 21,
        11, 57, 17, 55, 21, 115, 59, 81, 27, 129, 47, 111, 33, 55, 5, 13, 27,
        55, 93, 1, 57, 25,
    };

    public static bool SameDesc(FileData a, FileData b) => a.Desc >= 0 && a.Desc == b.Desc;

    public static bool ReadFiles(Session s, FileData[] filevec, bool pretendBinary)
    {
        var opt = s.Opt;
        bool skipTest = opt.Text | pretendBinary;
        bool appearsBinary = pretendBinary | Sip(s, filevec[0], skipTest);

        if (!SameDesc(filevec[0], filevec[1]))
            appearsBinary |= Sip(s, filevec[1], skipTest | appearsBinary);
        else
        {
            filevec[1].Buffer = filevec[0].Buffer;
            filevec[1].Buffered = filevec[0].Buffered;
            filevec[1].MissingNewline = filevec[0].MissingNewline;
            filevec[1].Loaded = filevec[0].Loaded;
        }

        if (appearsBinary)
            return true;

        PrepareText(s, filevec[0]);
        if (!SameDesc(filevec[0], filevec[1]))
            PrepareText(s, filevec[1]);
        else
        {
            filevec[1].Buffer = filevec[0].Buffer;
            filevec[1].Buffered = filevec[0].Buffered;
            filevec[1].MissingNewline = filevec[0].MissingNewline;
            filevec[1].Loaded = filevec[0].Loaded;
        }

        FindIdenticalEnds(s, filevec);
        BuildEquivalenceClasses(s, filevec);
        return false;
    }

    private static bool Sip(Session s, FileData f, bool skipTest)
    {
        if (!f.Loaded)
            FileLoader.Load(s, f);

        int dataLength = f.BufferPadded ? f.Buffered : f.Buffer.Length;
        if (f.Kind == FileKind.Nonexistent || dataLength == 0)
        {
            f.Buffer = new byte[16];
            f.Buffered = 0;
            f.BufferPadded = false;
            f.MissingNewline = false;
            return false;
        }

        bool binary = false;
        if (!skipTest)
        {
            int n = Math.Min(dataLength, BinaryProbeSize);
            for (int i = 0; i < n; i++)
                if (f.Buffer[i] == 0) { binary = true; break; }
        }

        f.Buffered = dataLength;
        return binary;
    }

    private static void PrepareText(Session s, FileData f)
    {
        if (f.BufferPadded && !s.Opt.StripTrailingCr)
        {
            int length = f.Buffered;
            if (length != 0 && f.Buffer[length - 1] != (byte)'\n')
            {
                f.Buffer[length++] = (byte)'\n';
                f.MissingNewline = true;
            }
            Array.Clear(f.Buffer, length, f.Buffer.Length - length);
            f.Buffered = length;
            return;
        }

        byte[] raw = f.Buffer;
        int buffered = Math.Min(f.Buffered, raw.Length);
        var b = new byte[buffered + 16];
        Array.Copy(raw, b, buffered);

        if (s.Opt.StripTrailingCr)
        {
            int dst = 0;
            for (int src = 0; src < buffered; src++)
            {
                if (b[src] == (byte)'\r' && src + 1 < buffered && b[src + 1] == (byte)'\n')
                    continue;
                b[dst++] = b[src];
            }
            buffered = dst;
        }

        if (buffered != 0 && b[buffered - 1] != (byte)'\n')
        {
            b[buffered++] = (byte)'\n';
            f.MissingNewline = true;
        }

        Array.Clear(b, buffered, b.Length - buffered);
        f.Buffer = b;
        f.BufferPadded = false;
        f.Buffered = buffered;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FindIdenticalEnds(Session s, FileData[] filevec)
    {
        var opt = s.Opt;
        var f0 = filevec[0];
        var f1 = filevec[1];

        byte[] buffer0 = f0.Buffer;
        byte[] buffer1 = f1.Buffer;
        int n0 = f0.Buffered;
        int n1 = f1.Buffered;

        int p0, p1;

        if (ReferenceEquals(buffer0, buffer1))
        {
            p0 = p1 = n1;
        }
        else
        {
            int lim = Math.Min(n0, n1);
            int p = 0;
            int width = Vector<byte>.Count;
            if (Vector.IsHardwareAccelerated && lim >= width)
            {
                var all = new Vector<byte>(0xFF);
                while (p + width <= lim)
                {
                    var va = new Vector<byte>(buffer0, p);
                    var vb = new Vector<byte>(buffer1, p);
                    var eq = Vector.Equals(va, vb);
                    if (eq != all)
                    {
                        for (int lane = 0; lane < width; lane++)
                        {
                            if (eq[lane] == 0)
                            {
                                p += lane;
                                goto prefixDone;
                            }
                        }
                    }
                    p += width;
                }
            }
        prefixDone:
            while (p < lim && buffer0[p] == buffer1[p])
                p++;
            p0 = p1 = p;

            // Don't mistakenly count a missing newline as part of the prefix.
            if (opt.RobustOutputStyle
                && ((n0 - (f0.MissingNewline ? 1 : 0) < p0)
                    != (n1 - (f1.MissingNewline ? 1 : 0) < p1)))
            {
                p0--;
                p1--;
            }

            // Whole inputs are identical: nothing will be printed (except for
            // --ifdef, which always emits the file), so the line tables can be
            // skipped entirely.
            if (p0 == lim && n0 == n1 && opt.HorizonLines == 0
                && opt.NoDiffMeansNoOutput)
            {
                f0.PrefixEnd = f1.PrefixEnd = n0;
                f0.SuffixBegin = f1.SuffixBegin = n0;
                f0.PrefixLines = f1.PrefixLines = 0;
                f0.BufferedLines = f1.BufferedLines = 0;
                f0.ValidLines = f1.ValidLines = 0;
                return;
            }
        }

        long hor = opt.HorizonLines;
        while (p0 != 0 && (buffer0[p0 - 1] != (byte)'\n' || hor-- != 0))
        {
            p0--;
            p1--;
        }

        f0.PrefixEnd = p0;
        f1.PrefixEnd = p1;

        // Find identical suffix.
        p0 = n0;
        p1 = n1;

        if (!opt.RobustOutputStyle || f0.MissingNewline == f1.MissingNewline)
        {
            int end0 = p0;
            int beg0 = f0.PrefixEnd + (n0 < n1 ? 0 : n0 - n1);

            int width = Vector<byte>.Count;
            if (Vector.IsHardwareAccelerated && p1 >= width)
            {
                var all = new Vector<byte>(0xFF);
                while (p0 - width >= beg0 && p1 - width >= 0)
                {
                    var va = new Vector<byte>(buffer0, p0 - width);
                    var vb = new Vector<byte>(buffer1, p1 - width);
                    var eq = Vector.Equals(va, vb);
                    if (eq != all)
                    {
                        int lane = width - 1;
                        while (lane >= 0 && eq[lane] != 0)
                            lane--;
                        p0 = p0 - width + lane + 1;
                        p1 = p1 - width + lane + 1;
                        beg0 = p0;
                        goto suffixDone;
                    }
                    p0 -= width;
                    p1 -= width;
                }
            }

            while (p0 != beg0)
            {
                if (buffer0[--p0] != buffer1[--p1])
                {
                    ++p0;
                    ++p1;
                    beg0 = p0;
                    break;
                }
            }

        suffixDone:

            long i = opt.HorizonLines + (((p0 == 0 || buffer0[p0 - 1] == (byte)'\n')
                                          && (p1 == 0 || buffer1[p1 - 1] == (byte)'\n'))
                                         ? 0 : 1);
            while (i-- != 0 && p0 != end0)
            {
                while (buffer0[p0++] != (byte)'\n')
                {
                }
            }

            p1 += p0 - beg0;
        }

        f0.SuffixBegin = p0;
        f1.SuffixBegin = p1;

        BuildLineTable(s, f0, f1);
    }

    private static void BuildLineTable(Session s, FileData f0, FileData f1)
    {
        var opt = s.Opt;
        int prefixLines = CountNewlines(f0.Buffer, f0.PrefixEnd);

        f0.PrefixLines = prefixLines;
        f1.PrefixLines = prefixLines;

        BuildLineStarts(f0);
        BuildLineStarts(f1);

        int total0 = f0.TotalLines;
        int total1 = f1.TotalLines;

        int suffixLine0 = FindLineIndex(f0, f0.SuffixBegin);
        int suffixLine1 = FindLineIndex(f1, f1.SuffixBegin);

        f0.BufferedLines = suffixLine0 - prefixLines;
        f1.BufferedLines = suffixLine1 - prefixLines;

        int suffixLines0 = total0 - suffixLine0;
        int suffixLines1 = total1 - suffixLine1;

        if (opt.NoDiffMeansNoOutput)
        {
            f0.ValidLines = f0.BufferedLines + (int)Math.Min(opt.Context, suffixLines0);
            f1.ValidLines = f1.BufferedLines + (int)Math.Min(opt.Context, suffixLines1);
        }
        else
        {
            f0.ValidLines = total0 - prefixLines;
            f1.ValidLines = total1 - prefixLines;
        }

        // If the last line is incomplete and we do not silently complete lines,
        // do not count its appended newline.
        if (f0.MissingNewline && opt.RobustOutputStyle
            && f0.PrefixLines + f0.ValidLines == total0)
            f0.Linbuf[f0.ValidLines - f0.LinbufBase] = f0.Buffered - 1;
        if (f1.MissingNewline && opt.RobustOutputStyle
            && f1.PrefixLines + f1.ValidLines == total1)
            f1.Linbuf[f1.ValidLines - f1.LinbufBase] = f1.Buffered - 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BuildLineStarts(FileData f)
    {
        var starts = new List<int>(Math.Max(16, f.Buffered / 32));
        int p = 0;
        starts.Add(0);
        while (p < f.Buffered)
        {
            int nl = Array.IndexOf(f.Buffer, (byte)'\n', p, f.Buffered - p);
            if (nl < 0)
            {
                p = f.Buffered;
                break;
            }
            p = nl + 1;
            starts.Add(p);
        }
        f.Linbuf = starts.ToArray();
        f.LinbufBase = -f.PrefixLines;
    }

    private static int FindLineIndex(FileData f, int offset)
    {
        int lo = 0, hi = f.Linbuf.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int v = f.Linbuf[mid];
            if (v == offset) return mid;
            if (v < offset) lo = mid + 1;
            else hi = mid - 1;
        }
        return lo;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int CountNewlines(byte[] b, int limit)
    {
        int n = 0;
        int i = 0;
        int width = Vector<byte>.Count;
        if (Vector.IsHardwareAccelerated && limit >= width)
        {
            var newline = new Vector<byte>((byte)'\n');
            while (i + width <= limit)
            {
                var v = new Vector<byte>(b, i);
                var eq = Vector.Equals(v, newline);
                var lanes = Vector.AsVectorUInt64(eq);
                for (int lane = 0; lane < Vector<ulong>.Count; lane++)
                    n += BitOperations.PopCount(lanes[lane]) >> 3;
                i += width;
            }
        }

        for (; i < limit; i++)
            if (b[i] == (byte)'\n')
                n++;
        return n;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BuildEquivalenceClasses(Session s, FileData[] filevec)
    {
        LocaleState loc = Host.LocaleState;
        var opt = s.Opt;
        var f0 = filevec[0];
        var f1 = filevec[1];

        long equivsAlloc = (long)f0.BufferedLines + f1.BufferedLines + 1;
        int p = equivsAlloc <= 256 * 3 ? 9 : ByteUtil.FloorLog2(equivsAlloc / 3) + 1;
        if (p > PrimeOffset.Length - 1) p = PrimeOffset.Length - 1;
        long nbuckets = (1L << p) - PrimeOffset[p];

        var bucketHead = new int[nbuckets + 1]; // bucket -1 at index 0
        int capacity = checked((int)equivsAlloc) + 2;
        var eqNext = new int[capacity];
        var eqHash = new ulong[capacity];
        var eqOffset = new int[capacity];
        var eqLength = new int[capacity];
        var eqFile = new byte[capacity];
        var buffers = new[] { f0.Buffer, f1.Buffer };
        int equivsIndex = 1;

        bool ignoreCase = opt.IgnoreCase;
        var igWhite = opt.IgnoreWhiteSpace;
        bool diffLengthCompareAnyway =
            igWhite != WhiteSpace.None || (loc.IsUnicodeText && ignoreCase);
        bool sameLengthDiffContentsCompareAnyway = diffLengthCompareAnyway | ignoreCase;

        for (int f = 0; f < 2; f++)
        {
            var file = filevec[f];
            var cureqs = new int[file.BufferedLines];

            for (int line = 0; line < file.BufferedLines; line++)
            {
                int ip = file.LineStart(line);
                int end = file.LineLimit(line);
                // The line table drops the appended newline of an incomplete
                // last line so output can print it as incomplete.  Hashing and
                // equivalence still use GNU's length, which counts that
                // newline, and GNU's p == bufend test needs the full extent.
                if (file.MissingNewline && end == file.Buffered - 1)
                    end = file.Buffered;
                ulong h = HashLine(file.Buffer, ip, end, igWhite, ignoreCase, opt.Tabsize);

                int bi;
                if (file.MissingNewline && opt.RobustOutputStyle
                    && end == file.Buffered
                    && igWhite < WhiteSpace.TrailingSpace)
                    bi = 0; // bucket -1
                else
                    bi = (int)(h % (ulong)nbuckets) + 1;

                int length = end - ip;
                int i = bucketHead[bi];
                while (i != 0)
                {
                    if (eqHash[i] == h)
                    {
                        if (eqLength[i] == length)
                        {
                            if (SpansEqual(buffers[eqFile[i]], eqOffset[i],
                                           file.Buffer, ip, length - 1))
                                break;
                            if (!sameLengthDiffContentsCompareAnyway)
                            {
                                i = eqNext[i];
                                continue;
                            }
                        }
                        else if (!diffLengthCompareAnyway)
                        {
                            i = eqNext[i];
                            continue;
                        }

                        if (!LinesDiffer(
                                buffers[eqFile[i]].AsSpan(eqOffset[i], eqLength[i]),
                                file.Buffer.AsSpan(ip, length), opt))
                            break;
                    }
                    i = eqNext[i];
                }

                if (i == 0)
                {
                    i = equivsIndex++;
                    eqNext[i] = bucketHead[bi];
                    eqHash[i] = h;
                    eqOffset[i] = ip;
                    eqLength[i] = length;
                    eqFile[i] = (byte)f;
                    bucketHead[bi] = i;
                }

                cureqs[line] = i;
            }

            file.Equivs = cureqs;
        }

        f0.EquivMax = f1.EquivMax = equivsIndex;
    }

    private static bool SpansEqual(byte[] a, int ao, byte[] b, int bo, int len)
    {
        if (len <= 0) return true;
        return a.AsSpan(ao, len).SequenceEqual(b.AsSpan(bo, len));
    }

    private static ulong RotateLeft(ulong v, int n) => (v << n) | (v >> (64 - n));

    private static ulong HashAdd(ulong h, ulong c) => RotateLeft(h, 7) + c;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong HashRaw(byte[] b, int start, int end)
    {
        int length = end - start;
        if (length > 0 && b[end - 1] == (byte)'\n')
            length--;

        ulong h = 14695981039346656037UL;
        int i = start;
        int n = length;
        while (n >= 8)
        {
            ulong v = BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(i, 8));
            h = (h ^ v) * 1099511628211UL;
            h = BitOperations.RotateLeft(h, 27);
            i += 8;
            n -= 8;
        }
        while (n-- > 0)
        {
            h = (h ^ b[i]) * 1099511628211UL;
            i++;
        }
        return h;
    }

    private static ulong HashLine(byte[] b, int start, int end, WhiteSpace ws, bool ignoreCase, long tabsize)
    {
        LocaleState loc = Host.LocaleState;
        if (ws == WhiteSpace.None && !ignoreCase)
            return HashRaw(b, start, end);

        if (loc.IsUnicodeText && !Ascii.IsValid(b.AsSpan(start, end - start)))
            return HashLineUtf8(b, start, end, ws, ignoreCase, tabsize);

        ulong h = 0;

        switch (ws)
        {
            case WhiteSpace.AllSpace:
                for (int p = start; p < end && b[p] != (byte)'\n'; p++)
                {
                    byte c = b[p];
                    if (!loc.IsSpace(c))
                        h = HashAdd(h, ignoreCase ? loc.ToLower(c) : c);
                }
                break;

            case WhiteSpace.SpaceChange:
                for (int p = start; p < end && b[p] != (byte)'\n'; p++)
                {
                    byte c = b[p];
                    if (loc.IsSpace(c))
                    {
                        while (true)
                        {
                            c = b[++p];
                            if (c == (byte)'\n')
                                return h;
                            if (!loc.IsSpace(c))
                                break;
                        }
                        h = HashAdd(h, (byte)' ');
                    }
                    h = HashAdd(h, ignoreCase ? loc.ToLower(c) : c);
                }
                break;

            case WhiteSpace.TabExpansion:
            case WhiteSpace.TabExpansionAndTrailingSpace:
            case WhiteSpace.TrailingSpace:
                {
                    long tab = 0, column = 0;
                    bool done = false;
                    for (int p = start; p < end && !done; p++)
                    {
                        byte c = b[p];
                        if (c == (byte)'\n') break;
                        long repetitions = 1;

                        if ((ws & WhiteSpace.TrailingSpace) != 0 && loc.IsSpace(c))
                        {
                            int p1 = p;
                            while (true)
                            {
                                byte c1 = b[++p1];
                                if (c1 == (byte)'\n')
                                {
                                    p = p1;
                                    done = true;
                                    break;
                                }
                                if (!loc.IsSpace(c1))
                                    break;
                            }
                            if (done) break;
                        }

                        if ((ws & WhiteSpace.TabExpansion) != 0)
                        {
                            switch (c)
                            {
                                case (byte)'\b':
                                    if (0 < column) column--;
                                    else if (0 < tab)
                                    {
                                        tab--;
                                        column = tabsize - 1;
                                    }
                                    break;
                                case (byte)'\t':
                                    c = (byte)' ';
                                    repetitions = tabsize - column % tabsize;
                                    tab += column / tabsize + 1;
                                    column = 0;
                                    break;
                                case (byte)'\r':
                                    tab = column = 0;
                                    break;
                                case 0:
                                case 7:
                                case 12:
                                case 11:
                                    break;
                                default:
                                    column++;
                                    break;
                            }
                        }

                        if (ignoreCase) c = loc.ToLower(c);
                        do
                        {
                            h = HashAdd(h, c);
                        } while (--repetitions != 0);
                    }
                }
                break;

            default:
                for (int p = start; p < end && b[p] != (byte)'\n'; p++)
                    h = HashAdd(h, ignoreCase ? loc.ToLower(b[p]) : b[p]);
                break;
        }

        return h;
    }

    /// <summary>io.c find_and_hash_each_line, multibyte branch.</summary>
    private static ulong HashLineUtf8(byte[] b, int start, int end, WhiteSpace ws,
                                      bool ignoreCase, long tabsize)
    {
        LocaleState loc = Host.LocaleState;
        ulong h = 0;
        int p = start;

        static ulong Value(Mcel g, bool ignoreCase) =>
            (uint)((ignoreCase ? Unicode.Lower(g.Ch) : g.Ch) - g.Err);

        switch (ws)
        {
            case WhiteSpace.AllSpace:
                while (p < end && b[p] != (byte)'\n')
                {
                    Mcel g = loc.ScanEncoded(b, p, end);
                    p += g.Len;
                    if (!Unicode.IsSpace(g.Ch))
                        h = HashAdd(h, Value(g, ignoreCase));
                }
                break;

            case WhiteSpace.SpaceChange:
                while (p < end && b[p] != (byte)'\n')
                {
                    Mcel g = loc.ScanEncoded(b, p, end);
                    p += g.Len;
                    if (Unicode.IsSpace(g.Ch))
                    {
                        while (true)
                        {
                            if (p >= end || b[p] == (byte)'\n')
                                return h;
                            g = loc.ScanEncoded(b, p, end);
                            p += g.Len;
                            if (!Unicode.IsSpace(g.Ch))
                                break;
                        }
                        h = HashAdd(h, (byte)' ');
                    }
                    h = HashAdd(h, Value(g, ignoreCase));
                }
                break;

            case WhiteSpace.TabExpansion:
            case WhiteSpace.TabExpansionAndTrailingSpace:
            case WhiteSpace.TrailingSpace:
                {
                    long tab = 0, column = 0;
                    while (p < end)
                    {
                        if (b[p] == (byte)'\n')
                            break;
                        Mcel g = loc.ScanEncoded(b, p, end);
                        long repetitions = 1;
                        int ch;

                        if (g.IsError)
                        {
                            ch = -(int)g.Err;
                            column++;
                        }
                        else
                        {
                            ch = g.Ch;
                            if ((ws & WhiteSpace.TrailingSpace) != 0
                                && Unicode.IsSpace(ch))
                            {
                                int p1 = p + g.Len;
                                while (true)
                                {
                                    if (p1 >= end || b[p1] == (byte)'\n')
                                    {
                                        p = p1;
                                        goto hashingDone;
                                    }
                                    Mcel g1 = loc.ScanEncoded(b, p1, end);
                                    if (!Unicode.IsSpace(g1.Ch))
                                        break;
                                    p1 += g1.Len;
                                }
                            }

                            if ((ws & WhiteSpace.TabExpansion) != 0)
                            {
                                switch (ch)
                                {
                                    case '\b':
                                        if (0 < column) column--;
                                        else if (0 < tab)
                                        {
                                            tab--;
                                            column = tabsize - 1;
                                        }
                                        break;
                                    case '\t':
                                        ch = ' ';
                                        repetitions = tabsize - column % tabsize;
                                        tab += column / tabsize + 1;
                                        column = 0;
                                        break;
                                    case '\r':
                                        tab = column = 0;
                                        break;
                                    case 0:
                                    case 7:
                                    case 12:
                                    case 11:
                                        break;
                                    default:
                                        column += Unicode.Width(ch);
                                        break;
                                }
                            }

                            if (ignoreCase)
                                ch = Unicode.Lower(ch);
                        }

                        do
                        {
                            h = HashAdd(h, (uint)ch);
                        } while (--repetitions != 0);

                        p += g.Len;
                    }
                hashingDone:;
                }
                break;

            default:
                while (p < end && b[p] != (byte)'\n')
                {
                    Mcel g = loc.ScanEncoded(b, p, end);
                    p += g.Len;
                    h = HashAdd(h, Value(g, ignoreCase));
                }
                break;
        }

        return h;
    }

    /// <summary>Port of io.c lines_differ for the unibyte (C locale) case.</summary>
    private static bool LinesDiffer(ReadOnlySpan<byte> s1, ReadOnlySpan<byte> s2, DiffOptions opt)
    {
        LocaleState loc = Host.LocaleState;
        if (loc.IsUnicodeText)
            return LinesDifferUtf8(s1, s2, opt);

        int t1 = 0, t2 = 0;
        long tab = 0, column = 0;
        var ws = opt.IgnoreWhiteSpace;

        while (true)
        {
            byte c1 = t1 < s1.Length ? s1[t1++] : (byte)'\n';
            byte c2 = t2 < s2.Length ? s2[t2++] : (byte)'\n';

            if (c1 != c2)
            {
                bool retry = false;
                switch (ws)
                {
                    case WhiteSpace.AllSpace:
                        while (loc.IsSpace(c1) && c1 != (byte)'\n')
                            c1 = t1 < s1.Length ? s1[t1++] : (byte)'\n';
                        while (loc.IsSpace(c2) && c2 != (byte)'\n')
                            c2 = t2 < s2.Length ? s2[t2++] : (byte)'\n';
                        break;

                    case WhiteSpace.SpaceChange:
                        if (loc.IsSpace(c1))
                        {
                            while (c1 != (byte)'\n')
                            {
                                c1 = t1 < s1.Length ? s1[t1++] : (byte)'\n';
                                if (!loc.IsSpace(c1))
                                {
                                    --t1;
                                    c1 = (byte)' ';
                                    break;
                                }
                            }
                        }
                        if (loc.IsSpace(c2))
                        {
                            while (c2 != (byte)'\n')
                            {
                                c2 = t2 < s2.Length ? s2[t2++] : (byte)'\n';
                                if (!loc.IsSpace(c2))
                                {
                                    --t2;
                                    c2 = (byte)' ';
                                    break;
                                }
                            }
                        }
                        if (c1 != c2)
                        {
                            if (c2 == (byte)' ' && c1 != (byte)'\n'
                                && t1 >= 2 && loc.IsSpace(s1[t1 - 2]))
                            {
                                --t1;
                                retry = true;
                            }
                            else if (c1 == (byte)' ' && c2 != (byte)'\n'
                                     && t2 >= 2 && loc.IsSpace(s2[t2 - 2]))
                            {
                                --t2;
                                retry = true;
                            }
                        }
                        break;

                    case WhiteSpace.TrailingSpace:
                    case WhiteSpace.TabExpansionAndTrailingSpace:
                        if (loc.IsSpace(c1) && loc.IsSpace(c2))
                        {
                            if (c1 != (byte)'\n')
                            {
                                int p = t1;
                                byte c;
                                while ((c = p < s1.Length ? s1[p] : (byte)'\n') != (byte)'\n'
                                       && loc.IsSpace(c))
                                    ++p;
                                if (c != (byte)'\n')
                                    break;
                            }
                            if (c2 != (byte)'\n')
                            {
                                int p = t2;
                                byte c;
                                while ((c = p < s2.Length ? s2[p] : (byte)'\n') != (byte)'\n'
                                       && loc.IsSpace(c))
                                    ++p;
                                if (c != (byte)'\n')
                                    break;
                            }
                            return false;
                        }
                        if (ws == WhiteSpace.TrailingSpace)
                            break;
                        goto case WhiteSpace.TabExpansion;

                    case WhiteSpace.TabExpansion:
                        if ((c1 == (byte)' ' && c2 == (byte)'\t')
                            || (c1 == (byte)'\t' && c2 == (byte)' '))
                        {
                            long tab2 = tab, column2 = column;
                            while (true)
                            {
                                if (c1 == (byte)'\t' || (c1 == (byte)' ' && column == opt.Tabsize - 1))
                                {
                                    tab++;
                                    column = 0;
                                }
                                else if (c1 == (byte)' ')
                                    column++;
                                else
                                    break;
                                c1 = t1 < s1.Length ? s1[t1++] : (byte)'\n';
                            }
                            while (true)
                            {
                                if (c2 == (byte)'\t' || (c2 == (byte)' ' && column2 == opt.Tabsize - 1))
                                {
                                    tab2++;
                                    column2 = 0;
                                }
                                else if (c2 == (byte)' ')
                                    column2++;
                                else
                                    break;
                                c2 = t2 < s2.Length ? s2[t2++] : (byte)'\n';
                            }
                            if (tab != tab2 || column != column2)
                                return true;
                        }
                        break;

                    case WhiteSpace.None:
                        break;
                }

                if (retry) continue;

                if (opt.IgnoreCase)
                {
                    c1 = loc.ToLower(c1);
                    c2 = loc.ToLower(c2);
                }

                if (c1 != c2)
                    break;
            }

            switch (c1)
            {
                case (byte)'\n':
                    return false;
                case (byte)'\r':
                    tab = column = 0;
                    break;
                case (byte)'\b':
                    if (0 < column) column--;
                    else if (0 < tab)
                    {
                        tab--;
                        column = opt.Tabsize - 1;
                    }
                    break;
                case 0:
                case 7:
                case 12:
                case 11:
                    break;
                default:
                    if (loc.IsPrint(c1)) column++;
                    if (column < opt.Tabsize) break;
                    goto case (byte)'\t';
                case (byte)'\t':
                    tab++;
                    column = 0;
                    break;
            }
        }

        return true;
    }

    private static bool SameChErr(int ch1, byte err1, int ch2, byte err2)
        => ((ch1 ^ ch2) | (err1 ^ err2)) == 0;

    /// <summary>io.c lines_differ, multibyte branch (including its quirks).</summary>
    private static bool LinesDifferUtf8(ReadOnlySpan<byte> s1, ReadOnlySpan<byte> s2,
                                        DiffOptions opt)
    {
        LocaleState loc = Host.LocaleState;
        int t1 = 0, t2 = 0;
        int tab = 0, column = 0;
        int ch1prev = 0;
        var ws = opt.IgnoreWhiteSpace;

        while (true)
        {
            Mcel g1 = loc.ScanEncoded(s1, t1);
            Mcel g2 = loc.ScanEncoded(s2, t2);
            t1 += g1.Len;
            t2 += g2.Len;
            int ch1 = g1.Ch;
            int ch2 = g2.Ch;

            if (!SameChErr(ch1, g1.Err, ch2, g2.Err))
            {
                switch (ws)
                {
                    case WhiteSpace.AllSpace:
                        while (ch1 != '\n' && Unicode.IsSpace(ch1))
                        {
                            g1 = loc.ScanEncoded(s1, t1);
                            t1 += g1.Len;
                            ch1 = g1.Ch;
                        }
                        while (ch2 != '\n' && Unicode.IsSpace(ch2))
                        {
                            g2 = loc.ScanEncoded(s2, t2);
                            t2 += g2.Len;
                            ch2 = g2.Ch;
                        }
                        break;

                    case WhiteSpace.SpaceChange:
                        if (Unicode.IsSpace(ch1))
                        {
                            while (ch1 != '\n')
                            {
                                g1 = loc.ScanEncoded(s1, t1);
                                t1 += g1.Len;
                                ch1 = g1.Ch;
                                if (!Unicode.IsSpace(ch1))
                                {
                                    t1 -= g1.Len;
                                    ch1 = ' ';
                                    break;
                                }
                            }
                        }
                        if (Unicode.IsSpace(ch2))
                        {
                            while (ch2 != '\n')
                            {
                                g2 = loc.ScanEncoded(s2, t2);
                                t2 += g2.Len;
                                ch2 = g2.Ch;
                                if (!Unicode.IsSpace(ch2))
                                {
                                    t2 -= g2.Len;
                                    ch2 = ' ';
                                    break;
                                }
                            }
                        }
                        if (ch1 != ch2)
                        {
                            if (ch2 == ' ' && ch1 != '\n' && Unicode.IsSpace(ch1prev))
                            {
                                t1 -= g1.Len;
                                continue;
                            }
                            if (ch1 == ' ' && ch2 != '\n' && Unicode.IsSpace(ch1prev))
                            {
                                t2 -= g2.Len;
                                continue;
                            }
                        }
                        break;

                    case WhiteSpace.TrailingSpace:
                    case WhiteSpace.TabExpansionAndTrailingSpace:
                        if (Unicode.IsSpace(ch1) && Unicode.IsSpace(ch2))
                        {
                            if (ch1 != '\n')
                            {
                                int p = t1;
                                while (p < s1.Length && s1[p] != (byte)'\n')
                                {
                                    Mcel g = loc.ScanEncoded(s1, p);
                                    if (Unicode.IsSpace(g.Ch))
                                        break;
                                    p += g.Len;
                                }
                                if (p >= s1.Length || s1[p] != (byte)'\n')
                                    break;
                            }
                            if (ch2 != '\n')
                            {
                                int p = t2;
                                while (p < s2.Length && s2[p] != (byte)'\n')
                                {
                                    Mcel g = loc.ScanEncoded(s2, p);
                                    if (!Unicode.IsSpace(g.Ch))
                                        break;
                                    p += g.Len;
                                }
                                if (p >= s2.Length || s2[p] != (byte)'\n')
                                    break;
                            }
                            return false;
                        }
                        if (ws == WhiteSpace.TrailingSpace)
                            break;
                        goto case WhiteSpace.TabExpansion;

                    case WhiteSpace.TabExpansion:
                        if ((ch1 == ' ' && ch2 == '\t')
                            || (ch1 == '\t' && ch2 == ' '))
                        {
                            int tab2 = tab, column2 = column;
                            while (true)
                            {
                                if (ch1 == '\t'
                                    || (ch1 == ' ' && column == opt.Tabsize - 1))
                                {
                                    tab++;
                                    column = 0;
                                }
                                else if (ch1 == ' ')
                                {
                                    column++;
                                }
                                else
                                {
                                    break;
                                }
                                g1 = loc.ScanEncoded(s1, t1);
                                t1 += g1.Len;
                                ch1 = g1.Ch;
                            }
                            while (true)
                            {
                                if (ch2 == '\t'
                                    || (ch2 == ' ' && column2 == opt.Tabsize - 1))
                                {
                                    tab2++;
                                    column2 = 0;
                                }
                                else if (ch2 == ' ')
                                {
                                    column2++;
                                }
                                else
                                {
                                    break;
                                }
                                g2 = loc.ScanEncoded(s2, t2);
                                t2 += g2.Len;
                                ch2 = g2.Ch;
                            }
                            if (tab != tab2 || column != column2)
                                return true;
                        }
                        break;

                    case WhiteSpace.None:
                        break;
                }

                if (opt.IgnoreCase)
                {
                    ch1 = Unicode.Lower(ch1);
                    ch2 = Unicode.Lower(ch2);
                }

                if (!SameChErr(ch1, g1.Err, ch2, g2.Err))
                    break;
            }

            switch (ch1)
            {
                case '\n':
                    return false;
                case '\r':
                    tab = column = 0;
                    break;
                case '\b':
                    if (0 < column) column--;
                    else if (0 < tab)
                    {
                        tab--;
                        column = (int)opt.Tabsize - 1;
                    }
                    break;
                case 7:
                case 12:
                case 11:
                    break;
                default:
                    column += g1.Err != 0 ? 1 : Unicode.Width(ch1);
                    if (column < opt.Tabsize) break;
                    goto case '\t';
                case '\t':
                    tab++;
                    column = 0;
                    break;
            }

            ch1prev = ch1;
        }

        return true;
    }
}
