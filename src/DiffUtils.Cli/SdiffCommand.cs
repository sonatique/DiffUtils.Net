using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DiffUtils.Cli;

/// <summary>Port of GNU sdiff 3.12.</summary>
public static class SdiffCommand
{
    private const string VersionText =
        "sdiff (GNU diffutils) 3.12\n" +
        "Copyright (C) 2025 Free Software Foundation, Inc.\n" +
        "License GPLv3+: GNU GPL version 3 or later <https://gnu.org/licenses/gpl.html>.\n" +
        "This is free software: you are free to change and redistribute it.\n" +
        "There is NO WARRANTY, to the extent permitted by law.\n" +
        "\n" +
        "Written by Thomas Lord.\n";

    private const string ShortSpec = "abBdEHiI:lo:stvw:WZ";

    private static readonly LongOption[] LongOptions =
    {
        new("diff-program", ArgKind.Required, "diff-program"),
        new("expand-tabs", ArgKind.None, "t"),
        new("help", ArgKind.None, "help"),
        new("ignore-all-space", ArgKind.None, "W"),
        new("ignore-blank-lines", ArgKind.None, "B"),
        new("ignore-case", ArgKind.None, "i"),
        new("ignore-matching-lines", ArgKind.Required, "I"),
        new("ignore-space-change", ArgKind.None, "b"),
        new("ignore-tab-expansion", ArgKind.None, "E"),
        new("ignore-trailing-space", ArgKind.None, "Z"),
        new("left-column", ArgKind.None, "l"),
        new("minimal", ArgKind.None, "d"),
        new("output", ArgKind.Required, "o"),
        new("speed-large-files", ArgKind.None, "H"),
        new("strip-trailing-cr", ArgKind.None, "strip-trailing-cr"),
        new("suppress-common-lines", ArgKind.None, "s"),
        new("tabsize", ArgKind.Required, "tabsize"),
        new("text", ArgKind.None, "a"),
        new("version", ArgKind.None, "v"),
        new("width", ArgKind.Required, "w"),
    };

    public static int Run(string programName, string[] args)
        => Run(programName, args, null, null);

    public static int Run(string programName, string[] args, Stream? stdout, Stream? stderr)
    {
        Stream outStream = stdout ?? StandardOutput.Open();
        Stream errStream = stderr ?? Console.OpenStandardError();
        var outw = new Output(outStream);
        var errw = new Output(errStream);

        string diffProgram = "diff";
        string? output = null;
        bool suppressCommonLines = false;
        var diffArgs = new List<string>();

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
            string id = item.Id;
            string? value = item.Value;

            switch (id)
            {
                case "a": diffArgs.Add("-a"); break;
                case "b": diffArgs.Add("-b"); break;
                case "B": diffArgs.Add("-B"); break;
                case "d": diffArgs.Add("-d"); break;
                case "E": diffArgs.Add("-E"); break;
                case "H": diffArgs.Add("-H"); break;
                case "i": diffArgs.Add("-i"); break;
                case "I":
                    diffArgs.Add("-I");
                    diffArgs.Add(value!);
                    break;
                case "l": diffArgs.Add("--left-column"); break;
                case "o": output = value; break;
                case "s": suppressCommonLines = true; break;
                case "t": diffArgs.Add("-t"); break;
                case "v":
                    outw.Text(VersionText);
                    outw.Flush();
                    return 0;
                case "w":
                    diffArgs.Add("-W");
                    diffArgs.Add(value!);
                    break;
                case "W": diffArgs.Add("-w"); break;
                case "Z": diffArgs.Add("-Z"); break;
                case "diff-program": diffProgram = value ?? "diff"; break;
                case "help":
                    outw.Text(UsageText(programName));
                    outw.Flush();
                    return 0;
                case "strip-trailing-cr": diffArgs.Add("--strip-trailing-cr"); break;
                case "tabsize":
                    diffArgs.Add("--tabsize");
                    diffArgs.Add(value!);
                    break;
                default:
                    throw new UsageException(null);
            }
        }

        var operands = parsed.Operands;
        if (operands.Count != 2)
        {
            if (operands.Count < 2)
            {
                string last = operands.Count != 0
                    ? operands[^1]
                    : args.Length != 0 ? args[^1] : programName;
                throw new UsageException($"missing operand after {Quote.Locale(last)}");
            }

            throw new UsageException($"extra operand {Quote.Locale(operands[2])}");
        }

        string diffName = DiffProgramName(diffProgram);

        if (output == null)
        {
            // Easy case: diff does everything for us.
            if (suppressCommonLines)
                diffArgs.Add("--suppress-common-lines");
            diffArgs.Add("-y");
            diffArgs.Add("--");
            diffArgs.Add(operands[0]);
            diffArgs.Add(operands[1]);

            return RunDiff(diffName, diffArgs, outStream, errStream);
        }

        return RunMerge(programName, diffName, diffArgs, output,
                        operands[0], operands[1], suppressCommonLines,
                        outw, errw, outStream);
    }

    private static int RunDiff(string diffName, List<string> diffArgs,
                               Stream stdout, Stream stderr)
    {
        try
        {
            return DiffCommand.Run(diffName, diffArgs.ToArray(), stdout, stderr);
        }
        catch (UsageException ex)
        {
            var err = new Output(stderr);
            if (!string.IsNullOrEmpty(ex.Message))
                err.Text($"{diffName}: {ex.Message}\n");
            err.Text($"{diffName}: Try '{diffName} --help' for more information.\n");
            err.Flush();
            return 2;
        }
        catch (FatalException ex)
        {
            var err = new Output(stderr);
            err.Text($"{diffName}: {ex.Message}\n");
            err.Flush();
            return 2;
        }
    }

    private static int RunMerge(string programName, string diffName,
                                List<string> diffArgs, string output,
                                string arg0, string arg1, bool suppressCommonLines,
                                Output outw, Output errw, Stream outStream)
    {
        bool leftdir = Directory.Exists(arg0);
        bool rightdir = Directory.Exists(arg1);

        if (leftdir && rightdir)
            throw new FatalException("both files to be compared are directories");

        string lname = ExpandName(arg0, leftdir, arg1);
        string rname = ExpandName(arg1, rightdir, arg0);

        Stream? left = null, right = null, outfile = null;
        try
        {
            left = OpenRead(lname, errw);
            right = OpenRead(rname, errw);
            outfile = OpenWrite(output, errw);

            diffArgs.Add("--sdiff-merge-assist");
            diffArgs.Add("--");
            diffArgs.Add(arg0);
            diffArgs.Add(arg1);

            byte[] diffOutput;
            int status;
            using (var ms = new MemoryStream())
            {
                status = RunDiff(diffName, diffArgs, ms, errw.Stream);
                diffOutput = ms.ToArray();
            }

            if (status >= 2)
            {
                errw.Text($"subsidiary program {Quote.Locale(diffName)} failed " +
                          $"(exit status {status})\n");
                errw.Flush();
                return 2;
            }

            byte[] leftData = ReadAll(left);
            byte[] rightData = ReadAll(right);

            var state = new MergeState { SuppressCommonLines = suppressCommonLines };
            var fileOut = new Output(outfile);
            bool interactOk = Interact(diffOutput, leftData, rightData,
                                       lname, rname, state,
                                       outw, errw, fileOut);

            outw.Flush();
            errw.Flush();
            fileOut.Flush();
            outfile.Flush();

            if (!interactOk)
                return 2;

            return status;
        }
        finally
        {
            left?.Dispose();
            right?.Dispose();
            outfile?.Dispose();
        }
    }

    private static string ExpandName(string name, bool isDir, string otherName)
    {
        if (name == "-")
            throw new FatalException("cannot interactively merge standard input");
        if (!isDir)
            return name;

        // Yield NAME/BASE, where BASE is OTHER_NAME's basename.
        string baseName = LastComponent(otherName);
        bool insertSlash = LastComponent(name).Length != 0
            && name.Length != 0 && name[^1] != '/';
        return name + (insertSlash ? "/" : "") + BaseLength(baseName);
    }

    private static string LastComponent(string path)
    {
        int i = path.Length;
        while (0 < i && !(path[i - 1] == '/' || path[i - 1] == '\\'))
            i--;
        return path[i..];
    }

    private static string BaseLength(string name)
    {
        int i = name.Length;
        while (0 < i && (name[i - 1] == '/' || name[i - 1] == '\\'))
            i--;
        return name[..i];
    }

    private static string DiffProgramName(string program)
    {
        string name;
        try { name = Path.GetFileNameWithoutExtension(program); }
        catch { name = program; }
        return string.IsNullOrEmpty(name) ? "diff" : name;
    }

    private static Stream OpenRead(string name, Output errw)
    {
        try
        {
            return new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            throw new FatalException(
                $"{Quote.Shell(name)}: {SystemErrorText(ex, name)}");
        }
    }

    private static Stream OpenWrite(string name, Output errw)
    {
        try
        {
            return new FileStream(name, FileMode.Create, FileAccess.Write, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            throw new FatalException(
                $"{Quote.Shell(name)}: {SystemErrorText(ex, name)}");
        }
    }

    private static string SystemErrorText(Exception ex, string name)
    {
        if (ex is UnauthorizedAccessException)
            return "Permission denied";
        if (ex is FileNotFoundException or DirectoryNotFoundException)
            return "No such file or directory";
        if (Directory.Exists(name))
            return "Is a directory";
        return "No such file or directory";
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static bool Interact(byte[] diffOutput, byte[] leftData, byte[] rightData,
                                 string lname, string rname, MergeState state,
                                 Output stdout, Output errw, Output outfile)
    {
        var diff = new LineFilter(diffOutput);
        var left = new LineFilter(leftData);
        var right = new LineFilter(rightData);
        var stdin = new ByteInput(Console.OpenStandardInput());

        long lline = 1, rline = 1;

        for (;;)
        {
            int snarfed = diff.Snarf(out byte[] diffHelp);
            if (snarfed <= 0)
                return snarfed != 0;

            if (diffHelp.Length != 0 && diffHelp[0] == (byte)' ')
            {
                stdout.Bytes(diffHelp.AsSpan(1));
                stdout.Byte((byte)'\n');
                continue;
            }

            string lineText = Encoding.Latin1.GetString(diffHelp);

            if (!ParsePair(diffHelp, out long llen, out long rlen))
                throw new FatalException(lineText);

            long lenmax = Math.Max(llen, rlen);

            switch (diffHelp.Length != 0 ? (char)diffHelp[0] : '\0')
            {
                case 'i':
                    if (state.SuppressCommonLines)
                        diff.Skip(lenmax);
                    else
                        diff.Copy(lenmax, stdout);

                    left.Copy(llen, outfile);
                    right.Skip(rlen);
                    break;

                case 'c':
                    diff.Copy(lenmax, stdout);
                    if (!Edit(left, lname, lline, llen, right, rname, rline, rlen,
                              outfile, stdout, errw, stdin, state))
                        return false;
                    break;

                default:
                    throw new FatalException(lineText);
            }

            lline += llen;
            rline += rlen;
        }
    }

    private static bool ParsePair(byte[] text, out long first, out long second)
    {
        first = second = 0;
        int pos = 1; // GNU starts parsing at diff_help + 1.
        if (!ParseInt(text, ref pos, out first) || pos >= text.Length
            || text[pos] != (byte)',')
            return false;
        pos++;
        if (!ParseInt(text, ref pos, out second) || pos != text.Length)
            return false;
        return 0 <= first && 0 <= second;
    }

    private static bool ParseInt(byte[] text, ref int pos, out long value)
    {
        value = 0;

        while (pos < text.Length && IsCSpace(text[pos]) && text[pos] != (byte)'\n')
            pos++;

        bool negative = false;
        if (pos < text.Length && (text[pos] == (byte)'+' || text[pos] == (byte)'-'))
        {
            negative = text[pos] == (byte)'-';
            pos++;
        }

        int digits = pos;
        while (pos < text.Length && text[pos] >= (byte)'0' && text[pos] <= (byte)'9')
        {
            if (value > (long.MaxValue - (text[pos] - '0')) / 10)
                return false;
            value = value * 10 + (text[pos] - '0');
            pos++;
        }

        if (pos == digits)
            return false;

        if (negative)
            value = -value;
        return true;
    }

    private static bool IsCSpace(byte c)
        => c == (byte)' ' || c == (byte)'\t' || c == (byte)'\n'
        || c == (byte)'\v' || c == (byte)'\f' || c == (byte)'\r';

    private static bool Edit(LineFilter left, string lname, long lline, long llen,
                             LineFilter right, string rname, long rline, long rlen,
                             Output outfile, Output stdout, Output errw, ByteInput stdin,
                             MergeState state)
    {
        for (;;)
        {
            bool gotcmd = false;
            int cmd0 = 0, cmd1 = 0;

            while (!gotcmd)
            {
                stdout.Byte((byte)'%');
                stdout.Flush();

                cmd0 = stdin.SkipWhite();
                switch (cmd0)
                {
                    case '1':
                    case '2':
                    case 'l':
                    case 'r':
                    case 's':
                    case 'v':
                    case 'q':
                        if (stdin.SkipWhite() != '\n')
                        {
                            GiveHelp(errw);
                            stdin.FlushLine();
                            continue;
                        }
                        gotcmd = true;
                        break;

                    case 'e':
                        cmd1 = stdin.SkipWhite();
                        switch (cmd1)
                        {
                            case '1':
                            case '2':
                            case 'b':
                            case 'd':
                            case 'l':
                            case 'r':
                                if (stdin.SkipWhite() != '\n')
                                {
                                    GiveHelp(errw);
                                    stdin.FlushLine();
                                    continue;
                                }
                                gotcmd = true;
                                break;
                            case '\n':
                                gotcmd = true;
                                break;
                            default:
                                GiveHelp(errw);
                                stdin.FlushLine();
                                continue;
                        }
                        break;

                    case -1:
                        gotcmd = true;
                        cmd0 = 'q';
                        break;

                    default:
                        stdin.FlushLine();
                        GiveHelp(errw);
                        continue;

                    case '\n':
                        GiveHelp(errw);
                        continue;
                }
            }

            switch (cmd0)
            {
                case '1':
                case 'l':
                    left.Copy(llen, outfile);
                    right.Skip(rlen);
                    return true;

                case '2':
                case 'r':
                    right.Copy(rlen, outfile);
                    left.Skip(llen);
                    return true;

                case 's':
                    state.SuppressCommonLines = true;
                    break;

                case 'v':
                    state.SuppressCommonLines = false;
                    break;

                case 'q':
                    return false;

                case 'e':
                    EditTemporarily(left, lname, lline, llen, right, rname, rline, rlen,
                                    cmd1, outfile, errw);
                    return true;

                default:
                    GiveHelp(errw);
                    break;
            }
        }
    }

    private static void EditTemporarily(LineFilter left, string lname, long lline, long llen,
                                        LineFilter right, string rname, long rline, long rlen,
                                        int cmd1, Output outfile, Output errw)
    {
        string tmpname = TemporaryFile();
        try
        {
            using (var stream = new FileStream(tmpname, FileMode.Create,
                                               FileAccess.Write, FileShare.Read))
            {
                var tmp = new Output(stream);

                switch (cmd1)
                {
                    case 'd':
                        if (llen != 0)
                        {
                            tmp.Ascii("--- ");
                            tmp.Text(lname);
                            tmp.Ascii(" ");
                            tmp.Int(lline);
                            if (llen != 1)
                            {
                                tmp.Ascii(",");
                                tmp.Int(lline + llen - 1);
                            }
                            tmp.Byte((byte)'\n');
                        }
                        goto case '1';
                    case '1':
                    case 'b':
                    case 'l':
                        left.Copy(llen, tmp);
                        break;
                    default:
                        left.Skip(llen);
                        break;
                }

                switch (cmd1)
                {
                    case 'd':
                        if (rlen != 0)
                        {
                            tmp.Ascii("+++ ");
                            tmp.Text(rname);
                            tmp.Ascii(" ");
                            tmp.Int(rline);
                            if (rlen != 1)
                            {
                                tmp.Ascii(",");
                                tmp.Int(rline + rlen - 1);
                            }
                            tmp.Byte((byte)'\n');
                        }
                        goto case '2';
                    case '2':
                    case 'b':
                    case 'r':
                        right.Copy(rlen, tmp);
                        break;
                    default:
                        right.Skip(rlen);
                        break;
                }

                tmp.Flush();
            }

            RunEditor(tmpname);

            using (var stream = new FileStream(tmpname, FileMode.Open,
                                               FileAccess.Read, FileShare.Read))
            {
                var buffer = new byte[65536];
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) != 0)
                    outfile.Bytes(buffer.AsSpan(0, n));
            }
        }
        finally
        {
            try { File.Delete(tmpname); } catch { /* ignore */ }
        }
    }

    private static void RunEditor(string tmpname)
    {
        string editor = Environment.GetEnvironmentVariable("EDITOR") ?? "ed";
        try
        {
            var psi = new ProcessStartInfo(editor)
            {
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(tmpname);
            using var process = Process.Start(psi);
            if (process == null)
                throw new FatalException(
                    $"subsidiary program {Quote.Locale(editor)} could not be invoked");
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new FatalException(
                    $"subsidiary program {Quote.Locale(editor)} failed " +
                    $"(exit status {process.ExitCode})");
        }
        catch (Win32Exception)
        {
            throw new FatalException(
                $"subsidiary program {Quote.Locale(editor)} not found");
        }
    }

    private static string TemporaryFile()
    {
        string dir = Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath();
        const string alphabet =
            "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var random = new Random();
        for (int attempt = 0; attempt < 100; attempt++)
        {
            var sb = new StringBuilder(dir);
            if (sb.Length != 0 && sb[^1] != '/' && sb[^1] != '\\')
                sb.Append(Path.DirectorySeparatorChar);
            sb.Append("sdiff");
            for (int i = 0; i < 6; i++)
                sb.Append(alphabet[random.Next(alphabet.Length)]);

            string name = sb.ToString();
            try
            {
                using var stream = new FileStream(name, FileMode.CreateNew,
                                                  FileAccess.Write, FileShare.None);
                return name;
            }
            catch (IOException)
            {
                // Retry with another name.
            }
        }

        throw new FatalException("mkstemp");
    }

    private static void GiveHelp(Output errw)
    {
        errw.Text(
            "ed:\tEdit then use both versions, each decorated with a header.\n" +
            "eb:\tEdit then use both versions.\n" +
            "el or e1:\tEdit then use the left version.\n" +
            "er or e2:\tEdit then use the right version.\n" +
            "e:\tDiscard both versions then edit a new one.\n" +
            "l or 1:\tUse the left version.\n" +
            "r or 2:\tUse the right version.\n" +
            "s:\tSilently include common lines.\n" +
            "v:\tVerbosely include common lines.\n" +
            "q:\tQuit.\n");
        errw.Flush();
    }

    private sealed class MergeState
    {
        // The 's' and 'v' edit commands change whether subsequent common
        // lines are displayed.  GNU keeps this in a global variable.
        public bool SuppressCommonLines;
    }

    private sealed class LineFilter
    {
        private readonly byte[] _data;
        private int _pos;

        public LineFilter(byte[] data) => _data = data;

        public int Snarf(out byte[] line)
        {
            if (_pos >= _data.Length)
            {
                line = Array.Empty<byte>();
                return -1;
            }

            int next = Array.IndexOf(_data, (byte)'\n', _pos);
            if (next < 0)
            {
                int remaining = _data.Length - _pos;
                _pos = _data.Length;
                line = Array.Empty<byte>();
                return remaining != 0 ? 0 : -1;
            }

            line = _data[_pos..next];
            _pos = next + 1;

            // GNU's diff_help buffer can hold at most 255 bytes.
            return line.Length < 256 ? 1 : 0;
        }

        public void Copy(long lines, Output output)
        {
            while (lines > 0)
            {
                int next = Array.IndexOf(_data, (byte)'\n', _pos);
                if (next < 0)
                {
                    output.Bytes(_data.AsSpan(_pos));
                    _pos = _data.Length;
                    return;
                }

                output.Bytes(_data.AsSpan(_pos, next - _pos + 1));
                _pos = next + 1;
                lines--;
            }
        }

        public void Skip(long lines)
        {
            while (lines > 0)
            {
                int next = Array.IndexOf(_data, (byte)'\n', _pos);
                if (next < 0)
                {
                    _pos = _data.Length;
                    return;
                }

                _pos = next + 1;
                lines--;
            }
        }
    }

    private sealed class ByteInput
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[65536];
        private int _pos, _len;

        public ByteInput(Stream stream) => _stream = stream;

        private int ReadByte()
        {
            if (_pos == _len)
            {
                _len = _stream.Read(_buffer, 0, _buffer.Length);
                _pos = 0;
                if (_len == 0)
                    return -1;
            }

            return _buffer[_pos++];
        }

        public int SkipWhite()
        {
            for (;;)
            {
                int c = ReadByte();
                if (c == -1 || (!IsCSpace((byte)c) || c == '\n'))
                    return c;
            }
        }

        public void FlushLine()
        {
            int c;
            while ((c = ReadByte()) != '\n' && c != -1)
                continue;
        }
    }

    private static string UsageText(string programName)
    {
        return
$@"Usage: {Quote.Shell(programName)} [OPTION]... FILE1 FILE2
Side-by-side merge of differences between FILE1 and FILE2.

Mandatory arguments to long options are mandatory for short options too.
  -o, --output=FILE            operate interactively, sending output to FILE

  -i, --ignore-case            consider upper- and lower-case to be the same
  -E, --ignore-tab-expansion   ignore changes due to tab expansion
  -Z, --ignore-trailing-space  ignore white space at line end
  -b, --ignore-space-change    ignore changes in the amount of white space
  -W, --ignore-all-space       ignore all white space
  -B, --ignore-blank-lines     ignore changes whose lines are all blank
  -I, --ignore-matching-lines=RE  ignore changes all whose lines match RE
      --strip-trailing-cr      strip trailing carriage return on input
  -a, --text                   treat all files as text

  -w, --width=NUM              output at most NUM (default 130) print columns
  -l, --left-column            output only the left column of common lines
  -s, --suppress-common-lines  do not output common lines

  -t, --expand-tabs            expand tabs to spaces in output
      --tabsize=NUM            tab stops at every NUM (default 8) print columns

  -d, --minimal                try hard to find a smaller set of changes
  -H, --speed-large-files      assume large files, many scattered small changes
      --diff-program=PROGRAM   use PROGRAM to compare files

      --help                   display this help and exit
  -v, --version                output version information and exit

If a FILE is '-', read standard input.
Exit status is 0 if inputs are the same, 1 if different, 2 if trouble.

Report bugs to: bug-diffutils@gnu.org
GNU diffutils home page: <https://www.gnu.org/software/diffutils/>
General help using GNU software: <https://www.gnu.org/gethelp/>
".ReplaceLineEndings("\n");
    }
}
