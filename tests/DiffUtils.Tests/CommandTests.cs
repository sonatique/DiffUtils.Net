using System.Text;

namespace DiffUtils.Tests;

public class CommandTests
{
    private delegate int Command(string programName, string[] args, Stream stdout, Stream stderr,
                                 HostSettings? settings);

    private static HostSettings Settings(IFileSystem fs) => new() { FileSystem = fs };

    private static (int Code, string Out, string Err) Run(Command command, string name, params string[] args)
        => Run(command, null, name, args);

    private static (int Code, string Out, string Err) Run(Command command, HostSettings? settings,
                                                          string name, params string[] args)
    {
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        int code = command(name, args, output, errors, settings);
        return (code, Encoding.UTF8.GetString(output.ToArray()), Encoding.UTF8.GetString(errors.ToArray()));
    }

    [Fact]
    public void CmpReportsTheFirstDifference()
    {
        var fs = new MemoryFileSystem().File("/a", "abc\ndef\n").File("/b", "abc\ndxf\n");
        using var scope = Host.Use(Settings(fs));

        Assert.Equal((1, "/a /b differ: char 6, line 2\n", ""), Run(CmpCommand.Run, "cmp", "/a", "/b"));
        Assert.Equal((1, "6 145 170\n", ""), Run(CmpCommand.Run, "cmp", "-l", "/a", "/b"));
        Assert.Equal((0, "", ""), Run(CmpCommand.Run, "cmp", "/a", "/a"));
    }

    [Fact]
    public void CmpReportsAMissingFile()
    {
        var fs = new MemoryFileSystem().File("/a", "abc\n");
        using var scope = Host.Use(Settings(fs));

        Assert.Equal((2, "", "cmp: /missing: No such file or directory\n"),
                     Run(CmpCommand.Run, "cmp", "/a", "/missing"));
        Assert.Equal((2, "", ""), Run(CmpCommand.Run, "cmp", "-s", "/a", "/missing"));
    }

    [Fact]
    public void UsageErrorsPointToHelp()
    {
        using var scope = Host.Use(Settings(new MemoryFileSystem()));

        Assert.Equal((2, "", "cmp: missing operand after 'cmp'\ncmp: Try 'cmp --help' for more information.\n"),
                     Run(CmpCommand.Run, "cmp"));
    }

    [Fact]
    public void Diff3MergesChangesToDifferentLines()
    {
        var fs = new MemoryFileSystem()
            .File("/mine", "a\nB\nc\nd\ne\n")
            .File("/older", "a\nb\nc\nd\ne\n")
            .File("/yours", "a\nb\nc\nD\ne\n");
        using var scope = Host.Use(Settings(fs));

        Assert.Equal((0, "a\nB\nc\nD\ne\n", ""), Run(Diff3Command.Run, "diff3", "-m", "/mine", "/older", "/yours"));
    }

    [Fact]
    public void SdiffWritesTheChosenLines()
    {
        var fs = new MemoryFileSystem()
            .File("/left", "a\nb\nc\n")
            .File("/right", "a\nB\nc\n")
            .Stdin("r\n");
        using var scope = Host.Use(Settings(fs));

        var (code, _, err) = Run(SdiffCommand.Run, "sdiff", "-o", "/out", "/left", "/right");

        Assert.Equal((1, ""), (code, err));
        Assert.Equal("a\nB\nc\n", fs.Text("/out"));
    }

    [Fact]
    public void SdiffEditsThroughTheHostEditor()
    {
        var fs = new MemoryFileSystem()
            .File("/left", "a\nb\n")
            .File("/right", "a\nB\n")
            .Stdin("eb\n");
        string? edited = null;
        var settings = Settings(fs) with
        {
            Editor = "vi",
            RunProgram = (program, path) =>
            {
                Assert.Equal("vi", program);
                edited = fs.Text(path);
                using var stream = fs.OpenWrite(path).Value!;
                stream.Write("edited\n"u8);
                return 0;
            },
        };
        using var scope = Host.Use(settings);

        var (code, _, err) = Run(SdiffCommand.Run, "sdiff", "-o", "/out", "/left", "/right");

        Assert.Equal((1, ""), (code, err));
        Assert.Equal("b\nB\n", edited);
        Assert.Equal("a\nedited\n", fs.Text("/out"));
        Assert.DoesNotContain(fs.ListDirectory("/tmp").Value!, name => name.StartsWith("sdiff"));
    }

    [Fact]
    public void SdiffReportsAMissingEditor()
    {
        var fs = new MemoryFileSystem()
            .File("/left", "a\n")
            .File("/right", "b\n")
            .Stdin("e\n");
        using var scope = Host.Use(Settings(fs));

        var (code, _, err) = Run(SdiffCommand.Run, "sdiff", "-o", "/out", "/left", "/right");

        Assert.Equal((2, "sdiff: subsidiary program 'ed' not found\n"), (code, err));
    }

    [Fact]
    public void SettingsGivenToACommandApplyToThatRunOnly()
    {
        var fs = new MemoryFileSystem().File("/a", "abc\n").File("/b", "abd\n");
        using var scope = Host.Use(Settings(new MemoryFileSystem()));

        Assert.Equal((1, "/a /b differ: char 3, line 1\n", ""), Run(CmpCommand.Run, Settings(fs), "cmp", "/a", "/b"));
        Assert.Equal(1, Run(DiffCommand.Run, Settings(fs), "diff", "/a", "/b").Code);
        Assert.Equal(2, Run(CmpCommand.Run, "cmp", "/a", "/b").Code);
    }

    [Fact]
    public void ConcurrentRunsKeepTheirOwnSettings()
    {
        var results = Enumerable.Range(0, 16).AsParallel().Select(i =>
        {
            var fs = new MemoryFileSystem().File("/a", $"{i}\n").File("/b", $"{i}\n{i}\n");
            return Run(DiffCommand.Run, Settings(fs), "diff", "/a", "/b").Out == $"1a2\n> {i}\n";
        }).ToArray();

        Assert.All(results, Assert.True);
    }
}
