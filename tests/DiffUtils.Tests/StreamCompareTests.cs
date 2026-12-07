using System.Text;

namespace DiffUtils.Tests;

public class StreamCompareTests
{
    private static readonly DateTime Time = new(2024, 7, 1, 12, 34, 56, DateTimeKind.Utc);

    private static readonly StreamDiffOptions CommandLineEquivalents = new()
    {
        Style = OutputStyle.Unified,
        ContextLines = 0,
        TreatAsText = true,
        OldLabel = "x",
        NewLabel = "x",
    };

    public static TheoryData<string, byte[], byte[]> Samples => new()
    {
        { "LF", "one\ntwo\nthree\n"u8.ToArray(), "one\nTWO\nthree\n"u8.ToArray() },
        { "CRLF", "a\r\nb\r\n"u8.ToArray(), "a\r\nB\r\n"u8.ToArray() },
        { "NUL bytes", "a\0b\n"u8.ToArray(), "a\0c\n"u8.ToArray() },
        { "missing final newline", "a\nb"u8.ToArray(), "a\nB"u8.ToArray() },
        { "non-ASCII", "héllo\nwörld\n"u8.ToArray(), "héllo\nWÖRLD\n"u8.ToArray() },
        { "identical", "same\n"u8.ToArray(), "same\n"u8.ToArray() },
        { "empty", [], [] },
    };

    private static HostSettings Settings(MemoryFileSystem fs) => new()
    {
        FileSystem = fs,
        Clock = new FixedClock(Time),
        UtcOffset = _ => TimeSpan.Zero,
    };

    private static (int Code, byte[] Out, byte[] Err) RunCommand(byte[] a, byte[] b, params string[] args)
    {
        var fs = new MemoryFileSystem().Bytes("/a", a).Bytes("/b", b);
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        int code = DiffCommand.Run("diff", args, output, errors, Settings(fs));
        return (code, output.ToArray(), errors.ToArray());
    }

    private static (int Code, byte[] Out, byte[] Err) RunStream(
        byte[] a, byte[] b, StreamDiffOptions options)
    {
        using var input0 = new MemoryStream(a);
        using var input1 = new MemoryStream(b);
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        int code = DiffEngine.Diff2Streams(input0, input1, output, errors, options);
        return (code, output.ToArray(), errors.ToArray());
    }

    private static void AssertMatchesCommand(byte[] a, byte[] b,
                                             StreamDiffOptions options, params string[] args)
    {
        var expected = RunCommand(a, b, [.. args, "--label", "x", "--label", "x", "/a", "/b"]);
        var actual = RunStream(a, b, options with { OldLabel = "x", NewLabel = "x" });

        AssertSame(expected, actual);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void MatchesTheCommandLine(string name, byte[] a, byte[] b)
    {
        Assert.NotEmpty(name);
        var expected = RunCommand(a, b, "-u0", "-a", "--label", "x", "--label", "x", "/a", "/b");
        var actual = RunStream(a, b, CommandLineEquivalents);

        AssertSame(expected, actual);
    }

    [Fact]
    public void ContextLinesAreUsedExactly()
    {
        var a = "a\nb\nc\nd\ne\n"u8.ToArray();
        var b = "a\nb\nC\nd\ne\n"u8.ToArray();

        var zero = new StreamDiffOptions
        {
            ContextLines = 0,
            TreatAsText = true,
            OldLabel = "x",
            NewLabel = "x",
        };
        AssertSame(RunCommand(a, b, "-u0", "-a", "--label", "x", "--label", "x", "/a", "/b"),
                   RunStream(a, b, zero));

        var one = new StreamDiffOptions
        {
            ContextLines = 1,
            TreatAsText = true,
            OldLabel = "x",
            NewLabel = "x",
        };
        AssertSame(RunCommand(a, b, "-U1", "-a", "--label", "x", "--label", "x", "/a", "/b"),
                   RunStream(a, b, one));
    }

    [Fact]
    public void IgnoreCaseMatchesTheCommandLine()
        => AssertMatchesCommand("abc\n"u8.ToArray(), "ABC\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreCase = true }, "-i");

    [Fact]
    public void IgnoreAllSpaceMatchesTheCommandLine()
        => AssertMatchesCommand("a b c\n"u8.ToArray(), "abc\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreAllSpace = true }, "-w");

    [Fact]
    public void IgnoreAllSpaceWinsOverIgnoreSpaceChange()
        => AssertMatchesCommand("a b c\n"u8.ToArray(), "abc\n"u8.ToArray(),
                                new StreamDiffOptions
                                {
                                    IgnoreAllSpace = true,
                                    IgnoreSpaceChange = true,
                                },
                                "-w", "-b");

    [Fact]
    public void IgnoreSpaceChangeMatchesTheCommandLine()
        => AssertMatchesCommand("a  b\n"u8.ToArray(), "a b\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreSpaceChange = true }, "-b");

    [Fact]
    public void IgnoreBlankLinesMatchesTheCommandLine()
        => AssertMatchesCommand("a\n\nb\n"u8.ToArray(), "a\nb\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreBlankLines = true }, "-B");

    [Fact]
    public void IgnoreMatchingLinesMatchesTheCommandLine()
        => AssertMatchesCommand("# one\nkeep\n"u8.ToArray(), "# two\nkeep\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreMatchingLines = ["^#"] },
                                "-I", "^#");

    [Fact]
    public void IgnoreMatchingLinesAcceptsSeveralPatterns()
        => AssertMatchesCommand("# one\n// two\nkeep\n"u8.ToArray(),
                                "# other\n// other\nkeep\n"u8.ToArray(),
                                new StreamDiffOptions { IgnoreMatchingLines = ["^#", "^//"] },
                                "-I", "^#", "-I", "^//");

    [Fact]
    public void StripTrailingCrMatchesTheCommandLine()
        => AssertMatchesCommand("a\r\nb\r\n"u8.ToArray(), "a\nb\n"u8.ToArray(),
                                new StreamDiffOptions { StripTrailingCr = true },
                                "--strip-trailing-cr");

    [Fact]
    public void InvalidIgnorePatternThrows()
    {
        using var input0 = new MemoryStream("a\n"u8.ToArray());
        using var input1 = new MemoryStream("b\n"u8.ToArray());
        using var output = new MemoryStream();
        using var errors = new MemoryStream();

        var options = new StreamDiffOptions { IgnoreMatchingLines = ["["] };

        var error = Assert.Throws<ArgumentException>(
            () => DiffEngine.Diff2Streams(input0, input1, output, errors, options));
        Assert.Contains("Invalid ignore pattern", error.Message);
    }

    [Fact]
    public void NegativeContextLinesThrows()
    {
        using var input0 = new MemoryStream();
        using var input1 = new MemoryStream();
        using var output = new MemoryStream();
        using var errors = new MemoryStream();

        var options = new StreamDiffOptions { ContextLines = -1 };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => DiffEngine.Diff2Streams(input0, input1, output, errors, options));
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        using var stream = new MemoryStream();

        Assert.Throws<ArgumentNullException>(
            () => DiffEngine.Diff2Streams(null!, stream, stream, stream, new StreamDiffOptions()));
        Assert.Throws<ArgumentNullException>(
            () => DiffEngine.Diff2Streams(stream, null!, stream, stream, new StreamDiffOptions()));
        Assert.Throws<ArgumentNullException>(
            () => DiffEngine.Diff2Streams(stream, stream, null!, stream, new StreamDiffOptions()));
        Assert.Throws<ArgumentNullException>(
            () => DiffEngine.Diff2Streams(stream, stream, stream, null!, new StreamDiffOptions()));
        Assert.Throws<ArgumentNullException>(
            () => DiffEngine.Diff2Streams(stream, stream, stream, stream, null!));
    }

    [Fact]
    public void BinaryMessageUsesTheLabels()
    {
        var (code, output, errors) =
            RunStream("a\0b\n"u8.ToArray(), "a\0c\n"u8.ToArray(),
                      new StreamDiffOptions { OldLabel = "left.txt", NewLabel = "right.txt" });

        Assert.Equal(1, code);
        Assert.Equal("Binary files left.txt and right.txt differ\n", Encoding.UTF8.GetString(output));
        Assert.Empty(errors);
    }

    [Fact]
    public void TreatAsTextComparesNulBytesAsLines()
    {
        var (code, output, _) =
            RunStream("a\0b\n"u8.ToArray(), "a\0c\n"u8.ToArray(),
                      new StreamDiffOptions { TreatAsText = true, OldLabel = "x", NewLabel = "x" });

        Assert.Equal(1, code);
        Assert.Contains("@@ -1 +1 @@\n", Encoding.UTF8.GetString(output));
        Assert.Contains("-a\0b\n+a\0c\n", Encoding.UTF8.GetString(output));
    }

    [Fact]
    public void ExistingOverloadsKeepTheirOutput()
    {
        var a = "a\nb\n"u8.ToArray();
        var b = "a\nc\n"u8.ToArray();

        using var input0 = new MemoryStream(a);
        using var input1 = new MemoryStream(b);
        using var oldOutput = new MemoryStream();
        using var oldErrors = new MemoryStream();
        int oldCode = DiffEngine.Diff2Streams(input0, input1, oldOutput, oldErrors, OutputStyle.Normal);

        using var newInput0 = new MemoryStream(a);
        using var newInput1 = new MemoryStream(b);
        using var newOutput = new MemoryStream();
        using var newErrors = new MemoryStream();
        int newCode = DiffEngine.Diff2Streams(newInput0, newInput1, newOutput, newErrors,
                                              new StreamDiffOptions { Style = OutputStyle.Normal });

        Assert.Equal(1, oldCode);
        Assert.Equal(oldCode, newCode);
        Assert.Equal(oldOutput.ToArray(), newOutput.ToArray());
        Assert.Equal(oldErrors.ToArray(), newErrors.ToArray());
    }

    [Fact]
    public void StreamsAreLeftOpen()
    {
        using var input0 = new MemoryStream("a\n"u8.ToArray());
        using var input1 = new MemoryStream("a\n"u8.ToArray());
        using var output = new MemoryStream();
        using var errors = new MemoryStream();

        int code = DiffEngine.Diff2Streams(input0, input1, output, errors,
                                           new StreamDiffOptions { OldLabel = "x", NewLabel = "x" });

        Assert.Equal(0, code);
        Assert.Equal(input0.Length, input0.Position);
        Assert.Equal(input1.Length, input1.Position);
        Assert.True(input0.CanRead);
        Assert.True(input1.CanRead);
        Assert.True(output.CanWrite);
        Assert.True(errors.CanWrite);
    }

    [Fact]
    public async Task ParallelCallsMatchSerialCalls()
    {
        var samples = new[]
        {
            ("a\nb\n"u8.ToArray(), "a\nB\n"u8.ToArray()),
            ("one\n"u8.ToArray(), "two\n"u8.ToArray()),
            ("x\ny\nz\n"u8.ToArray(), "x\nY\nz\n"u8.ToArray()),
            ("left\n"u8.ToArray(), "right\n"u8.ToArray()),
            ("a\0b\n"u8.ToArray(), "a\0c\n"u8.ToArray()),
            ("same\n"u8.ToArray(), "same\n"u8.ToArray()),
        };

        var expected = samples
            .Select(s => RunStream(s.Item1, s.Item2, CommandLineEquivalents))
            .ToArray();

        var actual = await Task.WhenAll(samples.Select(s => Task.Run(
            () => RunStream(s.Item1, s.Item2, CommandLineEquivalents))));

        for (int i = 0; i < samples.Length; i++)
        {
            Assert.Equal(expected[i].Code, actual[i].Code);
            Assert.Equal(expected[i].Out, actual[i].Out);
            Assert.Equal(expected[i].Err, actual[i].Err);
        }
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    private static void AssertSame((int Code, byte[] Out, byte[] Err) expected,
                                   (int Code, byte[] Out, byte[] Err) actual)
    {
        Assert.Equal(expected.Code, actual.Code);
        Assert.Equal(expected.Out, actual.Out);
        Assert.Equal(expected.Err, actual.Err);
    }
}
