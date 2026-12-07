using System.Diagnostics;
using System.Text;

namespace DiffUtils.Conformance;

/// <summary>
/// Compares this port's stdout, stderr and exit status against a local GNU
/// diffutils 3.12 build over a fixed corpus plus deterministic random files.
/// </summary>
public static class Program
{
    private static string _oracleDir = "";
    private static string _ours = "";
    private static int _passed, _failed, _skipped;

    // Inputs get one whole-second modification time, because the port reads
    // times at 100 ns precision and -u/-c headers would otherwise differ on
    // file systems with nanosecond times.
    private static readonly DateTime InputTime = new(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private sealed record TestSpec(
        string Name,
        string Program,
        string[] Args,
        byte[]? Stdin = null,
        bool UsesOutputFile = false,
        string? SkipReason = null,
        string? Locale = null);

    public static int Main(string[] args)
    {
        _oracleDir = Environment.GetEnvironmentVariable("DIFFUTILS_ORACLE")
            ?? @"C:\Program Files\Git\usr\bin";
        _ours = Environment.GetEnvironmentVariable("DIFFUTILS_OURS")
            ?? FindOurs();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--oracle" when i + 1 < args.Length:
                    _oracleDir = args[++i];
                    break;
                case "--ours" when i + 1 < args.Length:
                    _ours = args[++i];
                    break;
                case "--help":
                    Console.WriteLine(
                        "Usage: DiffUtils.Conformance [--oracle DIR] [--ours EXE]\n" +
                        "Compares diff, cmp, diff3 and sdiff against GNU diffutils 3.12.");
                    return 0;
                default:
                    Console.Error.WriteLine($"unknown argument: {args[i]}");
                    return 2;
            }
        }

        if (!Directory.Exists(_oracleDir))
        {
            Console.Error.WriteLine($"oracle directory not found: {_oracleDir}");
            return 2;
        }

        if (!File.Exists(_ours))
        {
            Console.Error.WriteLine($"our executable not found: {_ours}");
            return 2;
        }

        string root = Directory.CreateTempSubdirectory("diffutils-conformance-").FullName;
        try
        {
            WriteCorpus(root);
            foreach (TestSpec spec in BuildCases(root))
                RunCase(root, spec);
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(Path.Combine(root, "lockdir1", "locked"),
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }

        Console.WriteLine($"{_passed} passed, {_failed} failed, {_skipped} skipped");
        if (_passed + _failed == 0)
        {
            Console.Error.WriteLine("no case ran: check the oracle directory");
            return 1;
        }
        return _failed == 0 ? 0 : 1;
    }

    private static string FindOurs()
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Name
                        is { Length: > 0 } name ? name : "Release";

        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            foreach (string candidateConfig in new[] { config, "Release", "Debug" })
            {
                foreach (string tfm in new[] { "net10.0", "net9.0", "net8.0" })
                {
                    string candidate = Path.Combine(
                        dir, "src", "DiffUtils.Cli", "bin", candidateConfig, tfm,
                        Exe("diffutils"));
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }

        return Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "DiffUtils.Cli", "bin", config, "net10.0", Exe("diffutils"));
    }

    private static string Exe(string name)
        => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static string? FindProgram(string name)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        IEnumerable<string> dirs = new[] { _oracleDir }
            .Concat(path?.Split(Path.PathSeparator) ?? Array.Empty<string>());
        foreach (string dir in dirs)
        {
            if (dir.Length == 0)
                continue;
            string candidate = Path.Combine(dir, Exe(name));
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static void StampInputs(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true };
        foreach (string path in Directory.EnumerateFiles(root, "*", options))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) != InputTime)
                    File.SetLastWriteTimeUtc(path, InputTime);
            }
            catch (IOException)
            {
                // Dangling links have no time to set.
            }
        }
    }

    private static void WriteCorpus(string root)
    {
        File.WriteAllText(Path.Combine(root, "same1.txt"), "one\ntwo\nthree\n");
        File.WriteAllText(Path.Combine(root, "same2.txt"), "one\ntwo\nthree\n");
        File.WriteAllText(Path.Combine(root, "a.txt"), "one\ntwo\nthree\nfour\n");
        File.WriteAllText(Path.Combine(root, "b.txt"), "one\nTWO\nthree\nfive\nsix\n");
        File.WriteAllText(Path.Combine(root, "empty.txt"), "");
        File.WriteAllText(Path.Combine(root, "left.txt"), "alpha\nbeta\n");
        File.WriteAllText(Path.Combine(root, "right.txt"), "gamma\ndelta\nepsilon\n");

        WriteBytes(root, "nonl1.txt", "one\ntwo");
        WriteBytes(root, "nonl2.txt", "one\nTWO");
        WriteBytes(root, "crlf1.txt", "one\r\ntwo\r\nthree\r\n");
        WriteBytes(root, "crlf2.txt", "one\r\nTWO\r\nthree\r\n");
        WriteBytes(root, "tabs1.txt", "\talpha\tbeta\nx\ty\n");
        WriteBytes(root, "tabs2.txt", " \talpha\tbeta\nx        y\n");
        WriteBytes(root, "binary1.bin", new byte[] { 0, 1, 2, 3, 255, 254, 10 });
        WriteBytes(root, "binary2.bin", new byte[] { 0, 1, 9, 3, 255, 253, 10 });

        WriteBytes(root, "etest-a.txt", "void\nbar");
        WriteBytes(root, "etest-b.txt", "\nvoid");
        WriteBytes(root, "hi1.txt",
            "+\xca\x9b\xcbZ\x04\x9f\r\x9d\x1a\x1a^\x89\x9f\xa6B\x0f\x1e\x91}\xde\x1b\xad\x1f@\n");
        WriteBytes(root, "hi2.txt", "\nZb\nint return\n");
        WriteBytes(root, "tabcr-a.txt", "bar\n\\\\\rc'\t\n \x07by'\n\x07\xff\"bxa\x07|\t \n}\n");
        WriteBytes(root, "tabcr-b.txt", "return\n}\n");
        WriteBytes(root, "ff-a.txt", "x\n");
        WriteBytes(root, "ff-b.txt", "a\fb\n");
        var manyA = new StringBuilder();
        var manyB = new StringBuilder();
        for (int i = 0; i < 130; i++)
        {
            manyA.Append('A').Append(i).Append('\n');
            manyB.Append('B').Append(i).Append('\n');
        }
        WriteBytes(root, "many-a.txt", manyA.ToString());
        WriteBytes(root, "many-b.txt", manyB.ToString());

        WriteBytes(root, "u1.txt", Encoding.UTF8.GetBytes(
            "Αθήνα\n漢字\ncafé\nİstanbul\n😀𐐀\n"));
        WriteBytes(root, "u2.txt", Encoding.UTF8.GetBytes(
            "ΑΘΗΝΑ\n漢字\nCAFÉ\nistanbul\n😁𐐨\n"));
        WriteBytes(root, "u-space1.txt", Encoding.UTF8.GetBytes(
            "a\u00a0b c\u2003\nx\u2028y\n"));
        WriteBytes(root, "u-space2.txt", Encoding.UTF8.GetBytes(
            "a b c\nx y\n"));
        WriteBytes(root, "u-alpha1.txt", Encoding.UTF8.GetBytes("keep\n\u0660\u0661\n\u2167\n\u0345\n"));
        WriteBytes(root, "u-alpha2.txt", Encoding.UTF8.GetBytes("keep\nx1\nx2\nx3\n"));
        WriteBytes(root, "u-punct1.txt", Encoding.UTF8.GetBytes("keep\n\ue000\u00ad\n"));
        WriteBytes(root, "u-punct2.txt", Encoding.UTF8.GetBytes("keep\n!\n"));
        WriteBytes(root, "c1-control1.txt", new byte[] { (byte)'k', (byte)'\n', 0x85, (byte)'\n' });
        WriteBytes(root, "c1-control2.txt", new byte[] { (byte)'k', (byte)'\n', 0x01, (byte)'\n' });
        WriteBytes(root, "u-invalid1.txt", new byte[] { (byte)'a', 0xff, (byte)'\n' });
        WriteBytes(root, "u-invalid2.txt", new byte[] { (byte)'a', 0xfe, (byte)'\n' });
        WriteBytes(root, "u-nul1.txt", new byte[] { (byte)'a', 0, 0xc3, 0xa9, (byte)'\n' });
        WriteBytes(root, "u-nul2.txt", new byte[] { (byte)'a', 0, 0xc3, 0xa4, (byte)'\n' });
        WriteBytes(root, "u-many-a.txt", Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Range(0, 130).Select(i => $"漢{i}\n"))));
        WriteBytes(root, "u-many-b.txt", Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Range(0, 130).Select(i => $"字{i}\n"))));

        Directory.CreateDirectory(Path.Combine(root, "udir1"));
        Directory.CreateDirectory(Path.Combine(root, "udir2"));
        foreach (string nm in new[] { "é", "漢", "\ue000", "𐐀", "z" })
        {
            WriteBytes(Path.Combine(root, "udir1"), nm, Encoding.UTF8.GetBytes("left\n"));
            WriteBytes(Path.Combine(root, "udir2"), nm, Encoding.UTF8.GetBytes("right\n"));
        }
        WriteBytes(Path.Combine(root, "udir1"), "only-é", "x\n");
        WriteBytes(Path.Combine(root, "udir1"), "only-𐐀", "x\n");

        File.WriteAllText(Path.Combine(root, "c1.txt"), "abcdef");
        File.WriteAllText(Path.Combine(root, "c2.txt"), "abXdef");
        File.WriteAllText(Path.Combine(root, "c3.txt"), "abcdef\nmore\n");

        File.WriteAllText(Path.Combine(root, "d3-base.txt"), "a\nb\nc\nd\n");
        File.WriteAllText(Path.Combine(root, "d3-left.txt"), "a\nB\nc\nd\n");
        File.WriteAllText(Path.Combine(root, "d3-right.txt"), "a\nb\nC\nd\n");
        File.WriteAllText(Path.Combine(root, "d3-conflict-left.txt"), "a\nL\nc\n");
        File.WriteAllText(Path.Combine(root, "d3-conflict-right.txt"), "a\nR\nc\n");
        WriteBytes(root, "d3-nonl-base.txt", "a\nb\nc");
        WriteBytes(root, "d3-nonl-left.txt", "a\nL\nc");
        WriteBytes(root, "d3-nonl-right.txt", "a\nR\nc");

        Directory.CreateDirectory(Path.Combine(root, "dir1"));
        Directory.CreateDirectory(Path.Combine(root, "dir2"));
        File.WriteAllText(Path.Combine(root, "dir1", "common.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(root, "dir2", "common.txt"), "one\nTWO\n");
        File.WriteAllText(Path.Combine(root, "dir1", "only1.txt"), "left only\n");
        File.WriteAllText(Path.Combine(root, "dir2", "only2.txt"), "right only\n");
        File.WriteAllText(Path.Combine(root, "dir1", "skip.tmp"), "same\n");
        File.WriteAllText(Path.Combine(root, "dir2", "skip.tmp"), "same\n");
        File.WriteAllText(Path.Combine(root, "dir1", "CASE.txt"), "one\n");
        File.WriteAllText(Path.Combine(root, "dir2", "case.txt"), "two\n");
        Directory.CreateDirectory(Path.Combine(root, "dir1", "mixed"));
        File.WriteAllText(Path.Combine(root, "dir1", "mixed", "inside.txt"), "inside\n");
        File.WriteAllText(Path.Combine(root, "dir2", "mixed"), "a plain file\n");

        foreach (string side in new[] { "lockdir1", "lockdir2" })
        {
            Directory.CreateDirectory(Path.Combine(root, side, "locked"));
            File.WriteAllText(Path.Combine(root, side, "locked", "x.txt"), side + "\n");
            File.WriteAllText(Path.Combine(root, side, "f.txt"), side + "\n");
        }
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(Path.Combine(root, "lockdir1", "locked"), UnixFileMode.None);
    }

    private static void WriteBytes(string root, string name, string text)
        => File.WriteAllBytes(Path.Combine(root, name), Encoding.Latin1.GetBytes(text));

    private static void WriteBytes(string root, string name, byte[] bytes)
        => File.WriteAllBytes(Path.Combine(root, name), bytes);

    private static IEnumerable<TestSpec> BuildCases(string root)
    {
        string a = Path.Combine(root, "a.txt");
        string b = Path.Combine(root, "b.txt");
        string same1 = Path.Combine(root, "same1.txt");
        string same2 = Path.Combine(root, "same2.txt");
        string empty = Path.Combine(root, "empty.txt");
        string left = Path.Combine(root, "left.txt");
        string right = Path.Combine(root, "right.txt");
        string nonl1 = Path.Combine(root, "nonl1.txt");
        string nonl2 = Path.Combine(root, "nonl2.txt");
        string crlf1 = Path.Combine(root, "crlf1.txt");
        string crlf2 = Path.Combine(root, "crlf2.txt");
        string tabs1 = Path.Combine(root, "tabs1.txt");
        string tabs2 = Path.Combine(root, "tabs2.txt");
        string bin1 = Path.Combine(root, "binary1.bin");
        string bin2 = Path.Combine(root, "binary2.bin");
        string etestA = Path.Combine(root, "etest-a.txt");
        string etestB = Path.Combine(root, "etest-b.txt");
        string hi1 = Path.Combine(root, "hi1.txt");
        string hi2 = Path.Combine(root, "hi2.txt");
        string tabcrA = Path.Combine(root, "tabcr-a.txt");
        string tabcrB = Path.Combine(root, "tabcr-b.txt");
        string ffA = Path.Combine(root, "ff-a.txt");
        string ffB = Path.Combine(root, "ff-b.txt");
        string manyA = Path.Combine(root, "many-a.txt");
        string manyB = Path.Combine(root, "many-b.txt");
        string u1 = Path.Combine(root, "u1.txt");
        string u2 = Path.Combine(root, "u2.txt");
        string uSpace1 = Path.Combine(root, "u-space1.txt");
        string uSpace2 = Path.Combine(root, "u-space2.txt");
        string uInvalid1 = Path.Combine(root, "u-invalid1.txt");
        string uInvalid2 = Path.Combine(root, "u-invalid2.txt");
        string uNul1 = Path.Combine(root, "u-nul1.txt");
        string uNul2 = Path.Combine(root, "u-nul2.txt");
        string uManyA = Path.Combine(root, "u-many-a.txt");
        string uManyB = Path.Combine(root, "u-many-b.txt");
        string uDir1 = Path.Combine(root, "udir1");
        string uDir2 = Path.Combine(root, "udir2");
        string? noPr = FindProgram("pr") != null ? null : "pr not found";
        const string Utf8 = "C.UTF-8";
        string c1 = Path.Combine(root, "c1.txt");
        string c2 = Path.Combine(root, "c2.txt");
        string c3 = Path.Combine(root, "c3.txt");
        string d3Base = Path.Combine(root, "d3-base.txt");
        string d3Left = Path.Combine(root, "d3-left.txt");
        string d3Right = Path.Combine(root, "d3-right.txt");
        string d3ConflictLeft = Path.Combine(root, "d3-conflict-left.txt");
        string d3ConflictRight = Path.Combine(root, "d3-conflict-right.txt");
        string d3NonlBase = Path.Combine(root, "d3-nonl-base.txt");
        string d3NonlLeft = Path.Combine(root, "d3-nonl-left.txt");
        string d3NonlRight = Path.Combine(root, "d3-nonl-right.txt");
        string dir1 = Path.Combine(root, "dir1");
        string dir2 = Path.Combine(root, "dir2");

        // --- diff: ordinary files -------------------------------------
        yield return new("diff identical", "diff", new[] { same1, same2 });
        yield return new("diff basic", "diff", new[] { a, b });
        yield return new("diff basic reverse", "diff", new[] { b, a });
        yield return new("diff empty left", "diff", new[] { empty, a });
        yield return new("diff empty right", "diff", new[] { a, empty });
        yield return new("diff both empty", "diff", new[] { empty, empty });
        yield return new("diff nonl both", "diff", new[] { nonl1, nonl2 });
        yield return new("diff nonl left", "diff", new[] { nonl1, a });
        yield return new("diff nonl right", "diff", new[] { a, nonl1 });
        yield return new("diff crlf", "diff", new[] { crlf1, crlf2 });
        yield return new("diff tabs", "diff", new[] { tabs1, tabs2 });
        yield return new("diff binary", "diff", new[] { bin1, bin2 });

        string[][] styles =
        {
            Array.Empty<string>(),
            new[] { "-u" },
            new[] { "-c" },
            new[] { "-e" },
            new[] { "-n" },
            new[] { "-y" },
            new[] { "-q" },
            new[] { "-s" },
            new[] { "--normal" },
            new[] { "-U", "0" },
            new[] { "-U", "1" },
            new[] { "-C", "0" },
            new[] { "-C", "2" },
            new[] { "-u", "-p" },
            new[] { "-c", "-p" },
            new[] { "-T", "-u" },
            new[] { "-t", "-y" },
            new[] { "--tabsize=3", "-y" },
            new[] { "-W", "20", "-y" },
            new[] { "-W", "41", "-y" },
            new[] { "-W", "60", "-y" },
            new[] { "-W", "20", "-y", "--left-column" },
            new[] { "-W", "20", "-y", "--suppress-common-lines" },
            new[] { "-D", "NAME" },
            new[] { "-a" },
        };

        foreach (string[] style in styles)
        {
            string suffix = style.Length == 0 ? "default" : string.Join(" ", style);
            yield return new($"diff style {suffix}", "diff", Append(style, a, b));
            yield return new($"diff style {suffix} nonl", "diff", Append(style, nonl1, nonl2));
            yield return new($"diff style {suffix} empty", "diff", Append(style, empty, left));
        }

        string[][] filters =
        {
            new[] { "-i" },
            new[] { "-w" },
            new[] { "-b" },
            new[] { "-B" },
            new[] { "-Z" },
            new[] { "-E" },
            new[] { "--strip-trailing-cr" },
            new[] { "-I", "two" },
            new[] { "-i", "-w" },
        };

        foreach (string[] filter in filters)
        {
            string suffix = string.Join(" ", filter);
            yield return new($"diff filter {suffix}", "diff", Append(filter, tabs1, tabs2));
            yield return new($"diff filter {suffix} crlf", "diff", Append(filter, crlf1, crlf2));
        }

        yield return new("diff labels", "diff",
            new[] { "-u", "-L", "LEFT LABEL", "-L", "RIGHT LABEL", a, b });
        yield return new("diff labels context", "diff",
            new[] { "-c", "-L", "LEFT", "-L", "RIGHT", a, b });

        // Regression: an incomplete last line never matches a complete one
        // unless trailing space is ignored, including with -E.
        yield return new("diff -E incomplete", "diff", new[] { "-E", etestA, etestB });
        yield return new("diff -Z incomplete", "diff", new[] { "-Z", etestA, etestB });
        yield return new("diff -E incomplete full", "diff", new[] { "-E", etestA, hi2 });

        // Regression: display widths in -y and tab expansion in -t.
        foreach (string[] opts in new[]
                 {
                     new[] { "-y" }, new[] { "-y", "-W", "20" },
                     new[] { "-y", "-W", "41" }, new[] { "-y", "-W", "30", "-t" },
                 })
        {
            yield return new($"diff widths {string.Join(" ", opts)}", "diff",
                Append(opts, hi1, hi2));
        }
        yield return new("diff -t high bytes", "diff", new[] { "-t", tabcrA, tabcrB });
        yield return new("diff -t -u high bytes", "diff", new[] { "-t", "-u", tabcrA, tabcrB });
        yield return new("diff -t -c high bytes", "diff", new[] { "-t", "-c", tabcrA, tabcrB });

        // Colors.
        foreach (string[] opts in new[]
                 {
                     new[] { "--color=always" },
                     new[] { "--color=always", "-u" },
                     new[] { "--color=always", "-c" },
                     new[] { "--color=always", "-y" },
                     new[] { "--color=always", "-u", "-p" },
                     new[] { "--color=always", "-D", "NAME" },
                     new[] { "--color=never" },
                     new[] { "--color=auto" },
                     new[] { "--color=always", "--palette=rs=0:hd=33:ad=42:de=41:ln=35" },
                     new[] { "--color=always", "--palette=bogus" },
                 })
        {
            yield return new($"diff colors {string.Join(" ", opts)}", "diff",
                Append(opts, a, b));
        }

        // -l pipes each pair's output through pr; its header carries the
        // current time, which Normalize masks.
        foreach (string[] opts in new[]
                 {
                     new[] { "-l" },
                     new[] { "-l", "-u" },
                     new[] { "-l", "-c" },
                     new[] { "-l", "-y" },
                     new[] { "-l", "-q" },
                     new[] { "-l", "-s" },
                     new[] { "-l", "-D", "NAME" },
                     new[] { "-l", "-t", "-u" },
                     new[] { "-l", "--color=always", "-u" },
                     new[] { "-l", "--color=always", "--palette=bogus" },
                 })
        {
            yield return new($"diff paginate {string.Join(" ", opts)}", "diff",
                Append(opts, a, b), SkipReason: noPr);
        }
        yield return new("diff paginate identical", "diff",
            new[] { "-l", same1, same2 }, SkipReason: noPr);
        yield return new("diff paginate nonl", "diff",
            new[] { "-l", nonl1, nonl2 }, SkipReason: noPr);
        yield return new("diff paginate binary", "diff",
            new[] { "-l", bin1, bin2 }, SkipReason: noPr);
        yield return new("diff paginate form feed", "diff",
            new[] { "-l", ffA, ffB }, SkipReason: noPr);
        yield return new("diff paginate many pages", "diff",
            new[] { "-l", manyA, manyB }, SkipReason: noPr);
        yield return new("diff paginate dirs", "diff",
            new[] { "-r", "-l", dir1, dir2 }, SkipReason: noPr);
        yield return new("diff paginate dirs new-file", "diff",
            new[] { "-r", "-l", "-N", dir1, dir2 }, SkipReason: noPr);

        // --- UTF-8 locale ---------------------------------------------
        foreach (string[] opts in new[]
                 {
                     Array.Empty<string>(),
                     new[] { "-i" },
                     new[] { "-w" },
                     new[] { "-b" },
                     new[] { "-Z" },
                     new[] { "-E" },
                     new[] { "-B" },
                     new[] { "-u" },
                     new[] { "-c" },
                     new[] { "-y" },
                     new[] { "-y", "-W", "40" },
                     new[] { "-t", "-u" },
                     new[] { "-t", "-c" },
                     new[] { "-i", "-w" },
                     new[] { "-u", "-p" },
                     new[] { "-c", "-F", "^[[:alpha:]]" },
                     new[] { "-I", "[[:alpha:]]" },
                     new[] { "-I", "." },
                     new[] { "-I", "漢" },
                     new[] { "-I", "[[:space:]]" },
                     new[] { "-I", "[[:blank:]]" },
                     new[] { "-I", "[[:digit:]]" },
                     new[] { "-I", "\\w" },
                     new[] { "-I", "\\b" },
                     new[] { "-I", "\\<" },
                     new[] { "--color=always" },
                     new[] { "-D", "M" },
                     new[] { "--strip-trailing-cr" },
                     new[] { "-q" },
                     new[] { "-s" },
                 })
        {
            yield return new($"diff utf8 {string.Join(" ", opts)}", "diff",
                Append(opts, u1, u2), Locale: Utf8);
        }
        yield return new("diff utf8 spaces", "diff",
            new[] { "-w", uSpace1, uSpace2 }, Locale: Utf8);
        yield return new("diff utf8 spaces -b", "diff",
            new[] { "-b", uSpace1, uSpace2 }, Locale: Utf8);
        yield return new("diff utf8 spaces -Z", "diff",
            new[] { "-Z", uSpace1, uSpace2 }, Locale: Utf8);
        yield return new("diff utf8 invalid", "diff",
            new[] { uInvalid1, uInvalid2 }, Locale: Utf8);
        yield return new("diff utf8 invalid -i", "diff",
            new[] { "-i", uInvalid1, uInvalid2 }, Locale: Utf8);
        yield return new("diff utf8 invalid -w", "diff",
            new[] { "-w", uInvalid1, uInvalid2 }, Locale: Utf8);
        yield return new("diff utf8 text NUL -a", "diff",
            new[] { "-a", uNul1, uNul2 }, Locale: Utf8);
        yield return new("diff utf8 text NUL -a -u", "diff",
            new[] { "-a", "-u", uNul1, uNul2 }, Locale: Utf8);
        yield return new("diff utf8 tabsize -y", "diff",
            new[] { "-y", "-W", "41", "--tabsize=4", u1, u2 }, Locale: Utf8);
        yield return new("diff utf8 many pages -y", "diff",
            new[] { "-y", "-W", "50", uManyA, uManyB }, Locale: Utf8);
        yield return new("diff utf8 paginate", "diff",
            new[] { "-l", u1, u2 }, SkipReason: noPr, Locale: Utf8);
        yield return new("diff utf8 paginate many", "diff",
            new[] { "-l", uManyA, uManyB }, SkipReason: noPr, Locale: Utf8);
        yield return new("diff utf8 paginate label", "diff",
            new[] { "-l", "-L", "héader 漢字", "-L", "z", u1, u2 },
            SkipReason: noPr, Locale: Utf8);
        yield return new("diff utf8 dirs", "diff",
            new[] { "-r", uDir1, uDir2 }, Locale: Utf8);
        yield return new("diff utf8 dirs paginate", "diff",
            new[] { "-r", "-l", uDir1, uDir2 }, SkipReason: noPr, Locale: Utf8);
        yield return new("diff utf8 quote invalid width", "diff",
            new[] { "-W", "é", u1, u2 }, Locale: Utf8);
        yield return new("diff utf8 quote extra operand", "diff",
            new[] { u1, u2, "é" }, Locale: Utf8);
        yield return new("cmp utf8", "cmp", new[] { u1, u2 }, Locale: Utf8);
        yield return new("cmp utf8 -b", "cmp", new[] { "-b", u1, u2 }, Locale: Utf8);
        yield return new("diff3 utf8 -m", "diff3", new[] { "-m", u1, u2, u1 },
            Locale: Utf8);
        yield return new("sdiff utf8", "sdiff", new[] { "-w", "40", u1, u2 },
            Locale: Utf8);
        yield return new("diff stdin left", "diff", new[] { "-", b },
            Stdin: Encoding.Latin1.GetBytes("one\ntwo\nthree\nfour\n"));
        yield return new("diff stdin right", "diff", new[] { a, "-" },
            Stdin: Encoding.Latin1.GetBytes("one\nTWO\nthree\nfive\nsix\n"));
        yield return new("diff stdin both", "diff", new[] { "-", "-" }, Stdin: new byte[] { 1, 2, 3 });
        yield return new("diff /dev/null left", "diff", new[] { "/dev/null", b });
        yield return new("diff /dev/null right", "diff", new[] { a, "/dev/null" });
        yield return new("diff -s /dev/null twice", "diff", new[] { "-s", "/dev/null", "/dev/null" });
        yield return new("diff -q /dev/null", "diff", new[] { "-q", "/dev/null", b });
        yield return new("diff /dev/stdin", "diff", new[] { "/dev/stdin", b },
            Stdin: Encoding.Latin1.GetBytes("one\ntwo\nthree\nfour\n"));

        // --- diff: diagnostics ----------------------------------------
        yield return new("diff no operands", "diff", Array.Empty<string>());
        yield return new("diff one operand", "diff", new[] { a });
        yield return new("diff extra operand", "diff", new[] { a, b, empty });
        yield return new("diff unknown option", "diff", new[] { "--nonsense", a, b });
        yield return new("diff bad context", "diff", new[] { "-U", "x", a, b });
        yield return new("diff bad width", "diff", new[] { "-W", "0", a, b });
        yield return new("diff conflicting styles", "diff", new[] { "-u", "-c", a, b });
        yield return new("diff missing file", "diff", new[] { Path.Combine(root, "missing"), b });
        yield return new("diff invalid regex bracket", "diff", new[] { "-I", "a[", a, b });
        yield return new("diff invalid regex escape", "diff", new[] { "-I", "a\\", a, b });
        yield return new("diff invalid regex range", "diff", new[] { "-I", "[z-a]", a, b });
        yield return new("diff invalid regex backref", "diff", new[] { "-I", "\\1", a, b });
        yield return new("diff invalid function regex", "diff", new[] { "-F", "a[", a, b });
        string? glibcRegex = OperatingSystem.IsWindows() ? "MSYS regex differs from glibc" : null;
        string uAlpha1 = Path.Combine(root, "u-alpha1.txt");
        string uAlpha2 = Path.Combine(root, "u-alpha2.txt");
        string uPunct1 = Path.Combine(root, "u-punct1.txt");
        string uPunct2 = Path.Combine(root, "u-punct2.txt");
        yield return new("diff utf8 -I glibc alpha", "diff",
            new[] { "-I", "[[:alpha:]]", uAlpha1, uAlpha2 }, SkipReason: glibcRegex, Locale: Utf8);
        yield return new("diff utf8 -I glibc punct", "diff",
            new[] { "-I", "^[[:punct:]]*$", uPunct1, uPunct2 }, SkipReason: glibcRegex, Locale: Utf8);
        yield return new("diff -I C locale cntrl", "diff",
            new[] { "-I", "[[:cntrl:]]", Path.Combine(root, "c1-control1.txt"),
                    Path.Combine(root, "c1-control2.txt") }, SkipReason: glibcRegex);
        foreach (string pattern in new[] { "[a", "[[:foo:]", "[a-z-0]", "[a-[:alpha:]]", "[[.ab.]]", "[[=a=]-z]" })
        {
            yield return new($"diff invalid regex {pattern}", "diff",
                new[] { "-I", pattern, a, b }, SkipReason: glibcRegex);
        }
        foreach (string pattern in new[] { "[é-ë]", "[a-é]", "[é-ë", "[[.é.]]" })
        {
            yield return new($"diff utf8 invalid regex {pattern}", "diff",
                new[] { "-I", pattern, a, b }, SkipReason: glibcRegex, Locale: Utf8);
        }
        yield return new("diff -r unreadable directory", "diff",
            new[] { "-r", Path.Combine(root, "lockdir1"), Path.Combine(root, "lockdir2") },
            SkipReason: OperatingSystem.IsWindows() ? "no Unix permissions" : null);
        yield return new("diff same path", "diff", new[] { a, a });
        yield return new("diff help", "diff", new[] { "--help" });
        yield return new("diff version", "diff", new[] { "--version" });

        // --- diff: directories ----------------------------------------
        yield return new("diff dirs", "diff", new[] { dir1, dir2 });
        yield return new("diff dirs recursive", "diff", new[] { "-r", dir1, dir2 });
        yield return new("diff dirs new-file", "diff", new[] { "-r", "-N", dir1, dir2 });
        yield return new("diff dirs exclude", "diff", new[] { "-r", "-x", "*.tmp", dir1, dir2 });
        yield return new("diff dirs -S middle", "diff",
            new[] { "-r", "-S", "only2.txt", dir1, dir2 });
        yield return new("diff dirs -S all", "diff",
            new[] { "-r", "-S", "common.txt", dir1, dir2 });
        yield return new("diff dirs -S none", "diff",
            new[] { "-r", "-S", "zzz", dir1, dir2 });
        yield return new("diff dirs ignore case", "diff",
            new[] { "-r", "--ignore-file-name-case", dir1, dir2 });
        yield return new("diff dirs -S ignore case", "diff",
            new[] { "-r", "-S", "case.txt", "--ignore-file-name-case", dir1, dir2 });
        yield return new("diff dirs new-file mixed", "diff",
            new[] { "-N", dir1, dir2 });
        yield return new("diff dirs recursive new-file mixed", "diff",
            new[] { "-r", "-N", dir1, dir2 });
        yield return new("diff dirs recursive unidirectional mixed", "diff",
            new[] { "-r", "--unidirectional-new-file", dir1, dir2 });
        yield return new("diff -N missing then dir", "diff",
            new[] { "-N", Path.Combine(root, "missing"), dir1 });
        yield return new("diff -N dir then missing", "diff",
            new[] { "-N", dir1, Path.Combine(root, "missing") });
        yield return new("diff -N two missing", "diff",
            new[] { "-N", Path.Combine(root, "m1"), Path.Combine(root, "m2") });

        // --- cmp ------------------------------------------------------
        yield return new("cmp same", "cmp", new[] { c1, c1 });
        yield return new("cmp basic", "cmp", new[] { c1, c2 });
        yield return new("cmp -b", "cmp", new[] { "-b", c1, c2 });
        yield return new("cmp -l", "cmp", new[] { "-l", c1, c2 });
        yield return new("cmp -s", "cmp", new[] { "-s", c1, c2 });
        yield return new("cmp -s same", "cmp", new[] { "-s", c1, c1 });
        yield return new("cmp -i", "cmp", new[] { "-i", "1", c1, c3 });
        yield return new("cmp -i range", "cmp", new[] { "-i", "1:2", c1, c3 });
        yield return new("cmp -n", "cmp", new[] { "-n", "3", c1, c3 });
        yield return new("cmp skip operands", "cmp", new[] { c1, c3, "1", "2" });
        yield return new("cmp stdin", "cmp", new[] { "-", c1 },
            Stdin: Encoding.Latin1.GetBytes("abcdef"));
        yield return new("cmp shorter", "cmp", new[] { c1, c3 });
        yield return new("cmp no operands", "cmp", Array.Empty<string>());
        yield return new("cmp one operand", "cmp", new[] { c1 });
        yield return new("cmp extra operand", "cmp", new[] { c1, c2, c3, "1", "2", "3" });
        yield return new("cmp missing file", "cmp", new[] { Path.Combine(root, "missing"), c1 });
        yield return new("cmp -l -s", "cmp", new[] { "-l", "-s", c1, c2 });
        yield return new("cmp help", "cmp", new[] { "--help" });
        yield return new("cmp version", "cmp", new[] { "--version" });

        // --- diff3 ----------------------------------------------------
        yield return new("diff3 normal", "diff3", new[] { d3Base, d3Left, d3Right });
        yield return new("diff3 conflict", "diff3", new[] { d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 nonl", "diff3", new[] { d3NonlBase, d3NonlLeft, d3NonlRight });
        yield return new("diff3 same", "diff3", new[] { same1, same1, same1 });
        yield return new("diff3 -m", "diff3", new[] { "-m", d3Base, d3Left, d3Right });
        yield return new("diff3 -m conflict", "diff3",
            new[] { "-m", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -m nonl", "diff3", new[] { "-m", d3NonlBase, d3NonlLeft, d3NonlRight });
        yield return new("diff3 -A", "diff3", new[] { "-A", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -E", "diff3", new[] { "-E", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -e", "diff3", new[] { "-e", d3Base, d3Left, d3Right });
        yield return new("diff3 -x", "diff3", new[] { "-x", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -X", "diff3", new[] { "-X", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -3", "diff3", new[] { "-3", d3Base, d3ConflictLeft, d3ConflictRight });
        yield return new("diff3 -i", "diff3", new[] { "-i", d3Base, d3Left, d3Right });
        yield return new("diff3 labels", "diff3",
            new[] { "-m", "-L", "BASE", "-L", "LEFT", "-L", "RIGHT", d3Base, d3Left, d3Right });
        yield return new("diff3 no operands", "diff3", Array.Empty<string>());
        yield return new("diff3 two operands", "diff3", new[] { d3Base, d3Left });
        yield return new("diff3 extra operand", "diff3", new[] { d3Base, d3Left, d3Right, same1 });
        yield return new("diff3 incompatible", "diff3", new[] { "-m", "-i", d3Base, d3Left, d3Right });
        yield return new("diff3 help", "diff3", new[] { "--help" });
        yield return new("diff3 version", "diff3", new[] { "--version" });

        // --- sdiff ----------------------------------------------------
        yield return new("sdiff basic", "sdiff", new[] { a, b });
        yield return new("sdiff width", "sdiff", new[] { "-w", "60", a, b });
        yield return new("sdiff width small", "sdiff", new[] { "-w", "40", a, b });
        yield return new("sdiff left", "sdiff", new[] { "-w", "40", "-l", a, b });
        yield return new("sdiff suppress", "sdiff", new[] { "-s", a, b });
        yield return new("sdiff same", "sdiff", new[] { a, same1 });
        yield return new("sdiff nonl", "sdiff", new[] { "-w", "40", nonl1, nonl2 });
        yield return new("sdiff tabs", "sdiff", new[] { "-t", tabs1, tabs2 });
        yield return new("sdiff flags", "sdiff", new[] { "-i", "-E", tabs1, tabs2 });
        yield return new("sdiff no operands", "sdiff", Array.Empty<string>());
        yield return new("sdiff one operand", "sdiff", new[] { a });
        yield return new("sdiff extra operand", "sdiff", new[] { a, b, same1 });
        yield return new("sdiff unknown option", "sdiff", new[] { "--nonsense", a, b });
        yield return new("sdiff bad width", "sdiff", new[] { "-w", "x", a, b });
        yield return new("sdiff both dirs", "sdiff",
            new[] { "-o", "@OUT@", dir1, dir2 }, UsesOutputFile: true);
        yield return new("sdiff stdin", "sdiff",
            new[] { "-o", "@OUT@", "-", b }, UsesOutputFile: true);
        yield return new("sdiff help", "sdiff", new[] { "--help" });
        yield return new("sdiff version", "sdiff", new[] { "--version" });

        byte[] answerLeft = Encoding.Latin1.GetBytes("l\n");
        byte[] answerRight = Encoding.Latin1.GetBytes("r\n");
        byte[] answerBoth = Encoding.Latin1.GetBytes("1\n2\n");
        byte[] answerQuit = Encoding.Latin1.GetBytes("q\n");
        byte[] answerBadThenLeft = Encoding.Latin1.GetBytes("x\nl\n");
        byte[] answerSuppress = Encoding.Latin1.GetBytes("s\nl\n");

        yield return new("sdiff merge left", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerLeft, UsesOutputFile: true);
        yield return new("sdiff merge right", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerRight, UsesOutputFile: true);
        yield return new("sdiff merge both", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerBoth, UsesOutputFile: true);
        yield return new("sdiff merge quit", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerQuit, UsesOutputFile: true);
        yield return new("sdiff merge eof", "sdiff",
            new[] { "-o", "@OUT@", a, b }, Array.Empty<byte>(), UsesOutputFile: true);
        yield return new("sdiff merge bad command", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerBadThenLeft, UsesOutputFile: true);
        yield return new("sdiff merge suppress", "sdiff",
            new[] { "-o", "@OUT@", a, b }, answerSuppress, UsesOutputFile: true);
        yield return new("sdiff merge left-column", "sdiff",
            new[] { "-o", "@OUT@", "-l", a, b }, answerLeft, UsesOutputFile: true);
        yield return new("sdiff merge same", "sdiff",
            new[] { "-o", "@OUT@", a, same1 }, Array.Empty<byte>(), UsesOutputFile: true);
        yield return new("sdiff merge nonl", "sdiff",
            new[] { "-o", "@OUT@", nonl1, nonl2 }, answerLeft, UsesOutputFile: true);

        // --- generated cases ------------------------------------------
        var random = new Random(20251204);
        string chars = "abcXYZ 0123\t";
        for (int i = 0; i < 8; i++)
        {
            string pa = Path.Combine(root, $"rnd{i}a.txt");
            string pb = Path.Combine(root, $"rnd{i}b.txt");
            string pc = Path.Combine(root, $"rnd{i}c.txt");
            File.WriteAllBytes(pa, RandomLines(random, chars));
            File.WriteAllBytes(pb, RandomLines(random, chars));
            File.WriteAllBytes(pc, RandomLines(random, chars));

            yield return new($"random diff {i}", "diff", new[] { pa, pb });
            yield return new($"random diff unified {i}", "diff", new[] { "-u", pa, pb });
            yield return new($"random diff context {i}", "diff", new[] { "-c", pa, pb });
            yield return new($"random diff side {i}", "diff", new[] { "-y", "-W", "40", pa, pb });
            yield return new($"random cmp {i}", "cmp", new[] { pa, pb });
            yield return new($"random cmp -l {i}", "cmp", new[] { "-l", pa, pb });
            yield return new($"random diff3 {i}", "diff3", new[] { pa, pb, pc });
            yield return new($"random diff3 -m {i}", "diff3", new[] { "-m", pa, pb, pc });
            yield return new($"random sdiff {i}", "sdiff", new[] { "-w", "40", pa, pb });
        }
    }

    private static string[] Append(string[] prefix, params string[] rest)
    {
        var result = new string[prefix.Length + rest.Length];
        prefix.CopyTo(result, 0);
        rest.CopyTo(result, prefix.Length);
        return result;
    }

    private static byte[] RandomLines(Random random, string chars)
    {
        int count = random.Next(0, 12);
        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            int length = random.Next(0, 10);
            for (int j = 0; j < length; j++)
                sb.Append(chars[random.Next(chars.Length)]);
            sb.Append('\n');
        }

        if (count != 0 && random.Next(4) == 0)
            sb.Length--; // missing final newline
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    private static void RunCase(string root, TestSpec spec)
    {
        if (spec.SkipReason != null)
        {
            _skipped++;
            return;
        }

        string oracleExe = Path.Combine(_oracleDir, Exe(spec.Program));
        if (!File.Exists(oracleExe))
        {
            Console.WriteLine($"SKIP {spec.Name}: oracle program not found");
            _skipped++;
            return;
        }

        string suffix = Guid.NewGuid().ToString("N");
        string gnuOut = Path.Combine(root, "out-gnu-" + suffix);
        string ourOut = Path.Combine(root, "out-our-" + suffix);

        StampInputs(root);
        string[] gnuArgs = spec.Args.Select(a => a == "@OUT@" ? gnuOut : a).ToArray();
        string[] ourArgs = spec.Args.Select(a => a == "@OUT@" ? ourOut : a).ToArray();

        var gnu = RunProcess(oracleExe, gnuArgs, spec.Stdin, spec.Locale);
        var ours = RunProcess(_ours, new[] { spec.Program }.Concat(ourArgs).ToArray(),
                              spec.Stdin, spec.Locale);

        bool ok = gnu.ExitCode == ours.ExitCode
            && Normalize(gnu.Stdout, spec.Program, spec.Args).AsSpan()
                .SequenceEqual(Normalize(ours.Stdout, spec.Program, spec.Args))
            && Normalize(gnu.Stderr, spec.Program, spec.Args).AsSpan()
                .SequenceEqual(Normalize(ours.Stderr, spec.Program, spec.Args));

        if (ok && spec.UsesOutputFile)
        {
            byte[] gnuFile = File.Exists(gnuOut) ? File.ReadAllBytes(gnuOut) : Array.Empty<byte>();
            byte[] ourFile = File.Exists(ourOut) ? File.ReadAllBytes(ourOut) : Array.Empty<byte>();
            ok = gnuFile.AsSpan().SequenceEqual(ourFile);
            if (!ok)
            {
                Console.WriteLine($"FAIL {spec.Name}: output files differ");
                Console.WriteLine($"  GNU: {Escape(gnuFile)}");
                Console.WriteLine($"  OUR: {Escape(ourFile)}");
            }
        }

        if (ok)
        {
            _passed++;
            return;
        }

        _failed++;
        Console.WriteLine($"FAIL {spec.Name}");
        if (gnu.ExitCode != ours.ExitCode)
            Console.WriteLine($"  exit: GNU={gnu.ExitCode} OURS={ours.ExitCode}");
        PrintMismatch("stdout", gnu.Stdout, ours.Stdout, spec.Program, spec.Args);
        PrintMismatch("stderr", gnu.Stderr, ours.Stderr, spec.Program, spec.Args);

        if (File.Exists(gnuOut)) File.Delete(gnuOut);
        if (File.Exists(ourOut)) File.Delete(ourOut);
    }

    private static void PrintMismatch(string stream, byte[] gnu, byte[] ours,
                                      string program, string[] args)
    {
        byte[] g = Normalize(gnu, program, args);
        byte[] o = Normalize(ours, program, args);
        if (g.AsSpan().SequenceEqual(o))
            return;

        Console.WriteLine($"  {stream} differs");
        Console.WriteLine($"    GNU: {Escape(g)}");
        Console.WriteLine($"    OUR: {Escape(o)}");
    }

    private static string Escape(byte[] data)
    {
        const int limit = 1200;
        var sb = new StringBuilder();
        for (int i = 0; i < data.Length && i < limit; i++)
        {
            byte b = data[i];
            switch (b)
            {
                case (byte)'\n': sb.Append("\\n"); break;
                case (byte)'\r': sb.Append("\\r"); break;
                case (byte)'\t': sb.Append("\\t"); break;
                case (byte)'\\': sb.Append("\\\\"); break;
                default:
                    if (32 <= b && b < 127)
                        sb.Append((char)b);
                    else
                        sb.Append($"\\x{b:x2}");
                    break;
            }
        }

        if (data.Length > limit)
            sb.Append($"... ({data.Length - limit} more bytes)");
        return sb.ToString();
    }

    private static byte[] Normalize(byte[] data, string program, string[] args)
    {
        string text = Encoding.Latin1.GetString(data);
        text = text.Replace(Path.Combine(_oracleDir, Exe(program)), program, StringComparison.Ordinal);
        text = text.Replace("/usr/bin/" + program, program, StringComparison.Ordinal);
        text = text.Replace(program + ".exe", program, StringComparison.Ordinal);
        text = text.Replace("diffutils.exe", "diffutils", StringComparison.Ordinal);
        if (args.Contains("-l") || args.Contains("--paginate"))
            text = NormalizePrDates(text);
        return Encoding.Latin1.GetBytes(text);
    }

    /// <summary>
    /// pr puts the current date at the start of each page header, so -l
    /// output can differ if the two runs straddle a minute boundary.
    /// </summary>
    private static string NormalizePrDates(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool lineStart = true;
        for (int i = 0; i < text.Length;)
        {
            if (lineStart && IsPrDate(text, i))
            {
                sb.Append("<PRDATE>");
                i += 16;
                lineStart = false;
                continue;
            }
            char c = text[i++];
            sb.Append(c);
            lineStart = c == '\n';
        }
        return sb.ToString();
    }

    private static bool IsPrDate(string s, int i)
    {
        if (i + 16 > s.Length)
            return false;
        for (int k = 0; k < 16; k++)
        {
            char c = s[i + k];
            if (k is 4 or 7)
            {
                if (c != '-') return false;
            }
            else if (k == 10)
            {
                if (c != ' ') return false;
            }
            else if (k == 13)
            {
                if (c != ':') return false;
            }
            else if (c < '0' || c > '9')
            {
                return false;
            }
        }
        return true;
    }

    private sealed record ProcessResult(int ExitCode, byte[] Stdout, byte[] Stderr);

    private static ProcessResult RunProcess(string exe, string[] args, byte[]? stdin,
                                            string? locale = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in args)
            psi.ArgumentList.Add(arg);

        psi.Environment["LC_ALL"] = locale ?? "C";
        psi.Environment["LANG"] = locale ?? "C";
        psi.Environment["TZ"] = "UTC";
        psi.Environment["PATH"] = _oracleDir + Path.PathSeparator
                                  + Environment.GetEnvironmentVariable("PATH");

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"could not start {exe}");

        var outBuffer = new MemoryStream();
        var errBuffer = new MemoryStream();
        Task outTask = process.StandardOutput.BaseStream.CopyToAsync(outBuffer);
        Task errTask = process.StandardError.BaseStream.CopyToAsync(errBuffer);

        if (stdin != null)
            process.StandardInput.BaseStream.Write(stdin);
        process.StandardInput.Close();

        process.WaitForExit();
        Task.WaitAll(outTask, errTask);
        return new ProcessResult(process.ExitCode, outBuffer.ToArray(), errBuffer.ToArray());
    }
}
