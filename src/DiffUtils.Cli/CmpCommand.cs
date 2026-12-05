using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace DiffUtils.Cli;

/// <summary>Port of GNU cmp 3.12.</summary>
public static class CmpCommand
{
    private const string VersionText =
        "cmp (GNU diffutils) 3.12\n" +
        "Copyright (C) 2025 Free Software Foundation, Inc.\n" +
        "License GPLv3+: GNU GPL version 3 or later <https://gnu.org/licenses/gpl.html>.\n" +
        "This is free software: you are free to change and redistribute it.\n" +
        "There is NO WARRANTY, to the extent permitted by law.\n" +
        "\n" +
        "Written by Torbjorn Granlund and David MacKenzie.\n";

    private const string ShortSpec = "bci:ln:sv";

    private static readonly LongOption[] LongOptions =
    {
        new("print-bytes", ArgKind.None, "b"),
        new("print-chars", ArgKind.None, "c"),
        new("ignore-initial", ArgKind.Required, "i"),
        new("verbose", ArgKind.None, "l"),
        new("bytes", ArgKind.Required, "n"),
        new("silent", ArgKind.None, "s"),
        new("quiet", ArgKind.None, "s"),
        new("version", ArgKind.None, "v"),
        new("help", ArgKind.None, "help"),
    };

    private enum ComparisonType
    {
        FirstDiff,
        AllDiffs,
        NoStdout,
        Status,
    }

    public static int Run(string programName, string[] args)
    {
        ComparisonType comparison = ComparisonType.FirstDiff;
        bool printBytes = false;
        long[] ignoreInitial = { 0, 0 };
        long bytes = long.MaxValue;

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
                case "b":
                case "c":
                    printBytes = true;
                    break;
                case "i":
                    {
                        string value = item.Value ?? "";
                        int pos = 0;
                        SpecifyIgnoreInitial(ignoreInitial, 0, value, ref pos, ':');
                        if (pos < value.Length && value[pos] == ':')
                        {
                            pos++;
                            SpecifyIgnoreInitial(ignoreInitial, 1, value, ref pos, '\0');
                        }
                        else if (ignoreInitial[1] < ignoreInitial[0] || ignoreInitial[0] < 0)
                            ignoreInitial[1] = ignoreInitial[0];
                        break;
                    }
                case "l":
                    SetComparison(ref comparison, ComparisonType.AllDiffs);
                    break;
                case "n":
                    {
                        long n = ParseLimit(item.Value ?? "");
                        bytes = Math.Min(bytes, n);
                        break;
                    }
                case "s":
                    SetComparison(ref comparison, ComparisonType.Status);
                    break;
                case "v":
                    Console.Out.Write(VersionText);
                    return 0;
                case "help":
                    Console.Out.Write(UsageText(programName));
                    return 0;
            }
        }

        var operands = parsed.Operands;
        if (operands.Count == 0)
        {
            // GNU quotes argv[argc - 1]; with no operands that is the last
            // raw argument (which may be an option or its value).
            string last = args.Length == 0 ? programName : args[^1];
            throw new UsageException($"missing operand after {Quote.Locale(last)}");
        }

        string[] file = { operands[0], operands.Count > 1 ? operands[1] : "-" };
        int op = 2;
        for (int f = 0; f < 2 && op < operands.Count; f++)
        {
            string arg = operands[op++];
            int pos = 0;
            SpecifyIgnoreInitial(ignoreInitial, f, arg, ref pos, '\0');
        }

        if (op < operands.Count)
            throw new UsageException($"extra operand {Quote.Locale(operands[op])}");

        byte[] data0 = Array.Empty<byte>();
        byte[] data1 = Array.Empty<byte>();
        bool regular0 = false, regular1 = false;
        string? readError0 = null, readError1 = null;

        // Two files with the same name and offset are identical. GNU still
        // opens the first name once for diagnostics, then returns without
        // reading either input.
        if (0 <= ignoreInitial[0] && ignoreInitial[0] == ignoreInitial[1]
            && string.Equals(file[0], file[1], StringComparison.Ordinal))
        {
            if (file[0] == "-" || Directory.Exists(file[0]))
                return 0;
            try
            {
                using var probe = new FileStream(file[0], FileMode.Open,
                                                 FileAccess.Read, FileShare.ReadWrite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException)
            {
                if (comparison != ComparisonType.Status)
                {
                    Console.Error.Write($"{programName}: {Quote.Shell(file[0])}: " +
                                        $"{FileErrorMessage(file[0], ex)}\n");
                }
                return 2;
            }
            return 0;
        }

        if (comparison != ComparisonType.AllDiffs)
            return CompareStreams(programName, file, ignoreInitial, bytes,
                                  printBytes, comparison);

        for (int f = 0; f < 2; f++)
        {
            string path = file[f];
            byte[] data = Array.Empty<byte>();
            bool regular;
            string? readError = null;

            if (path == "-")
            {
                Stream stdin = Console.OpenStandardInput();
                regular = StandardInputIsSeekable(stdin);
                try
                {
                    data = ReadAll(stdin);
                }
                catch (IOException)
                {
                    readError = "Input/output error";
                }
            }
            else if (Directory.Exists(path))
            {
                // open(2) succeeds on a directory; the failure happens on read.
                // GNU reads before comparing, so this error is never hidden by -s.
                regular = false;
                readError = "Is a directory";
            }
            else
            {
                try
                {
                    data = File.ReadAllBytes(path);
                    regular = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException)
                {
                    if (comparison != ComparisonType.Status)
                    {
                        Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                            $"{FileErrorMessage(path, ex)}\n");
                    }
                    return 2;
                }
            }

            if (f == 0) { data0 = data; regular0 = regular; readError0 = readError; }
            else { data1 = data; regular1 = regular; readError1 = readError; }
        }

        // Same physical file and same initial offset: identical.
        if (file[0] != "-" && file[1] != "-"
            && 0 <= ignoreInitial[0] && ignoreInitial[0] == ignoreInitial[1]
            && SameFile(file[0], file[1]))
            return 0;

        // Port of cmp.c's skip loop: it runs for both files before any read
        // error is reported, and reports EOVERFLOW for a negative (overflowed)
        // skip on an input that cannot be repositioned.
        long start0 = 0;
        long start1 = 0;
        for (int f = 0; f < 2; f++)
        {
            long ig = ignoreInitial[f];
            if (ig == 0)
                continue;

            bool regular = f == 0 ? regular0 : regular1;
            if (ig < 0)
            {
                if (!regular)
                {
                    Console.Error.Write($"{programName}: {Quote.Shell(file[f])}: " +
                                        "Value too large for defined data type\n");
                    return 2;
                }

                // For a regular file, pretend to be at end of file.
                if (f == 0) start0 = data0.LongLength;
                else start1 = data1.LongLength;
            }
            else
            {
                byte[] data = f == 0 ? data0 : data1;
                long start = Math.Min(ig, data.LongLength);
                if (f == 0) start0 = start;
                else start1 = start;

                // Discarding the prefix is where GNU hits a read error.
                string? error = f == 0 ? readError0 : readError1;
                if (error != null)
                {
                    Console.Error.Write($"{programName}: {Quote.Shell(file[f])}: {error}\n");
                    return 2;
                }
            }
        }

        if (readError0 != null)
        {
            Console.Error.Write($"{programName}: {Quote.Shell(file[0])}: {readError0}\n");
            return 2;
        }
        if (readError1 != null)
        {
            Console.Error.Write($"{programName}: {Quote.Shell(file[1])}: {readError1}\n");
            return 2;
        }

        long available0 = Math.Max(0, data0.LongLength - start0);
        long available1 = Math.Max(0, data1.LongLength - start1);
        long compareLength = Math.Min(bytes, Math.Min(available0, available1));

        long diffIndex = -1;
        long common = compareLength;
        long first = FirstDifference(data0, (int)start0, data1, (int)start1, compareLength);
        if (first < compareLength)
        {
            diffIndex = first;
            common = first;
        }

        long byteNumber = common + 1;
        long lineNumber = 1;
        bool atLineStart = true;
        if (comparison == ComparisonType.FirstDiff && common != 0)
        {
            lineNumber += CountNewlines(data0, (int)start0, common);
            atLineStart = data0[(int)(start0 + common - 1)] == (byte)'\n';
        }

        if (diffIndex >= 0)
        {
            byte c0 = data0[(int)(start0 + diffIndex)];
            byte c1 = data1[(int)(start1 + diffIndex)];
            switch (comparison)
            {
                case ComparisonType.FirstDiff:
                    if (!printBytes)
                    {
                        string unit = Unicode.HardMessagesLocale ? "byte" : "char";
                        Console.Out.Write($"{file[0]} {file[1]} differ: {unit} " +
                                          $"{byteNumber}, line {lineNumber}\n");
                    }
                    else
                    {
                        Console.Out.Write($"{file[0]} {file[1]} differ: byte {byteNumber}, line {lineNumber} is " +
                                          $"{Oct(c0)} {Sprintc(c0)} {Oct(c1)} {Sprintc(c1)}\n");
                    }
                    return 1;

                case ComparisonType.Status:
                    return 1;

                case ComparisonType.AllDiffs:
                    {
                        int width = OffsetWidth(bytes,
                            ignoreInitial[0], regular0, data0.LongLength,
                            ignoreInitial[1], regular1, data1.LongLength);
                        var sb = new StringBuilder();
                        int vectorWidth = Vector<byte>.Count;
                        var all = new Vector<byte>(0xFF);
                        long i = diffIndex;
                        while (i < compareLength)
                        {
                            if (Vector.IsHardwareAccelerated
                                && i + vectorWidth <= compareLength)
                            {
                                var va = new Vector<byte>(data0, (int)(start0 + i));
                                var vb = new Vector<byte>(data1, (int)(start1 + i));
                                var eq = Vector.Equals(va, vb);
                                if (eq == all)
                                {
                                    i += vectorWidth;
                                    continue;
                                }
                                for (int lane = 0; lane < vectorWidth; lane++)
                                {
                                    if (eq[lane] == 0)
                                        AppendDifference(sb, width, printBytes,
                                            i + lane + 1,
                                            data0[(int)(start0 + i + lane)],
                                            data1[(int)(start1 + i + lane)]);
                                }
                                i += vectorWidth;
                                continue;
                            }

                            byte a = data0[(int)(start0 + i)];
                            byte b = data1[(int)(start1 + i)];
                            if (a != b)
                                AppendDifference(sb, width, printBytes, i + 1, a, b);
                            i++;
                        }
                        Console.Out.Write(sb.ToString());
                        // GNU's -l still reports EOF when the files have
                        // different lengths, even after listing differences.
                        if (!(bytes <= Math.Min(available0, available1))
                            && available0 != available1)
                        {
                            bool eofOnSecond = available1 < available0;
                            string name = Quote.Locale(file[eofOnSecond ? 1 : 0]);
                            Console.Error.Write(
                                $"cmp: EOF on {name} after byte {compareLength}\n");
                        }
                        return 1;
                    }

                case ComparisonType.NoStdout:
                    return 1;
            }
        }

        if (!(bytes <= Math.Min(available0, available1))
            && available0 != available1)
        {
            // EOF diagnostics are printed unless a prior -l difference or -s
            // suppressed them.
            if (comparison != ComparisonType.Status)
            {
                bool eofOnSecond = available1 < available0;
                string name = Quote.Locale(file[eofOnSecond ? 1 : 0]);
                string msg;
                if (byteNumber == 1)
                    msg = $"cmp: EOF on {name} which is empty\n";
                else if (comparison != ComparisonType.FirstDiff)
                    msg = $"cmp: EOF on {name} after byte {byteNumber - 1}\n";
                else if (atLineStart)
                    msg = $"cmp: EOF on {name} after byte {byteNumber - 1}, line {lineNumber - 1}\n";
                else
                    msg = $"cmp: EOF on {name} after byte {byteNumber - 1}, in line {lineNumber}\n";
                Console.Error.Write(msg);
            }
            return 1;
        }

        return 0;
    }

    private static void SetComparison(ref ComparisonType current, ComparisonType next)
    {
        if (current != ComparisonType.FirstDiff && current != next)
            throw new UsageException("options -l and -s are incompatible");
        current = next;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long FirstDifference(byte[] a, int ao, byte[] b, int bo, long length)
    {
        long i = 0;
        int width = Vector<byte>.Count;
        if (Vector.IsHardwareAccelerated && length >= width)
        {
            var all = new Vector<byte>(0xFF);
            while (i + width <= length)
            {
                var va = new Vector<byte>(a, (int)(ao + i));
                var vb = new Vector<byte>(b, (int)(bo + i));
                var eq = Vector.Equals(va, vb);
                if (eq != all)
                {
                    for (int lane = 0; lane < width; lane++)
                        if (eq[lane] == 0)
                            return i + lane;
                }
                i += width;
            }
        }

        while (i < length && a[ao + (int)i] == b[bo + (int)i])
            i++;
        return i;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long CountNewlines(byte[] data, int start, long length)
    {
        long count = 0;
        long i = 0;
        int width = Vector<byte>.Count;
        if (Vector.IsHardwareAccelerated && length >= width)
        {
            var newline = new Vector<byte>((byte)'\n');
            while (i + width <= length)
            {
                var v = new Vector<byte>(data, start + (int)i);
                var eq = Vector.Equals(v, newline);
                var lanes = Vector.AsVectorUInt64(eq);
                for (int lane = 0; lane < Vector<ulong>.Count; lane++)
                    count += BitOperations.PopCount(lanes[lane]) / 8;
                i += width;
            }
        }

        for (; i < length; i++)
            if (data[start + (int)i] == (byte)'\n')
                count++;
        return count;
    }

    private static void AppendDifference(StringBuilder sb, int width, bool printBytes,
                                         long n, byte a, byte b)
    {
        sb.Append(n.ToString(CultureInfo.InvariantCulture).PadLeft(width))
          .Append(' ').Append(Oct(a)).Append(' ');
        if (printBytes)
            sb.Append(Sprintc(a).PadRight(4)).Append(' ');
        sb.Append(Oct(b));
        if (printBytes)
            sb.Append(' ').Append(Sprintc(b));
        sb.Append('\n');
    }

    private sealed class CmpSide : IDisposable
    {
        public Stream? Stream;
        public bool Owns;
        public bool Seekable;
        public bool Eof;
        public bool Opened;
        public string? DeferredError;

        public void Dispose()
        {
            if (Owns)
                Stream?.Dispose();
        }
    }

    private const int StreamBlockSize = 64 * 1024;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int CompareStreams(string programName, string[] file,
                                      long[] ignoreInitial, long bytes,
                                      bool printBytes, ComparisonType comparison)
    {
        var sides = new[] { new CmpSide(), new CmpSide() };
        try
        {
            // GNU opens both files before applying skips, so a later open
            // error is reported before an earlier skip error.
            for (int f = 0; f < 2; f++)
            {
                string path = file[f];
                var side = sides[f];

                if (path == "-")
                {
                    Stream stdin = Console.OpenStandardInput();
                    side.Stream = stdin;
                    side.Seekable = StandardInputIsSeekable(stdin);
                    side.Opened = true;
                    continue;
                }

                if (Directory.Exists(path))
                {
                    side.DeferredError = "Is a directory";
                    side.Opened = true;
                    continue;
                }

                try
                {
                    side.Stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                                 FileShare.ReadWrite);
                    side.Owns = true;
                    side.Seekable = true;
                    side.Opened = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException)
                {
                    if (comparison != ComparisonType.Status)
                    {
                        Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                            $"{FileErrorMessage(path, ex)}\n");
                    }
                    return 2;
                }
            }

            if (file[0] != "-" && file[1] != "-"
                && 0 <= ignoreInitial[0] && ignoreInitial[0] == ignoreInitial[1]
                && sides[0].Opened && sides[1].Opened
                && SameFile(file[0], file[1]))
                return 0;

            for (int f = 0; f < 2; f++)
            {
                var side = sides[f];
                string path = file[f];
                long ig = ignoreInitial[f];

                if (ig < 0)
                {
                    if (side.Seekable)
                        side.Eof = true;
                    else
                    {
                        Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                            "Value too large for defined data type\n");
                        return 2;
                    }
                }
                else if (ig > 0)
                {
                    if (side.DeferredError != null)
                    {
                        Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                            $"{side.DeferredError}\n");
                        return 2;
                    }

                    if (side.Seekable)
                    {
                        try
                        {
                            if (ig >= side.Stream!.Length)
                                side.Eof = true;
                            else
                                side.Stream.Seek(ig, SeekOrigin.Begin);
                        }
                        catch (Exception ex) when (ex is IOException or NotSupportedException
                                                   or ArgumentOutOfRangeException)
                        {
                            Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                                "Invalid argument\n");
                            return 2;
                        }
                    }
                    else
                    {
                        byte[] scratch = new byte[StreamBlockSize];
                        long left = ig;
                        while (left > 0)
                        {
                            int want = (int)Math.Min(scratch.Length, left);
                            int n;
                            try
                            {
                                n = side.Stream!.Read(scratch, 0, want);
                            }
                            catch (IOException)
                            {
                                Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                                    "Input/output error\n");
                                return 2;
                            }
                            if (n <= 0)
                            {
                                side.Eof = true;
                                break;
                            }
                            left -= n;
                        }
                    }
                }
            }

            for (int f = 0; f < 2; f++)
            {
                if (sides[f].DeferredError != null)
                {
                    Console.Error.Write($"{programName}: {Quote.Shell(file[f])}: " +
                                        $"{sides[f].DeferredError}\n");
                    return 2;
                }
            }

            byte[] buffer0 = new byte[StreamBlockSize];
            byte[] buffer1 = new byte[StreamBlockSize];
            long compared = 0;
            long lineNumber = 1;
            bool atLineStart = true;
            bool needLines = comparison == ComparisonType.FirstDiff;

            while (compared < bytes)
            {
                int want = (int)Math.Min(StreamBlockSize, bytes - compared);
                int read0 = sides[0].Eof ? 0
                    : ReadFull(sides[0].Stream!, buffer0, want,
                               ref sides[0].Eof, programName, file[0]);
                if (read0 < 0)
                    return 2;
                int read1 = sides[1].Eof ? 0
                    : ReadFull(sides[1].Stream!, buffer1, want,
                               ref sides[1].Eof, programName, file[1]);
                if (read1 < 0)
                    return 2;

                int smaller = Math.Min(read0, read1);
                if (smaller > 0)
                {
                    long d = FirstDifference(buffer0, 0, buffer1, 0, smaller);
                    if (d < smaller)
                    {
                        if (needLines && d > 0)
                        {
                            lineNumber += CountNewlines(buffer0, 0, d);
                            atLineStart = buffer0[d - 1] == (byte)'\n';
                        }
                        if (comparison == ComparisonType.FirstDiff)
                        {
                            return ReportFirstDifference(programName, file[0], file[1],
                                compared + d + 1, lineNumber,
                                buffer0[d], buffer1[d], printBytes);
                        }
                        return 1;
                    }

                    if (needLines)
                    {
                        lineNumber += CountNewlines(buffer0, 0, smaller);
                        atLineStart = buffer0[smaller - 1] == (byte)'\n';
                    }
                    compared += smaller;
                }

                if (read0 != read1)
                {
                    if (comparison != ComparisonType.Status)
                    {
                        bool eofOnSecond = read1 < read0;
                        string name = Quote.Locale(file[eofOnSecond ? 1 : 0]);
                        if (compared == 0)
                        {
                            Console.Error.Write($"cmp: EOF on {name} which is empty\n");
                        }
                        else if (!needLines)
                        {
                            Console.Error.Write(
                                $"cmp: EOF on {name} after byte {compared}\n");
                        }
                        else if (atLineStart)
                        {
                            Console.Error.Write(
                                $"cmp: EOF on {name} after byte {compared}, line {lineNumber - 1}\n");
                        }
                        else
                        {
                            Console.Error.Write(
                                $"cmp: EOF on {name} after byte {compared}, in line {lineNumber}\n");
                        }
                    }
                    return 1;
                }

                if (read0 == 0)
                    return 0;
            }

            return 0;
        }
        finally
        {
            sides[0].Dispose();
            sides[1].Dispose();
        }
    }

    private static int ReadFull(Stream stream, byte[] buffer, int want,
                                ref bool eof, string programName, string path)
    {
        int offset = 0;
        while (offset < want)
        {
            int n;
            try
            {
                n = stream.Read(buffer, offset, want - offset);
            }
            catch (IOException)
            {
                Console.Error.Write($"{programName}: {Quote.Shell(path)}: " +
                                    "Input/output error\n");
                return -1;
            }
            if (n <= 0)
            {
                eof = true;
                break;
            }
            offset += n;
        }
        return offset;
    }

    private static int ReportFirstDifference(string programName, string file0, string file1,
                                             long byteNumber, long lineNumber,
                                             byte c0, byte c1, bool printBytes)
    {
        if (!printBytes)
        {
            string unit = Unicode.HardMessagesLocale ? "byte" : "char";
            Console.Out.Write($"{file0} {file1} differ: {unit} " +
                              $"{byteNumber}, line {lineNumber}\n");
        }
        else
        {
            Console.Out.Write($"{file0} {file1} differ: byte {byteNumber}, line {lineNumber} is " +
                              $"{Oct(c0)} {Sprintc(c0)} {Oct(c1)} {Sprintc(c1)}\n");
        }
        return 1;
    }

    private static int OffsetWidth(long bytes, long skip0, bool regular0, long len0,
                                   long skip1, bool regular1, long len1)
    {
        long max = bytes;
        // cmp.c only considers regular files whose lseek succeeded.
        if (regular0 && 0 <= skip0)
            max = Math.Min(max, Math.Max(0, len0 - skip0));
        if (regular1 && 0 <= skip1)
            max = Math.Min(max, Math.Max(0, len1 - skip1));
        int width = 1;
        while ((max /= 10) != 0) width++;
        return width;
    }

    private static bool SameFile(string a, string b)
    {
        try
        {
            // Path.GetFullPath keeps a trailing separator, but "d" and "d/"
            // name the same file.
            string fa = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar,
                                                    Path.AltDirectorySeparatorChar);
            string fb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar,
                                                    Path.AltDirectorySeparatorChar);
            return string.Equals(fa, fb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string FileErrorMessage(string path, Exception ex)
    {
        if (ex is UnauthorizedAccessException)
            return "Permission denied";
        if (Path.EndsInDirectorySeparator(path))
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar,
                                          Path.AltDirectorySeparatorChar);
            if (trimmed.Length != 0 && File.Exists(trimmed))
                return "Not a directory";
        }
        return "No such file or directory";
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static string Oct(byte c) => Convert.ToString(c, 8).PadLeft(3);

    private static string Sprintc(byte c)
    {        var sb = new StringBuilder(4);
        if (c < 0x20 || c == 0x7f || c >= 0x80)
        {
            if (c >= 128)
            {
                sb.Append("M-");
                c -= 128;
            }
            if (c < 32)
            {
                sb.Append('^');
                c += 64;
            }
            else if (c == 127)
            {
                sb.Append('^');
                c = (byte)'?';
            }
        }
        sb.Append((char)c);
        return sb.ToString();
    }

    private static long ParseLimit(string text)
    {
        int pos = 0;
        long value = ParseNumber(text, ref pos, out bool _,
                                 out bool invalidSuffix, out bool invalid);
        if (invalid || invalidSuffix || pos != text.Length || value < 0)
            throw new UsageException($"invalid --bytes value {Quote.Locale(text)}");
        return value;
    }

    /// <summary>Port of cmp.c specify_ignore_initial.</summary>
    private static void SpecifyIgnoreInitial(long[] ignoreInitial, int f, string text,
                                             ref int pos, char delimiter)
    {
        int start = pos;
        long value = ParseNumber(text, ref pos, out bool overflow,
                                 out bool invalidSuffix, out bool invalid);
        bool atDelimiter = !invalid && invalidSuffix && delimiter != '\0'
                           && pos < text.Length && text[pos] == delimiter;
        bool valid = !invalid && (!invalidSuffix || atDelimiter);
        if (!valid || value < 0)
            throw new UsageException(
                $"invalid --ignore-initial value {Quote.Locale(text[start..])}");
        if (0 <= ignoreInitial[f] && ignoreInitial[f] < value)
            ignoreInitial[f] = overflow ? -1 : value;
    }

    /// <summary>
    /// True when standard input can be repositioned like a regular file.
    /// cmp.c distinguishes a seekable stdin (lseek succeeds, so an overflowed
    /// skip means end of file) from a pipe (EOVERFLOW). .NET only exposes
    /// seekability when the runtime hands back a FileStream; otherwise treat
    /// stdin as a pipe.
    /// </summary>
    private static bool StandardInputIsSeekable(Stream stdin)
        => stdin is FileStream file && file.CanSeek;

    private static bool IsSuffixLetter(char c) =>
        c is 'k' or 'K' or 'M' or 'G' or 'T' or 'P' or 'E' or 'Z' or 'Y';

    /// <summary>C-locale isspace, as used by strtoimax.</summary>
    private static bool IsAsciiSpace(char c) =>
        c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    /// <summary>
    /// Port of gnulib xstrtoimax with cmp's valid_suffixes ("kKMGTPEZY0"),
    /// including base-0 numbers, suffixes, and overflow saturation.
    /// </summary>
    private static long ParseNumber(string s, ref int pos, out bool overflow,
                                    out bool invalidSuffix, out bool invalid)
    {
        overflow = false;
        invalidSuffix = false;
        invalid = false;
        int start = pos;
        int i = start;
        while (i < s.Length && IsAsciiSpace(s[i])) i++;

        bool negative = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            negative = s[i] == '-';
            i++;
        }

        int radix = 10;
        if (i < s.Length && s[i] == '0')
        {
            if (i + 2 < s.Length && (s[i + 1] == 'x' || s[i + 1] == 'X')
                && DigitValue(s[i + 2], 16) >= 0)
            {
                radix = 16;
                i += 2;
            }
            else
            {
                // Keep the leading zero for the digit loop (octal).
                radix = 8;
            }
        }

        long value = 0;
        int digits = 0;
        bool overflowed = false;
        while (i < s.Length)
        {
            int d = DigitValue(s[i], radix);
            if (d < 0) break;
            digits++;
            if (!overflowed)
            {
                if (value > (long.MaxValue - d) / radix)
                {
                    overflowed = true;
                    value = long.MaxValue;
                }
                else
                {
                    value = value * radix + d;
                }
            }
            i++;
        }

        if (digits == 0)
        {
            // xstrtoimax assumes 1 when the argument itself starts with a
            // valid suffix; otherwise there is no number at all.
            if (start < s.Length && IsSuffixLetter(s[start]))
            {
                value = 1;
                i = start;
            }
            else
            {
                invalid = true;
                pos = start;
                return 0;
            }
        }

        if (i < s.Length)
        {
            char c = s[i];
            if (!IsSuffixLetter(c))
            {
                invalidSuffix = true;
            }
            else
            {
                int xbase = 1024;
                int suffixLen = 1;
                if (i + 2 < s.Length && s[i + 1] == 'i' && s[i + 2] == 'B')
                {
                    suffixLen = 3;
                }
                else if (i + 1 < s.Length && (s[i + 1] == 'B' || s[i + 1] == 'D'))
                {
                    xbase = 1000;
                    suffixLen = 2;
                }

                int exponent = c switch
                {
                    'k' or 'K' => 1,
                    'M' => 2,
                    'G' => 3,
                    'T' => 4,
                    'P' => 5,
                    'E' => 6,
                    'Z' => 7,
                    'Y' => 8,
                    _ => 0,
                };
                for (int k = 0; k < exponent && !overflowed; k++)
                {
                    if (value != 0 && value > long.MaxValue / xbase)
                    {
                        overflowed = true;
                        value = long.MaxValue;
                    }
                    else
                    {
                        value *= xbase;
                    }
                }
                i += suffixLen;
                if (i < s.Length)
                    invalidSuffix = true;
            }
        }

        pos = i;
        overflow = overflowed;
        return negative ? -value : value;
    }

    private static int DigitValue(char c, int radix)
    {
        int d;
        if (c >= '0' && c <= '9') d = c - '0';
        else if (c >= 'a' && c <= 'f') d = c - 'a' + 10;
        else if (c >= 'A' && c <= 'F') d = c - 'A' + 10;
        else return -1;
        return d < radix ? d : -1;
    }

    private static string UsageText(string programName)
    {
        return
$@"Usage: {Quote.Shell(programName)} [OPTION]... FILE1 [FILE2 [SKIP1 [SKIP2]]]
Compare two files byte by byte.

The optional SKIP1 and SKIP2 specify the number of bytes to skip
at the beginning of each file (zero by default).

Mandatory arguments to long options are mandatory for short options too.
  -b, --print-bytes          print differing bytes
  -i, --ignore-initial=SKIP         skip first SKIP bytes of both inputs
  -i, --ignore-initial=SKIP1:SKIP2  skip first SKIP1 bytes of FILE1 and
                                      first SKIP2 bytes of FILE2
  -l, --verbose              output byte numbers and differing byte values
  -n, --bytes=LIMIT          compare at most LIMIT bytes
  -s, --quiet, --silent      suppress all normal output
      --help                 display this help and exit
  -v, --version              output version information and exit

SKIP values may be followed by the following multiplicative suffixes:
kB 1000, K 1024, MB 1,000,000, M 1,048,576,
GB 1,000,000,000, G 1,073,741,824, and so on for T, P, E, Z, Y.

If a FILE is '-' or missing, read standard input.
Exit status is 0 if inputs are the same, 1 if different, 2 if trouble.

Report bugs to: bug-diffutils@gnu.org
GNU diffutils home page: <https://www.gnu.org/software/diffutils/>
General help using GNU software: <https://www.gnu.org/gethelp/>
";
    }
}
