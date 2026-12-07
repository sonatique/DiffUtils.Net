using System.Text;

namespace DiffUtils.Tests;

public class CmpDiff3SdiffCommandTests
{
    private static (int Code, string Out, string Err) Run(
        Func<string, string[], Stream, Stream, HostSettings?, int> command,
        MemoryFileSystem fs, params string[] args)
        => Run("tool", command, fs, args);

    private static (int Code, string Out, string Err) Run(
        string name,
        Func<string, string[], Stream, Stream, HostSettings?, int> command,
        MemoryFileSystem fs, params string[] args)
    {
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        int code = command(name, args, output, errors, new HostSettings { FileSystem = fs });
        return (code, Encoding.UTF8.GetString(output.ToArray()),
                Encoding.UTF8.GetString(errors.ToArray()));
    }

    [Fact]
    public void CmpReportsByteAndLine()
    {
        var fs = new MemoryFileSystem().File("/a", "abc\ndef\n").File("/b", "abc\ndxf\n");

        Assert.Equal((1, "/a /b differ: char 6, line 2\n", ""), Run(CmpCommand.Run, fs, "/a", "/b"));
        Assert.Equal((1, "/a /b differ: byte 6, line 2 is 145 e 170 x\n", ""),
                     Run(CmpCommand.Run, fs, "-b", "/a", "/b"));
        Assert.Equal((1, "/a /b differ: byte 6, line 2 is 145 e 170 x\n", ""),
                     Run(CmpCommand.Run, fs, "-c", "/a", "/b"));
        Assert.Equal((1, "6 145 170\n", ""), Run(CmpCommand.Run, fs, "-l", "/a", "/b"));
    }

    [Fact]
    public void CmpSilenceAndLimits()
    {
        var fs = new MemoryFileSystem().File("/a", "abc\ndef\n").File("/b", "abc\ndxf\n");

        Assert.Equal((1, "", ""), Run(CmpCommand.Run, fs, "-s", "/a", "/b"));
        Assert.Equal((0, "", ""), Run(CmpCommand.Run, fs, "-n", "4", "/a", "/b"));
        Assert.Equal((1, "/a /b differ: char 2, line 1\n", ""),
                     Run(CmpCommand.Run, fs, "-i", "4", "/a", "/b"));
        Assert.Equal((1, "/a /b differ: char 5, line 2\n", ""),
                     Run(CmpCommand.Run, fs, "-i", "1", "/a", "/b"));
    }

    [Fact]
    public void CmpRejectsBadNumbersAndOperands()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n").File("/b", "y\n");

        var bad = Run(CmpCommand.Run, fs, "-i", "nope", "/a", "/b");
        Assert.Equal(2, bad.Code);
        Assert.Contains("invalid", bad.Err);

        var stdinOperand = Run(CmpCommand.Run, fs, "/a");
        Assert.Equal(1, stdinOperand.Code);
        Assert.Contains("EOF on '-'", stdinOperand.Err);

        Assert.Equal(1, Run(CmpCommand.Run, fs, "/a", "/b", "2").Code);
        Assert.Equal(2, Run(CmpCommand.Run, fs, "/a", "/b", "1", "1", "1").Code);
    }

    [Fact]
    public void CmpReadsStandardInput()
    {
        var fs = new MemoryFileSystem().File("/b", "x\n").Stdin("x\n");

        Assert.Equal((0, "", ""), Run(CmpCommand.Run, fs, "-", "/b"));
        Assert.Equal(1, Run(CmpCommand.Run, new MemoryFileSystem().File("/b", "x\n").Stdin("y\n"), "-", "/b").Code);
    }

    [Fact]
    public void CmpHelpAndVersion()
    {
        var fs = new MemoryFileSystem();

        Assert.Equal(0, Run("cmp", CmpCommand.Run, fs, "--help").Code);
        Assert.StartsWith("cmp (GNU diffutils) 3.12\n", Run("cmp", CmpCommand.Run, fs, "--version").Out);
    }

    private static MemoryFileSystem Conflict() => new MemoryFileSystem()
        .File("/mine", "a\nMINE\nc\n")
        .File("/older", "a\nb\nc\n")
        .File("/yours", "a\nYOURS\nc\n");

    [Fact]
    public void Diff3MergeWritesConflictMarkers()
    {
        var (code, output, errors) = Run(Diff3Command.Run, Conflict(), "-m", "/mine", "/older", "/yours");

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Contains("<<<<<<< /mine\nMINE\n||||||| /older\nb\n=======\nYOURS\n>>>>>>> /yours\n", output);
    }

    [Fact]
    public void Diff3LabelsNameTheConflictSides()
    {
        var (_, output, _) = Run(Diff3Command.Run, Conflict(),
            "-m", "-L", "MINE", "-L", "OLDER", "-L", "YOURS", "/mine", "/older", "/yours");

        Assert.Contains("<<<<<<< MINE\n", output);
        Assert.Contains("||||||| OLDER\n", output);
        Assert.Contains(">>>>>>> YOURS\n", output);
    }

    [Theory]
    [InlineData("-e")]
    [InlineData("-E")]
    [InlineData("-x")]
    [InlineData("-X")]
    public void Diff3EdScriptsPickASide(string option)
    {
        var (_, output, _) = Run(Diff3Command.Run, Conflict(), option, "/mine", "/older", "/yours");

        Assert.Contains("YOURS\n", output);
        Assert.DoesNotContain("MINE\n", output);
    }

    [Fact]
    public void Diff3AnnotatedScriptIncludesMarkers()
    {
        var (code, output, _) = Run(Diff3Command.Run, Conflict(), "-A", "/mine", "/older", "/yours");

        Assert.Equal(1, code);
        Assert.Contains("<<<<<<< /mine\n", output);
        Assert.Contains("=======\nYOURS\n>>>>>>> /yours\n", output);
    }

    [Fact]
    public void Diff3ThreeWayMergeOfIndependentChanges()
    {
        var fs = new MemoryFileSystem()
            .File("/mine", "a\nB\nc\nd\ne\n")
            .File("/older", "a\nb\nc\nd\ne\n")
            .File("/yours", "a\nb\nc\nD\ne\n");

        Assert.Equal((0, "a\nB\nc\nD\ne\n", ""),
                     Run(Diff3Command.Run, fs, "-m", "/mine", "/older", "/yours"));
    }

    [Fact]
    public void Diff3ReportsATroubledOperand()
    {
        var fs = new MemoryFileSystem().File("/mine", "a\n").File("/older", "a\n");

        var missing = Run(Diff3Command.Run, fs, "-m", "/mine", "/older", "/missing");
        Assert.Equal(2, missing.Code);
        Assert.Contains("/missing", missing.Err);

        Assert.Equal(2, Run(Diff3Command.Run, fs, "-m", "/mine").Code);
        Assert.Equal(0, Run("diff3", Diff3Command.Run, fs, "--help").Code);
        Assert.StartsWith("diff3 (GNU diffutils) 3.12\n",
                          Run("diff3", Diff3Command.Run, fs, "--version").Out);
    }

    [Fact]
    public void Diff3StripsTrailingCarriageReturns()
    {
        var fs = new MemoryFileSystem()
            .File("/mine", "a\r\nb\r\n")
            .File("/older", "a\r\nb\r\n")
            .File("/yours", "a\r\nb\r\n");

        var plain = Run(Diff3Command.Run, fs, "-m", "/mine", "/older", "/yours");
        var stripped = Run(Diff3Command.Run, fs, "-m", "--strip-trailing-cr", "/mine", "/older", "/yours");

        Assert.Equal(0, plain.Code);
        Assert.Equal(0, stripped.Code);
        Assert.Equal("a\r\nb\r\n", stripped.Out);
    }

    [Fact]
    public void SdiffColumnsAndSuppression()
    {
        var fs = new MemoryFileSystem().File("/l", "a\nb\nc\n").File("/r", "a\nB\nc\n");

        var (code, output, errors) = Run(SdiffCommand.Run, fs, "/l", "/r");
        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Contains("|", output);
        Assert.Contains("a", output);

        var suppressed = Run(SdiffCommand.Run, fs, "-s", "/l", "/r");
        Assert.DoesNotContain("\na", suppressed.Out);
        Assert.Contains("|", suppressed.Out);
    }

    [Fact]
    public void SdiffWidthAndOptions()
    {
        var fs = new MemoryFileSystem().File("/l", "a\nb\nc\n").File("/r", "a\nB\nc\n");

        var narrow = Run(SdiffCommand.Run, fs, "-w", "20", "/l", "/r");
        Assert.Equal(1, narrow.Code);
        Assert.DoesNotContain(new string(' ', 30), narrow.Out);

        Assert.Equal(0, Run(SdiffCommand.Run, fs, "-i", "/l", "/r").Code);
        foreach (string option in new[] { "-b", "-B", "-W", "-t", "-E", "-Z", "-d", "-H", "-a" })
            Assert.Equal(1, Run(SdiffCommand.Run, fs, option, "/l", "/r").Code);
    }

    [Fact]
    public void SdiffMergeCommandsSelectAndQuit()
    {
        var fs = new MemoryFileSystem()
            .File("/l", "a\nb\nc\n")
            .File("/r", "a\nB\nc\n")
            .Stdin("s\n1\nr\n");

        var (code, _, errors) = Run(SdiffCommand.Run, fs, "-o", "/out", "/l", "/r");
        Assert.Equal((1, ""), (code, errors));
        Assert.Equal("a\nb\nc\n", fs.Text("/out"));

        var right = new MemoryFileSystem()
            .File("/l", "a\nb\nc\n").File("/r", "a\nB\nc\n").Stdin("r\n");
        Run(SdiffCommand.Run, right, "-o", "/out", "/l", "/r");
        Assert.Equal("a\nB\nc\n", right.Text("/out"));

        var quit = new MemoryFileSystem()
            .File("/l", "a\nb\n").File("/r", "a\nB\n").Stdin("q\n");
        Assert.Equal(2, Run(SdiffCommand.Run, quit, "-o", "/out", "/l", "/r").Code);

        var help = new MemoryFileSystem()
            .File("/l", "a\nb\n").File("/r", "a\nB\n").Stdin("z\nr\n");
        var helped = Run(SdiffCommand.Run, help, "-o", "/out", "/l", "/r");
        Assert.Equal(1, helped.Code);
        Assert.Contains("ed:", helped.Err);
    }

    [Fact]
    public void SdiffHelpAndVersion()
    {
        var fs = new MemoryFileSystem().File("/l", "a\n").File("/r", "b\n");

        var help = Run("sdiff", SdiffCommand.Run, fs, "--help");
        Assert.Equal(0, help.Code);
        Assert.StartsWith("Usage: sdiff ", help.Out);
        Assert.StartsWith("sdiff (GNU diffutils) 3.12\n", Run("sdiff", SdiffCommand.Run, fs, "--version").Out);
    }
}
