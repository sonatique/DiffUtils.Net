// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace DiffUtils;

/// <summary>Port of GNU diff3 3.12.</summary>
public static class Diff3Command
{
    private const string VersionText =
        "diff3 (GNU diffutils) 3.12\n" +
        "Copyright (C) 2025 Free Software Foundation, Inc.\n" +
        "License GPLv3+: GNU GPL version 3 or later <https://gnu.org/licenses/gpl.html>.\n" +
        "This is free software: you are free to change and redistribute it.\n" +
        "There is NO WARRANTY, to the extent permitted by law.\n" +
        "\n" +
        "Written by Randy Smith.\n";

    private const string ShortSpec = "aeimvx3AEL:TX";

    private static readonly LongOption[] LongOptions =
    {
        new("diff-program", ArgKind.Required, "diff-program"),
        new("easy-only", ArgKind.None, "3"),
        new("ed", ArgKind.None, "e"),
        new("help", ArgKind.None, "help"),
        new("initial-tab", ArgKind.None, "T"),
        new("label", ArgKind.Required, "L"),
        new("merge", ArgKind.None, "m"),
        new("overlap-only", ArgKind.None, "x"),
        new("show-all", ArgKind.None, "A"),
        new("show-overlap", ArgKind.None, "E"),
        new("strip-trailing-cr", ArgKind.None, "strip-trailing-cr"),
        new("text", ArgKind.None, "a"),
        new("version", ArgKind.None, "v"),
    };

    private const int File0 = 0, File1 = 1, File2 = 2, FileC = 2;
    private const int Fo = 0, Fc = 1;

    private enum DiffType
    {
        Error,
        Add,
        Change,
        Delete,
        All,
        First,
        Second,
        Third,
    }

    private sealed class DLine
    {
        public byte[] Bytes = Array.Empty<byte>();
    }

    private sealed class TwoWayBlock
    {
        public int[,] Range = new int[2, 2]; // inclusive
        public List<DLine>[] Lines = { new(), new() };
        public TwoWayBlock? Next;
    }

    private sealed class ThreeWayBlock
    {
        public DiffType Correspond;
        public int[,] Range = new int[3, 2]; // inclusive
        public List<DLine?>[] Lines = { new(), new(), new() };
        public ThreeWayBlock? Next;
    }

    private sealed class Settings
    {
        public bool Text;
        public bool StripTrailingCr;
        public bool EdScript;
        public bool Flagging;
        public bool InitialTab;
        public bool SimpleOnly;
        public bool OverlapOnly;
        public bool Show2nd;
        public bool FinalWrite;
        public bool Merge;
        public string DiffProgram = "diff";
        public string[] Tags = new string[3];
        public Output Err = null!;
    }

    /// <summary>Runs diff3 with ARGS and returns its exit status.</summary>
    public static int Run(string programName, string[] args, Stream stdout, Stream stderr,
                          HostSettings? settings = null)
        => CommandStreams.Run(programName, stdout, stderr, io => Execute(programName, args, io), settings);

    private static int Execute(string programName, string[] args, CommandStreams io)
    {
        var settings = new Settings();
        settings.Err = io.Err;

        int incompat = 0;
        const int Option3 = 1, OptionA = 2, OptionE = 3, OptionX = 4, Optione = 5, Optionx = 6;
        int tagCount = 0;

        GetoptResult parsed;
        try
        {
            parsed = Getopt.Parse(args, ShortSpec, LongOptions);
        }
        catch (GetoptException ex)
        {
            throw new UsageException(ex.Message);
        }

        foreach (var item in parsed.Options)
        {
            switch (item.Id)
            {
                case "a": settings.Text = true; break;
                case "A":
                    settings.Show2nd = true;
                    settings.Flagging = true;
                    incompat |= 1 << OptionA;
                    break;
                case "x":
                    settings.OverlapOnly = true;
                    incompat |= 1 << Optionx;
                    break;
                case "3":
                    settings.SimpleOnly = true;
                    incompat |= 1 << Option3;
                    break;
                case "i": settings.FinalWrite = true; break;
                case "m": settings.Merge = true; break;
                case "X":
                    settings.OverlapOnly = true;
                    incompat |= 1 << OptionX;
                    break;
                case "E":
                    settings.Flagging = true;
                    incompat |= 1 << OptionE;
                    break;
                case "e": incompat |= 1 << Optione; break;
                case "T": settings.InitialTab = true; break;
                case "strip-trailing-cr": settings.StripTrailingCr = true; break;
                case "v":
                    io.Write(VersionText);
                    return 0;
                case "diff-program": settings.DiffProgram = item.Value ?? "diff"; break;
                case "help":
                    io.Write(UsageText(programName));
                    return 0;
                case "L":
                    if (tagCount < 3) settings.Tags[tagCount++] = item.Value ?? "";
                    else throw new UsageException("too many file label options");
                    break;
            }
        }

        settings.EdScript = incompat != 0 && !settings.Merge;
        if (incompat == 0 && settings.Merge)
        {
            settings.Show2nd = true;
            settings.Flagging = true;
        }

        if ((incompat & (incompat - 1)) != 0
            || (settings.FinalWrite && settings.Merge)
            || (tagCount != 0 && !settings.Flagging))
            throw new UsageException("incompatible options");

        var operands = parsed.Operands;
        if (operands.Count != 3)
        {
            if (operands.Count < 3)
            {
                // getopt permutes operands to the end, so with at least one
                // operand the last one is quoted; otherwise the last raw
                // argument (which may be an option) is.
                string last = operands.Count > 0
                    ? operands[^1]
                    : args.Length == 0 ? programName : args[^1];
                throw new UsageException($"missing operand after {Quote.Locale(last)}");
            }
            throw new UsageException($"extra operand {Quote.Locale(operands[3])}");
        }

        string[] file = { operands[0], operands[1], operands[2] };
        for (int i = tagCount; i < 3; i++) settings.Tags[i] = file[i];

        int common = 2 - ((settings.EdScript || settings.Merge) ? 1 : 0);
        if (file[common] == "-")
        {
            common = 3 - common;
            if (file[0] == "-" || file[common] == "-")
                throw new FatalException("'-' specified for more than one input file");
        }

        int[] mapping = { 0, 3 - common, common };
        int[] revMapping = new int[3];
        for (int i = 0; i < 3; i++) revMapping[mapping[i]] = i;

        string commonName = file[revMapping[FileC]];
        TwoWayBlock? thread1 = ProcessDiff(settings, file[revMapping[File1]], commonName);
        TwoWayBlock? thread0 = ProcessDiff(settings, file[revMapping[File0]], commonName);

        ThreeWayBlock? diff3 = Make3WayDiff(thread0, thread1);

        var output = io.Out;
        bool conflicts;
        try
        {
            if (settings.EdScript)
            {
                conflicts = OutputEdScript(output, settings, diff3, mapping, revMapping);
            }
            else if (settings.Merge)
            {
                byte[] input = ReadInput(file[revMapping[File0]]);
                conflicts = OutputMerge(output, settings, diff3, mapping, revMapping, input);
            }
            else
            {
                OutputNormal(output, settings, diff3, mapping, revMapping);
                conflicts = false;
            }
        }
        finally
        {
            output.Flush();
            settings.Err.Flush();
        }

        return conflicts ? 1 : 0;
    }

    private static TwoWayBlock? ProcessDiff(Settings settings, string fileA, string fileB)
    {
        var args = new List<string>();
        if (settings.Text) args.Add("-a");
        if (settings.StripTrailingCr) args.Add("--strip-trailing-cr");
        args.Add("--horizon-lines=100");
        args.Add("---no-directory");
        args.Add("--");
        args.Add(fileA);
        args.Add(fileB);

        byte[] diffOutput;
        int status;
        using (var ms = new MemoryStream())
        {
            status = DiffCommand.Execute("diff", args.ToArray(),
                                         new CommandStreams(ms, settings.Err.Stream),
                                         outputIsPipe: true);
            diffOutput = ms.ToArray();
        }

        if (status >= 2)
        {
            throw new FatalException($"subsidiary program " +
                $"{Quote.Locale(settings.DiffProgram)} failed (exit status {status})");
        }

        if (diffOutput.Length != 0 && diffOutput[^1] != (byte)'\n')
            throw new FatalException("invalid diff format; incomplete last line");

        return ParseDiff(settings, diffOutput);
    }

    private static TwoWayBlock? ParseDiff(Settings settings, byte[] data)
    {
        TwoWayBlock? head = null;
        TwoWayBlock? tail = null;
        int p = 0;

        while (p < data.Length)
        {
            var block = new TwoWayBlock();
            DiffType type = ParseControl(data, ref p, block);
            if (type == DiffType.Error || p >= data.Length || data[p] != (byte)'\n')
                throw new FatalException("invalid diff format");

            p++; // newline after control

            switch (type)
            {
                case DiffType.Add: block.Range[0, 0]++; break;
                case DiffType.Delete: block.Range[1, 0]++; break;
                case DiffType.Change: break;
                default: throw new FatalException("internal error: invalid diff type in process_diff");
            }

            if (type != DiffType.Add)
            {
                int n = NumLines(block, 0);
                for (int i = 0; i < n; i++)
                    block.Lines[0].Add(ScanDiffLine(data, ref p, (byte)'<', settings.EdScript, settings.Err));
            }

            if (type == DiffType.Change)
            {
                if (p + 4 > data.Length || data[p] != (byte)'-' || data[p + 1] != (byte)'-'
                    || data[p + 2] != (byte)'-' || data[p + 3] != (byte)'\n')
                    throw new FatalException("invalid diff format; invalid change separator");
                p += 4;
            }

            if (type != DiffType.Delete)
            {
                int n = NumLines(block, 1);
                for (int i = 0; i < n; i++)
                    block.Lines[1].Add(ScanDiffLine(data, ref p, (byte)'>', settings.EdScript, settings.Err));
            }

            if (tail == null) head = block;
            else tail.Next = block;
            tail = block;
        }

        return head;
    }

    private static DiffType ParseControl(byte[] data, ref int p, TwoWayBlock block)
    {
        p = SkipWhite(data, p);
        if (!TryReadNum(data, ref p, out int n0)) return DiffType.Error;
        block.Range[0, 0] = n0;
        p = SkipWhite(data, p);
        if (p < data.Length && data[p] == (byte)',')
        {
            p++;
            if (!TryReadNum(data, ref p, out int n1)) return DiffType.Error;
            block.Range[0, 1] = n1;
        }
        else block.Range[0, 1] = block.Range[0, 0];

        p = SkipWhite(data, p);
        if (p >= data.Length) return DiffType.Error;
        DiffType type = data[p] switch
        {
            (byte)'a' => DiffType.Add,
            (byte)'c' => DiffType.Change,
            (byte)'d' => DiffType.Delete,
            _ => DiffType.Error,
        };
        if (type == DiffType.Error) return type;
        p++;

        p = SkipWhite(data, p);
        if (!TryReadNum(data, ref p, out int m0)) return DiffType.Error;
        block.Range[1, 0] = m0;
        p = SkipWhite(data, p);
        if (p < data.Length && data[p] == (byte)',')
        {
            p++;
            if (!TryReadNum(data, ref p, out int m1)) return DiffType.Error;
            block.Range[1, 1] = m1;
            p = SkipWhite(data, p);
        }
        else block.Range[1, 1] = block.Range[1, 0];

        return type;
    }

    private static int SkipWhite(byte[] data, int p)
    {
        while (p < data.Length && (data[p] == (byte)' ' || data[p] == (byte)'\t')) p++;
        return p;
    }

    private static bool TryReadNum(byte[] data, ref int p, out int value)
    {
        value = 0;
        if (p >= data.Length || data[p] < (byte)'0' || data[p] > (byte)'9') return false;
        while (p < data.Length && data[p] >= (byte)'0' && data[p] <= (byte)'9')
        {
            value = value * 10 + (data[p] - (byte)'0');
            p++;
        }
        return true;
    }

    private static DLine ScanDiffLine(byte[] data, ref int p, byte leading,
                                       bool edScript, Output err)
    {
        if (p + 2 > data.Length || data[p] != leading || data[p + 1] != (byte)' ')
            throw new FatalException("invalid diff format; incorrect leading line chars");

        int start = p + 2;
        int q = start;
        while (q < data.Length && data[q] != (byte)'\n') q++;
        if (q >= data.Length)
            throw new FatalException("invalid diff format; incomplete last line");
        q++; // include newline
        int length = q - start;

        if (q < data.Length && data[q] == (byte)'\\')
        {
            if (edScript)
            {
                err.Ascii("diff3:");
                int e = q + 1;
                while (e < data.Length && data[e] != (byte)'\n') e++;
                if (e < data.Length) e++;
                err.Bytes(data.AsSpan(Math.Min(q + 1, data.Length), e - Math.Min(q + 1, data.Length)));
            }
            else
                length--;

            q++;
            while (q < data.Length && data[q] != (byte)'\n') q++;
            if (q < data.Length) q++;
        }

        var line = new DLine { Bytes = data.AsSpan(start, length).ToArray() };
        p = q;
        return line;
    }

    private static int NumLines(TwoWayBlock b, int f) => b.Range[f, 1] - b.Range[f, 0] + 1;
    private static int NumLines(ThreeWayBlock b, int f) => b.Range[f, 1] - b.Range[f, 0] + 1;

    private static ThreeWayBlock? Make3WayDiff(TwoWayBlock? thread0, TwoWayBlock? thread1)
    {
        var current = new[] { thread0, thread1 };
        ThreeWayBlock? result = null;
        ThreeWayBlock? resultEnd = null;
        var lastDiff3 = new ThreeWayBlock
        {
            Range = new int[3, 2],
            Lines = new[] { new List<DLine?>(), new List<DLine?>(), new List<DLine?>() },
        };

        while (current[0] != null || current[1] != null)
        {
            var usingBlocks = new TwoWayBlock?[2];
            var lastUsing = new TwoWayBlock?[2];

            int baseWaterThread =
                current[0] == null ? 1 :
                current[1] == null ? 0 :
                current[0]!.Range[Fc, 0] > current[1]!.Range[Fc, 0] ? 1 : 0;
            int highWaterThread = baseWaterThread;

            TwoWayBlock highWaterDiff = current[highWaterThread]!;
            int highWaterMark = highWaterDiff.Range[Fc, 1];

            usingBlocks[highWaterThread] = lastUsing[highWaterThread] = highWaterDiff;
            current[highWaterThread] = highWaterDiff.Next;
            highWaterDiff.Next = null;

            int otherThread = highWaterThread ^ 1;
            TwoWayBlock? otherDiff = current[otherThread];

            while (otherDiff != null && otherDiff.Range[Fc, 0] <= highWaterMark + 1)
            {
                if (usingBlocks[otherThread] != null)
                    lastUsing[otherThread]!.Next = otherDiff;
                else
                    usingBlocks[otherThread] = otherDiff;
                lastUsing[otherThread] = otherDiff;

                current[otherThread] = current[otherThread]!.Next;
                otherDiff.Next = null;

                if (highWaterMark < otherDiff.Range[Fc, 1])
                {
                    highWaterThread ^= 1;
                    highWaterMark = otherDiff.Range[Fc, 1];
                }

                otherThread = highWaterThread ^ 1;
                otherDiff = current[otherThread];
            }

            var tmp = UsingToDiff3Block(usingBlocks, lastUsing, baseWaterThread,
                                        highWaterThread, lastDiff3);
            if (tmp == null)
                throw new FatalException("internal error: screwup in format of diff blocks");

            if (resultEnd == null) result = tmp;
            else resultEnd.Next = tmp;
            resultEnd = tmp;
            lastDiff3 = tmp;
        }

        return result;
    }

    private static ThreeWayBlock? UsingToDiff3Block(TwoWayBlock?[] usingBlocks,
                                                    TwoWayBlock?[] lastUsing,
                                                    int lowThread, int highThread,
                                                    ThreeWayBlock lastDiff3)
    {
        int lowC = usingBlocks[lowThread]!.Range[Fc, 0];
        int highC = lastUsing[highThread]!.Range[Fc, 1];

        var low = new int[2];
        var high = new int[2];
        for (int d = 0; d < 2; d++)
        {
            if (usingBlocks[d] != null)
            {
                low[d] = lowC - usingBlocks[d]!.Range[Fc, 0] + usingBlocks[d]!.Range[Fo, 0];
                high[d] = highC - lastUsing[d]!.Range[Fc, 1] + lastUsing[d]!.Range[Fo, 1];
            }
            else
            {
                low[d] = lowC - lastDiff3.Range[FileC, 1] + lastDiff3.Range[File0 + d, 1];
                high[d] = highC - lastDiff3.Range[FileC, 1] + lastDiff3.Range[File0 + d, 1];
            }
        }

        var result = CreateDiff3Block(low[0], high[0], low[1], high[1], lowC, highC);

        for (int d = 0; d < 2; d++)
        {
            for (TwoWayBlock? ptr = usingBlocks[d]; ptr != null; ptr = ptr.Next)
            {
                int resultOffset = ptr.Range[Fc, 0] - lowC;
                if (!CopyStringList(ptr.Lines[Fc], result.Lines[FileC], resultOffset,
                                    NumLines(ptr, Fc)))
                    return null;
            }
        }

        for (int d = 0; d < 2; d++)
        {
            TwoWayBlock? u = usingBlocks[d];
            int lo = low[d], hi = high[d];

            for (int i = 0; i + lo < (u != null ? u.Range[Fo, 0] : hi + 1); i++)
                result.Lines[File0 + d][i] = result.Lines[FileC][i];

            for (TwoWayBlock? ptr = u; ptr != null; ptr = ptr.Next)
            {
                int resultOffset = ptr.Range[Fo, 0] - lo;
                if (!CopyStringList(ptr.Lines[Fo], result.Lines[File0 + d], resultOffset,
                                    NumLines(ptr, Fo)))
                    return null;

                int lineC = ptr.Range[Fc, 1] + 1 - lowC;
                for (int i = ptr.Range[Fo, 1] + 1 - lo;
                     i < (ptr.Next != null ? ptr.Next.Range[Fo, 0] : hi + 1) - lo;
                     i++)
                {
                    result.Lines[File0 + d][i] = result.Lines[FileC][lineC];
                    lineC++;
                }
            }
        }

        if (usingBlocks[0] == null)
            result.Correspond = DiffType.Second;
        else if (usingBlocks[1] == null)
            result.Correspond = DiffType.First;
        else
        {
            int nl0 = NumLines(result, File0);
            int nl1 = NumLines(result, File1);
            if (nl0 != nl1 || !CompareLineList(result.Lines[File0], result.Lines[File1], nl0))
                result.Correspond = DiffType.All;
            else
                result.Correspond = DiffType.Third;
        }

        return result;
    }

    private static bool CopyStringList(List<DLine> from, List<DLine?> to, int offset, int count)
    {
        for (int i = 0; i < count; i++)
        {
            DLine src = from[i];
            DLine? dst = to[offset + i];
            if (dst != null)
            {
                if (!src.Bytes.AsSpan().SequenceEqual(dst.Bytes))
                    return false;
            }
            else
                to[offset + i] = src;
        }
        return true;
    }

    private static ThreeWayBlock CreateDiff3Block(int low0, int high0, int low1, int high1,
                                                  int low2, int high2)
    {
        var result = new ThreeWayBlock
        {
            Correspond = DiffType.Error,
            Range = new int[3, 2],
        };
        result.Range[File0, 0] = low0;
        result.Range[File0, 1] = high0;
        result.Range[File1, 0] = low1;
        result.Range[File1, 1] = high1;
        result.Range[File2, 0] = low2;
        result.Range[File2, 1] = high2;
        for (int f = 0; f < 3; f++)
        {
            int n = NumLines(result, f);
            result.Lines[f] = new List<DLine?>(Math.Max(0, n));
            for (int i = 0; i < n; i++) result.Lines[f].Add(null);
        }
        return result;
    }

    private static bool CompareLineList(List<DLine?> a, List<DLine?> b, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (a[i] == null || b[i] == null || !a[i]!.Bytes.AsSpan().SequenceEqual(b[i]!.Bytes))
                return false;
        }
        return true;
    }

    private static void OutputNormal(Output output, Settings settings, ThreeWayBlock? diff,
                                     int[] mapping, int[] revMapping)
    {
        int[] skew = { 2, 3, 1 };
        string prefix = settings.InitialTab ? "\t" : "  ";

        for (ThreeWayBlock? ptr = diff; ptr != null; ptr = ptr.Next)
        {
            string x;
            int dontPrint;
            int oddOneOut;
            switch (ptr.Correspond)
            {
                case DiffType.All:
                    x = "";
                    dontPrint = 3;
                    oddOneOut = 3;
                    break;
                case DiffType.First:
                case DiffType.Second:
                case DiffType.Third:
                    oddOneOut = revMapping[(int)ptr.Correspond - (int)DiffType.First];
                    x = (oddOneOut + 1).ToString();
                    dontPrint = oddOneOut == 0 ? 1 : 0;
                    break;
                default:
                    throw new FatalException("internal error: invalid diff type passed to output");
            }

            output.Ascii($"===={x}\n");

            for (int i = 0; i < 3; i = oddOneOut == 1 ? skew[i] : i + 1)
            {
                int realFile = mapping[i];
                int lowT = ptr.Range[realFile, 0];
                int highT = ptr.Range[realFile, 1];

                output.Ascii($"{i + 1}:");
                switch (lowT - highT)
                {
                    case 1: output.Ascii($"{lowT - 1}a\n"); break;
                    case 0: output.Ascii($"{lowT}c\n"); break;
                    default: output.Ascii($"{lowT},{highT}c\n"); break;
                }

                if (i == dontPrint) continue;

                if (lowT <= highT)
                {
                    for (int line = 0; ; line++)
                    {
                        output.Ascii(prefix);
                        DLine? cp = ptr.Lines[realFile][line];
                        byte[] bytes = cp?.Bytes ?? Array.Empty<byte>();
                        output.Bytes(bytes);
                        if (highT - lowT <= line)
                        {
                            if (bytes.Length == 0 || bytes[^1] != (byte)'\n')
                                output.Ascii("\n\\ No newline at end of file\n");
                            break;
                        }
                    }
                }
            }
        }
    }

    private static bool OutputEdScript(Output output, Settings settings, ThreeWayBlock? diff,
                                       int[] mapping, int[] revMapping)
    {
        bool conflictsFound = false;

        for (ThreeWayBlock? b = Reverse(diff); b != null; b = b.Next)
        {
            DiffType type = b.Correspond == DiffType.All
                ? DiffType.All
                : DiffType.First + revMapping[(int)b.Correspond - (int)DiffType.First];

            bool conflict;
            switch (type)
            {
                default: continue;
                case DiffType.Second:
                    if (!settings.Show2nd) continue;
                    conflict = true;
                    break;
                case DiffType.Third:
                    if (settings.OverlapOnly) continue;
                    conflict = false;
                    break;
                case DiffType.All:
                    if (settings.SimpleOnly) continue;
                    conflict = settings.Flagging;
                    break;
            }

            int low0 = b.Range[mapping[File0], 0];
            int high0 = b.Range[mapping[File0], 1];

            if (conflict)
            {
                conflictsFound = true;

                output.Ascii($"{high0}a\n");
                bool leadingDot = false;
                if (type == DiffType.All)
                {
                    if (settings.Show2nd)
                    {
                        output.Ascii("||||||| ");
                        output.Text(settings.Tags[1]);
                        output.Ascii("\n");
                        leadingDot = DotLines(output, b, mapping[File1]);
                    }
                    output.Ascii("=======\n");
                    leadingDot |= DotLines(output, b, mapping[File2]);
                }
                output.Ascii(">>>>>>> ");
                output.Text(settings.Tags[2]);
                output.Ascii("\n");
                UndotLines(output, leadingDot, high0 + 2,
                           NumLines(b, mapping[File1]) + NumLines(b, mapping[File2]) + 1);

                output.Ascii($"{low0 - 1}a\n<<<<<<< ");
                output.Text(type == DiffType.All ? settings.Tags[0] : settings.Tags[1]);
                output.Ascii("\n");
                leadingDot = false;
                if (type == DiffType.Second)
                {
                    leadingDot = DotLines(output, b, mapping[File1]);
                    output.Ascii("=======\n");
                }
                UndotLines(output, leadingDot, low0 + 1, NumLines(b, mapping[File1]));
            }
            else if (NumLines(b, mapping[File2]) == 0)
            {
                if (low0 == high0) output.Ascii($"{low0}d\n");
                else output.Ascii($"{low0},{high0}d\n");
            }
            else
            {
                switch (high0 - low0)
                {
                    case -1: output.Ascii($"{high0}a\n"); break;
                    case 0: output.Ascii($"{high0}c\n"); break;
                    default: output.Ascii($"{low0},{high0}c\n"); break;
                }
                UndotLines(output, DotLines(output, b, mapping[File2]), low0,
                           NumLines(b, mapping[File2]));
            }
        }

        if (settings.FinalWrite) output.Ascii("w\nq\n");
        return conflictsFound;
    }

    private static bool DotLines(Output output, ThreeWayBlock b, int fileNum)
    {
        bool leadingDot = false;
        for (int i = 0; i < NumLines(b, fileNum); i++)
        {
            DLine? line = b.Lines[fileNum][i];
            byte[] bytes = line?.Bytes ?? Array.Empty<byte>();
            if (bytes.Length != 0 && bytes[0] == (byte)'.')
            {
                leadingDot = true;
                output.Byte((byte)'.');
            }
            output.Bytes(bytes);
        }
        return leadingDot;
    }

    private static void UndotLines(Output output, bool leadingDot, int start, int num)
    {
        output.Ascii(".\n");
        if (leadingDot)
        {
            if (num == 1) output.Ascii($"{start}s/^\\.//\n");
            else output.Ascii($"{start},{start + num - 1}s/^\\.//\n");
        }
    }

    private static ThreeWayBlock? Reverse(ThreeWayBlock? diff)
    {
        ThreeWayBlock? prev = null;
        for (ThreeWayBlock? tmp = diff; tmp != null;)
        {
            ThreeWayBlock? next = tmp.Next;
            tmp.Next = prev;
            prev = tmp;
            tmp = next;
        }
        return prev;
    }

    private static bool OutputMerge(Output output, Settings settings, ThreeWayBlock? diff,
                                    int[] mapping, int[] revMapping, byte[] input)
    {
        bool conflictsFound = false;
        int linesRead = 0;
        List<DLine> inputLines = SplitLines(input);
        int inputIndex = 0;

        for (ThreeWayBlock? b = diff; b != null; b = b.Next)
        {
            DiffType type = b.Correspond == DiffType.All
                ? DiffType.All
                : DiffType.First + revMapping[(int)b.Correspond - (int)DiffType.First];
            string format2nd = "<<<<<<< %s\n";

            bool conflict;
            switch (type)
            {
                default: continue;
                case DiffType.Second:
                    if (!settings.Show2nd) continue;
                    conflict = true;
                    break;
                case DiffType.Third:
                    if (settings.OverlapOnly) continue;
                    conflict = false;
                    break;
                case DiffType.All:
                    if (settings.SimpleOnly) continue;
                    conflict = settings.Flagging;
                    format2nd = "||||||| %s\n";
                    break;
            }

            int i0 = b.Range[File0, 0] - linesRead - 1;
            linesRead += i0;
            while (0 <= --i0)
            {
                if (inputIndex >= inputLines.Count) throw new FatalException("input file shrank");
                output.Bytes(inputLines[inputIndex++].Bytes);
            }

            if (conflict)
            {
                conflictsFound = true;
                if (type == DiffType.All)
                {
                    output.Ascii("<<<<<<< ");
                    output.Text(settings.Tags[0]);
                    output.Ascii("\n");
                    WriteBlockLines(output, b, mapping[File0]);
                }
                if (settings.Show2nd)
                {
                    int at = format2nd.IndexOf("%s", StringComparison.Ordinal);
                    output.Ascii(format2nd[..at]);
                    output.Text(settings.Tags[1]);
                    output.Ascii(format2nd[(at + 2)..]);
                    WriteBlockLines(output, b, mapping[File1]);
                }
                output.Ascii("=======\n");
            }

            WriteBlockLines(output, b, mapping[File2]);

            if (conflict)
            {
                output.Ascii(">>>>>>> ");
                output.Text(settings.Tags[2]);
                output.Ascii("\n");
            }

            int i1 = NumLines(b, File0);
            linesRead += i1;
            while (0 <= --i1)
            {
                if (inputIndex >= inputLines.Count) throw new FatalException("input file shrank");
                inputIndex++;
            }
        }

        while (inputIndex < inputLines.Count)
            output.Bytes(inputLines[inputIndex++].Bytes);
        return conflictsFound;
    }

    private static void WriteBlockLines(Output output, ThreeWayBlock b, int fileNum)
    {
        for (int i = 0; i < NumLines(b, fileNum); i++)
        {
            DLine? line = b.Lines[fileNum][i];
            if (line != null) output.Bytes(line.Bytes);
        }
    }

    private static List<DLine> SplitLines(byte[] data)
    {
        var result = new List<DLine>();
        int start = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] == (byte)'\n')
            {
                result.Add(new DLine { Bytes = data.AsSpan(start, i - start + 1).ToArray() });
                start = i + 1;
            }
        }
        if (start < data.Length)
            result.Add(new DLine { Bytes = data.AsSpan(start).ToArray() });
        return result;
    }

    private static byte[] ReadInput(string path)
    {
        IFileSystem fs = Host.Settings.FileSystem;
        if (path == "-")
            return ReadAll(fs.OpenStandardInput());
        FileResult<Stream> opened = fs.OpenRead(path);
        if (!opened.Ok)
            throw new FileErrorException(opened.Error);
        using Stream stream = opened.Value;
        return ReadAll(stream);
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static string UsageText(string programName)
    {
        return
$@"Usage: {Quote.Shell(programName)} [OPTION]... MYFILE OLDFILE YOURFILE
Compare three files line by line.

Mandatory arguments to long options are mandatory for short options too.
  -A, --show-all              output all changes, bracketing conflicts

  -e, --ed                    output ed script incorporating changes
                                from OLDFILE to YOURFILE into MYFILE
  -E, --show-overlap          like -e, but bracket conflicts
  -3, --easy-only             like -e, but incorporate only nonoverlapping changes
  -x, --overlap-only          like -e, but incorporate only overlapping changes
  -X                          like -x, but bracket conflicts
  -i                          append 'w' and 'q' commands to ed scripts

  -m, --merge                 output actual merged file, according to
                                -A if no other options are given

  -a, --text                  treat all files as text
      --strip-trailing-cr     strip trailing carriage return on input
  -T, --initial-tab           make tabs line up by prepending a tab
      --diff-program=PROGRAM  use PROGRAM to compare files
  -L, --label=LABEL           use LABEL instead of file name
                                (can be repeated up to three times)

      --help                  display this help and exit
  -v, --version               output version information and exit

The default output format is a somewhat human-readable representation of
the changes.

The -e, -E, -x, -X (and corresponding long) options cause an ed script
to be output instead of the default.

Finally, the -m (--merge) option causes diff3 to do the merge internally
and output the actual merged file.  For unusual input, this is more
robust than using ed.

If a FILE is '-', read standard input.
Exit status is 0 if successful, 1 if conflicts, 2 if trouble.

Report bugs to: bug-diffutils@gnu.org
GNU diffutils home page: <https://www.gnu.org/software/diffutils/>
General help using GNU software: <https://www.gnu.org/gethelp/>
".ReplaceLineEndings("\n");
    }
}
