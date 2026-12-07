// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

internal sealed class Change
{
    public Change? Link;
    public long Inserted;
    public long Deleted;
    public long Line0;
    public long Line1;
    public bool Ignore;
}

/// <summary>Port of GNU diff's analyze.c and gnulib diffseq.h.</summary>
internal static class Analyze
{
    private sealed class Partition
    {
        public long XMid, YMid;
        public bool LoMinimal, HiMinimal;
    }

    private sealed class Context
    {
        public int[] XVec = Array.Empty<int>();
        public int[] YVec = Array.Empty<int>();
        public long[] FDiag = Array.Empty<long>();
        public long[] BDiag = Array.Empty<long>();
        public int DiagOffset;
        public bool Heuristic;
        public long TooExpensive;
    }

    public static void DiscardConfusingLines(Session s, FileData[] filevec)
    {
        var f0 = filevec[0];
        var f1 = filevec[1];
        long total = (long)f0.BufferedLines + f1.BufferedLines;

        f0.Undiscarded = new int[f0.BufferedLines];
        f0.RealIndexes = new int[f0.BufferedLines];
        f1.Undiscarded = new int[f1.BufferedLines];
        f1.RealIndexes = new int[f1.BufferedLines];

        int equivMax = Math.Max(f0.EquivMax, f1.EquivMax);
        var count0 = new int[equivMax];
        var count1 = new int[equivMax];

        for (int i = 0; i < f0.BufferedLines; i++)
            count0[f0.Equivs[i]]++;
        for (int i = 0; i < f1.BufferedLines; i++)
            count1[f1.Equivs[i]]++;

        var discarded0 = new byte[f0.BufferedLines];
        var discarded1 = new byte[f1.BufferedLines];
        var discarded = new[] { discarded0, discarded1 };

        for (int f = 0; f < 2; f++)
        {
            var file = filevec[f];
            int end = file.BufferedLines;
            var discards = discarded[f];
            var counts = f == 0 ? count1 : count0;
            var equivs = file.Equivs;
            long many = 5;
            many <<= end < 64 ? 0 : (ByteUtil.FloorLog2(end) >> 1) - 3;

            for (int i = 0; i < end; i++)
            {
                if (equivs[i] == 0)
                    continue;
                long nmatch = counts[equivs[i]];
                if (nmatch == 0)
                    discards[i] = 1;
                else if (nmatch > many)
                    discards[i] = 2;
            }
        }

        for (int f = 0; f < 2; f++)
        {
            int end = filevec[f].BufferedLines;
            var discards = discarded[f];

            for (int i = 0; i < end; i++)
            {
                if (discards[i] == 2)
                    discards[i] = 0;
                else if (discards[i] != 0)
                {
                    long provisional = 0;
                    int j;
                    for (j = i; j < end; j++)
                    {
                        if (discards[j] == 0)
                            break;
                        if (discards[j] == 2)
                            ++provisional;
                    }

                    while (j > i && discards[j - 1] == 2)
                        discards[--j] = 0;
                    provisional = 0;
                    // Recount after trimming, as GNU's decrement does.
                    for (int k = i; k < j; k++)
                        if (discards[k] == 2) provisional++;

                    int length = j - i;

                    if (length >> 2 < provisional)
                    {
                        while (j > i)
                            if (discards[--j] == 2)
                                discards[j] = 0;
                    }
                    else
                    {
                        long minimum =
                            length < 4 ? 2
                            : (1L << ((ByteUtil.FloorLog2(length) >> 1) - 1)) + 1;

                        int consec = 0;
                        for (j = 0; j < length; j++)
                            if (discards[i + j] != 2)
                                consec = 0;
                            else if (minimum == ++consec)
                                j -= consec;
                            else if (minimum < consec)
                                discards[i + j] = 0;

                        for (j = 0, consec = 0; j < length; j++)
                        {
                            if (j >= 8 && discards[i + j] == 1)
                                break;
                            if (discards[i + j] == 2)
                            {
                                consec = 0;
                                discards[i + j] = 0;
                            }
                            else if (discards[i + j] == 0)
                                consec = 0;
                            else
                                consec++;
                            if (consec == 3)
                                break;
                        }

                        i += length - 1;

                        for (j = 0, consec = 0; j < length; j++)
                        {
                            if (j >= 8 && discards[i - j] == 1)
                                break;
                            if (discards[i - j] == 2)
                            {
                                consec = 0;
                                discards[i - j] = 0;
                            }
                            else if (discards[i - j] == 0)
                                consec = 0;
                            else
                                consec++;
                            if (consec == 3)
                                break;
                        }
                    }
                }
            }
        }

        for (int f = 0; f < 2; f++)
        {
            var file = filevec[f];
            var discards = discarded[f];
            int end = file.BufferedLines;
            int j = 0;
            for (int i = 0; i < end; i++)
            {
                if (s.Opt.Minimal || discards[i] == 0)
                {
                    file.Undiscarded[j] = file.Equivs[i];
                    file.RealIndexes[j++] = i;
                }
                else
                    file.SetChanged(i, true);
            }
            file.NondiscardedLines = j;
        }
    }

    public static void ShiftBoundaries(Session s, FileData[] filevec)
    {
        for (int f = 0; f < 2; f++)
        {
            var file = filevec[f];
            var other = filevec[1 - f];
            var equivs = file.Equivs;
            int i = 0;
            int j = 0;
            int iEnd = file.BufferedLines;

            while (true)
            {
                while (i < iEnd && !file.GetChanged(i))
                {
                    while (other.GetChanged(j++))
                        continue;
                    i++;
                }

                if (i == iEnd)
                    break;

                int start = i;
                while (file.GetChanged(++i))
                    continue;
                while (other.GetChanged(j))
                    j++;

                int runlength, corresponding;

                do
                {
                    runlength = i - start;

                    while (start != 0 && equivs[start - 1] == equivs[i - 1])
                    {
                        file.SetChanged(--start, true);
                        file.SetChanged(--i, false);
                        while (file.GetChanged(start - 1))
                            start--;
                        while (other.GetChanged(--j))
                            continue;
                    }

                    corresponding = other.GetChanged(j - 1) ? i : iEnd;

                    while (i != iEnd && equivs[start] == equivs[i])
                    {
                        file.SetChanged(start++, false);
                        file.SetChanged(i++, true);
                        while (file.GetChanged(i))
                            i++;
                        while (other.GetChanged(++j))
                            corresponding = i;
                    }
                } while (runlength != i - start);

                while (corresponding < i)
                {
                    file.SetChanged(--start, true);
                    file.SetChanged(--i, false);
                    while (other.GetChanged(--j))
                        continue;
                }
            }
        }
    }

    public static Change? BuildReverseScript(FileData[] filevec)
    {
        Change? script = null;
        var f0 = filevec[0];
        var f1 = filevec[1];
        int len0 = f0.BufferedLines;
        int len1 = f1.BufferedLines;
        int i0 = 0, i1 = 0;

        while (i0 < len0 || i1 < len1)
        {
            if (f0.GetChanged(i0) | f1.GetChanged(i1))
            {
                int line0 = i0, line1 = i1;
                while (f0.GetChanged(i0)) ++i0;
                while (f1.GetChanged(i1)) ++i1;
                script = AddChange(line0, line1, i0 - line0, i1 - line1, script);
            }
            i0++;
            i1++;
        }

        return script;
    }

    public static Change? BuildScript(FileData[] filevec)
    {
        Change? script = null;
        var f0 = filevec[0];
        var f1 = filevec[1];
        int i0 = f0.BufferedLines;
        int i1 = f1.BufferedLines;

        while (i0 >= 0 || i1 >= 0)
        {
            if (f0.GetChanged(i0 - 1) | f1.GetChanged(i1 - 1))
            {
                int line0 = i0, line1 = i1;
                while (f0.GetChanged(i0 - 1)) --i0;
                while (f1.GetChanged(i1 - 1)) --i1;
                script = AddChange(i0, i1, line0 - i0, line1 - i1, script);
            }
            i0--;
            i1--;
        }

        return script;
    }

    private static Change AddChange(long line0, long line1, long deleted, long inserted, Change? old)
        => new()
        {
            Line0 = line0,
            Line1 = line1,
            Deleted = deleted,
            Inserted = inserted,
            Link = old,
        };

    /// <summary>Compare the undiscarded lines and mark changed lines.</summary>
    public static void Compare(Session s, FileData[] filevec)
    {
        var f0 = filevec[0];
        var f1 = filevec[1];

        var ctxt = new Context
        {
            XVec = f0.Undiscarded,
            YVec = f1.Undiscarded,
        };

        long diags = (long)f0.NondiscardedLines + f1.NondiscardedLines + 3;
        ctxt.FDiag = new long[diags];
        ctxt.BDiag = new long[diags];
        ctxt.DiagOffset = f1.NondiscardedLines + 1;
        ctxt.Heuristic = s.Opt.SpeedLargeFiles;

        long tooExpensive = 1L << ((ByteUtil.FloorLog2(diags) >> 1) + 1);
        ctxt.TooExpensive = Math.Max(4096, tooExpensive);

        CompareSeq(s.Curr, 0, f0.NondiscardedLines, 0, f1.NondiscardedLines,
                   s.Opt.Minimal, ctxt);
    }

    private static bool CompareSeq(Comparison cmp, long xoff, long xlim, long yoff, long ylim,
                                   bool findMinimal, Context ctxt)
    {
        while (true)
        {
            while (xoff < xlim && yoff < ylim && ctxt.XVec[xoff] == ctxt.YVec[yoff])
            {
                xoff++;
                yoff++;
            }

            while (xoff < xlim && yoff < ylim
                   && ctxt.XVec[xlim - 1] == ctxt.YVec[ylim - 1])
            {
                xlim--;
                ylim--;
            }

            if (xoff == xlim)
            {
                while (yoff < ylim)
                {
                    cmp.File[1].SetChanged(cmp.File[1].RealIndexes[yoff], true);
                    yoff++;
                }
                break;
            }
            if (yoff == ylim)
            {
                while (xoff < xlim)
                {
                    cmp.File[0].SetChanged(cmp.File[0].RealIndexes[xoff], true);
                    xoff++;
                }
                break;
            }

            Diag(xoff, xlim, yoff, ylim, findMinimal, out var part, ctxt);

            long xoff1, xlim1, yoff1, ylim1, xoff2, xlim2, yoff2, ylim2;
            bool findMinimal1, findMinimal2;
            if ((xlim + ylim) - (part.XMid + part.YMid)
                < (part.XMid + part.YMid) - (xoff + yoff))
            {
                xoff1 = part.XMid; xlim1 = xlim;
                yoff1 = part.YMid; ylim1 = ylim;
                findMinimal1 = part.HiMinimal;

                xoff2 = xoff; xlim2 = part.XMid;
                yoff2 = yoff; ylim2 = part.YMid;
                findMinimal2 = part.LoMinimal;
            }
            else
            {
                xoff1 = xoff; xlim1 = part.XMid;
                yoff1 = yoff; ylim1 = part.YMid;
                findMinimal1 = part.LoMinimal;

                xoff2 = part.XMid; xlim2 = xlim;
                yoff2 = part.YMid; ylim2 = ylim;
                findMinimal2 = part.HiMinimal;
            }

            bool early = CompareSeq(cmp, xoff1, xlim1, yoff1, ylim1, findMinimal1, ctxt);
            if (early)
                return early;

            xoff = xoff2; xlim = xlim2;
            yoff = yoff2; ylim = ylim2;
            findMinimal = findMinimal2;
        }

        return false;
    }

    private const int SnakeLimit = 20;

    private static void Diag(long xoff, long xlim, long yoff, long ylim, bool findMinimal,
                             out Partition part, Context ctxt)
    {
        part = new Partition();
        long[] fd = ctxt.FDiag;
        long[] bd = ctxt.BDiag;
        int off = ctxt.DiagOffset;
        var xv = ctxt.XVec;
        var yv = ctxt.YVec;

        long dmin = xoff - ylim;
        long dmax = xlim - yoff;
        long fmid = xoff - yoff;
        long bmid = xlim - ylim;
        long fmin = fmid;
        long fmax = fmid;
        long bmin = bmid;
        long bmax = bmid;
        bool odd = ((fmid - bmid) & 1) != 0;

        fd[fmid + off] = xoff;
        bd[bmid + off] = xlim;

        for (long c = 1; ; ++c)
        {
            bool bigSnake = false;

            if (fmin > dmin)
                fd[--fmin - 1 + off] = -1;
            else
                ++fmin;
            if (fmax < dmax)
                fd[++fmax + 1 + off] = -1;
            else
                --fmax;

            for (long d = fmax; d >= fmin; d -= 2)
            {
                long tlo = fd[d - 1 + off];
                long thi = fd[d + 1 + off];
                long x0 = tlo < thi ? thi : tlo + 1;
                long x, y;

                for (x = x0, y = x0 - d;
                     x < xlim && y < ylim && xv[x] == yv[y];
                     x++, y++)
                {
                }

                if (x - x0 > SnakeLimit)
                    bigSnake = true;
                fd[d + off] = x;

                if (odd && bmin <= d && d <= bmax && bd[d + off] <= x)
                {
                    part.XMid = x;
                    part.YMid = y;
                    part.LoMinimal = part.HiMinimal = true;
                    return;
                }
            }

            if (bmin > dmin)
                bd[--bmin - 1 + off] = long.MaxValue;
            else
                ++bmin;
            if (bmax < dmax)
                bd[++bmax + 1 + off] = long.MaxValue;
            else
                --bmax;

            for (long d = bmax; d >= bmin; d -= 2)
            {
                long tlo = bd[d - 1 + off];
                long thi = bd[d + 1 + off];
                long x0 = tlo < thi ? tlo : thi - 1;
                long x, y;

                for (x = x0, y = x0 - d;
                     xoff < x && yoff < y && xv[x - 1] == yv[y - 1];
                     x--, y--)
                {
                }

                if (x0 - x > SnakeLimit)
                    bigSnake = true;
                bd[d + off] = x;

                if (!odd && fmin <= d && d <= fmax && x <= fd[d + off])
                {
                    part.XMid = x;
                    part.YMid = y;
                    part.LoMinimal = part.HiMinimal = true;
                    return;
                }
            }

            if (findMinimal)
                continue;

            bool heuristic = ctxt.Heuristic;

            if (200 < c && bigSnake && heuristic)
            {
                {
                    long best = 0;
                    for (long d = fmax; d >= fmin; d -= 2)
                    {
                        long dd = d - fmid;
                        long x = fd[d + off];
                        long y = x - d;
                        long v = (x - xoff) * 2 - dd;

                        if (v > 12 * (c + (dd < 0 ? -dd : dd)))
                        {
                            if (v > best
                                && xoff + SnakeLimit <= x && x < xlim
                                && yoff + SnakeLimit <= y && y < ylim)
                            {
                                for (int k = 1; ; k++)
                                {
                                    if (xv[x - k] != yv[y - k])
                                        break;
                                    if (k == SnakeLimit)
                                    {
                                        best = v;
                                        part.XMid = x;
                                        part.YMid = y;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    if (best > 0)
                    {
                        part.LoMinimal = true;
                        part.HiMinimal = false;
                        return;
                    }
                }

                {
                    long best = 0;
                    for (long d = bmax; d >= bmin; d -= 2)
                    {
                        long dd = d - bmid;
                        long x = bd[d + off];
                        long y = x - d;
                        long v = (xlim - x) * 2 + dd;

                        if (v > 12 * (c + (dd < 0 ? -dd : dd)))
                        {
                            if (v > best
                                && xoff < x && x <= xlim - SnakeLimit
                                && yoff < y && y <= ylim - SnakeLimit)
                            {
                                for (int k = 0; ; k++)
                                {
                                    if (xv[x + k] != yv[y + k])
                                        break;
                                    if (k == SnakeLimit - 1)
                                    {
                                        best = v;
                                        part.XMid = x;
                                        part.YMid = y;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    if (best > 0)
                    {
                        part.LoMinimal = false;
                        part.HiMinimal = true;
                        return;
                    }
                }
            }

            if (c >= ctxt.TooExpensive)
            {
                long fxybest = -1, fxbest = 0;
                for (long d = fmax; d >= fmin; d -= 2)
                {
                    long x = Math.Min(fd[d + off], xlim);
                    long y = x - d;
                    if (ylim < y)
                    {
                        x = ylim + d;
                        y = ylim;
                    }
                    if (fxybest < x + y)
                    {
                        fxybest = x + y;
                        fxbest = x;
                    }
                }

                long bxybest = long.MaxValue, bxbest = 0;
                for (long d = bmax; d >= bmin; d -= 2)
                {
                    long x = Math.Max(xoff, bd[d + off]);
                    long y = x - d;
                    if (y < yoff)
                    {
                        x = yoff + d;
                        y = yoff;
                    }
                    if (x + y < bxybest)
                    {
                        bxybest = x + y;
                        bxbest = x;
                    }
                }

                if ((xlim + ylim) - bxybest < fxybest - (xoff + yoff))
                {
                    part.XMid = fxbest;
                    part.YMid = fxybest - fxbest;
                    part.LoMinimal = true;
                    part.HiMinimal = false;
                }
                else
                {
                    part.XMid = bxbest;
                    part.YMid = bxybest - bxbest;
                    part.LoMinimal = false;
                    part.HiMinimal = true;
                }
                return;
            }
        }
    }
}
