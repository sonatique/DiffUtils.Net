using System.Text;

namespace DiffUtils.Tests;

public class DiffCommandTests
{
    private static readonly DateTime Time = new(2024, 7, 1, 12, 34, 56, 123, DateTimeKind.Utc);

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    private static HostSettings Settings(MemoryFileSystem fs) => new()
    {
        FileSystem = fs,
        Clock = new FixedClock(Time),
        UtcOffset = _ => TimeSpan.Zero,
    };

    private static (int Code, string Out, string Err) Run(MemoryFileSystem fs, params string[] args)
    {
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        int code = DiffCommand.Run("diff", args, output, errors, Settings(fs));
        return (code, Encoding.UTF8.GetString(output.ToArray()),
                Encoding.UTF8.GetString(errors.ToArray()));
    }

    private static MemoryFileSystem Changed() => new MemoryFileSystem()
        .File("/a", "one\ntwo\nthree\n", Time)
        .File("/b", "one\nTWO\nthree\nfour\n", Time);

    [Fact]
    public void NormalFormatIsTheDefault()
    {
        var (code, output, errors) = Run(Changed(), "/a", "/b");

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Equal("2c2\n< two\n---\n> TWO\n3a4\n> four\n", output);
    }

    [Fact]
    public void UnifiedFormatWritesHeadersAndHunks()
    {
        var (code, output, _) = Run(Changed(), "-u", "/a", "/b");

        Assert.Equal(1, code);
        Assert.StartsWith("--- /a\t2024-07-01 12:34:56.123000000 +0000\n"
                          + "+++ /b\t2024-07-01 12:34:56.123000000 +0000\n", output);
        Assert.Contains("@@ -1,3 +1,4 @@\n one\n-two\n+TWO\n three\n+four\n", output);
    }

    [Fact]
    public void ContextFormatUsesAsteriskHeaders()
    {
        var (code, output, _) = Run(Changed(), "-c", "/a", "/b");

        Assert.Equal(1, code);
        Assert.Contains("*** /a\t", output);
        Assert.Contains("--- /b\t", output);
        Assert.Contains("! two", output);
        Assert.Contains("+ four", output);
    }

    [Theory]
    [InlineData("-e", "2c\nTWO\n.\n")]
    [InlineData("-f", "c2\nTWO\n.\n")]
    [InlineData("-n", "d2 1\na2 1\nTWO\na3 1\nfour\n")]
    public void ScriptFormatsWriteTheirEdits(string option, string expected)
    {
        var (code, output, errors) = Run(Changed(), option, "/a", "/b");

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Contains(expected, output);
    }

    [Fact]
    public void SideBySideFormatAndSuppression()
    {
        var (code, full, _) = Run(Changed(), "-y", "-W", "30", "/a", "/b");
        Assert.Equal(1, code);
        Assert.Contains("two", full);
        Assert.Contains("|", full);

        var (_, suppressed, _) = Run(Changed(), "-y", "-W", "30", "--suppress-common-lines", "/a", "/b");
        Assert.DoesNotContain("one", suppressed);
        Assert.Contains("TWO", suppressed);
    }

    [Fact]
    public void BriefAndIdenticalReports()
    {
        Assert.Equal((1, "Files /a and /b differ\n", ""), Run(Changed(), "-q", "/a", "/b"));

        var same = new MemoryFileSystem().File("/a", "x\n").File("/b", "x\n");
        Assert.Equal((0, "Files /a and /b are identical\n", ""), Run(same, "-s", "/a", "/b"));
    }

    [Fact]
    public void BriefComparesSizesWithoutReadingUnderGlibc()
    {
        var denied = new FileError(FileErrorKind.PermissionDenied, "Permission denied");
        MemoryFileSystem Unreadable() => Changed().FailOpen("/a", denied).FailOpen("/b", denied);

        Assert.Equal((1, "Files /a and /b differ\n", ""), Run(Unreadable(), "-q", "/a", "/b"));
        Assert.Equal(2, Run(Unreadable(), "-q", "-i", "/a", "/b").Code);

        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        var msys = Settings(Unreadable()) with { Flavor = Flavor.Msys };
        Assert.Equal(2, DiffCommand.Run("diff", ["-q", "/a", "/b"], output, errors, msys));
        output.SetLength(0);
        Assert.Equal(1, DiffCommand.Run("diff", ["-q", "--binary", "/a", "/b"], output, errors, msys));
        Assert.Equal("Files /a and /b differ\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void BriefEdScriptIgnoresMissingNewlineUnderGlibc()
    {
        var fs = new MemoryFileSystem().File("/a", "one\ntwo").File("/b", "one\nTWO");

        Assert.Equal((1, "Files /a and /b differ\n", ""), Run(fs, "-q", "-e", "/a", "/b"));
    }

    [Theory]
    [InlineData("-i", "A\n", "a\n")]
    [InlineData("-w", "a b\n", "ab\n")]
    [InlineData("-b", "a   b\n", "a b\n")]
    [InlineData("-Z", "a \n", "a\n")]
    [InlineData("-E", "a\tb\n", "a       b\n")]
    [InlineData("-B", "a\n\n\nb\n", "a\nb\n")]
    public void IgnoreOptionsMakeTheFilesEqual(string option, string left, string right)
    {
        var fs = new MemoryFileSystem().File("/a", left).File("/b", right);

        Assert.Equal(0, Run(fs, option, "/a", "/b").Code);
        Assert.Equal(1, Run(fs, "/a", "/b").Code);
    }

    [Fact]
    public void IgnoreMatchingLinesDropsAWholeHunk()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n# one\n").File("/b", "x\n# two\n");

        Assert.Equal(0, Run(fs, "-I", "^#", "/a", "/b").Code);
        Assert.Equal(1, Run(fs, "/a", "/b").Code);
    }

    [Fact]
    public void FunctionLineAndCFunctionOptions()
    {
        var fs = new MemoryFileSystem()
            .File("/a", "int main(void)\n{\n  one();\n  two();\n}\n")
            .File("/b", "int main(void)\n{\n  one();\n  TWO();\n}\n");

        Assert.Contains("int main(void)", Run(fs, "-u", "-p", "/a", "/b").Out);
        Assert.Contains("int main(void)", Run(fs, "-u", "-F", "^int", "/a", "/b").Out);
    }

    [Fact]
    public void IfdefFormatWrapsBothSides()
    {
        var (code, output, _) = Run(Changed(), "-D", "FOO", "/a", "/b");

        Assert.Equal(1, code);
        Assert.Contains("#ifndef FOO\n", output);
        Assert.Contains("#else /* FOO */\n", output);
        Assert.Contains("#endif /* FOO */\n", output);
    }

    [Fact]
    public void NewFileTreatsAMissingOperandAsEmpty()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n");

        Assert.Equal(1, Run(fs, "-N", "/a", "/missing").Code);
        Assert.Equal(2, Run(fs, "/a", "/missing").Code);

        var unidirectional = Run(new MemoryFileSystem().File("/a", "x\n"), "-P", "/a", "/missing");
        Assert.Equal(2, unidirectional.Code);
        Assert.Equal("", unidirectional.Out);
    }

    [Fact]
    public void RecursiveComparisonHonoursExcludesAndStartingFile()
    {
        var fs = new MemoryFileSystem()
            .File("/l/a.txt", "1\n").File("/r/a.txt", "2\n")
            .File("/l/skip.log", "1\n").File("/r/skip.log", "2\n")
            .File("/l/zz.txt", "1\n").File("/r/zz.txt", "2\n")
            .Directory("/l/sub").Directory("/r/sub");

        var (code, output, _) = Run(fs, "-r", "-x", "*.log", "-S", "zz.txt", "/l", "/r");

        Assert.Equal(1, code);
        Assert.Contains("/l/zz.txt /r/zz.txt\n", output);
        Assert.DoesNotContain("skip.log", output);
        Assert.DoesNotContain("a.txt", output);
    }

    [Fact]
    public void ExcludeFileIsReadFromTheFileSystem()
    {
        var fs = new MemoryFileSystem()
            .File("/l/a.txt", "1\n").File("/r/a.txt", "2\n")
            .File("/l/skip.log", "1\n").File("/r/skip.log", "2\n")
            .File("/patterns", "*.log\n");

        var (_, output, errors) = Run(fs, "-r", "-X", "/patterns", "/l", "/r");

        Assert.Equal("", errors);
        Assert.DoesNotContain("skip.log", output);
    }

    [Fact]
    public void FromFileAndToFileRepeatOneOperand()
    {
        var fs = new MemoryFileSystem()
            .File("/x", "a\nb\n")
            .File("/y", "a\nc\n")
            .File("/z", "a\nd\n");

        var (code, output, _) = Run(fs, "--from-file", "/x", "/y", "/z");
        Assert.Equal(1, code);
        Assert.Contains("< b\n", output);
        Assert.Contains("> c\n", output);
        Assert.Contains("> d\n", output);

        Assert.Equal(1, Run(fs, "--to-file", "/x", "/y", "/z").Code);
    }

    [Fact]
    public void LabelsReplaceTheFileNames()
    {
        var (_, output, _) = Run(Changed(), "-u", "-L", "OLD", "-L", "NEW", "/a", "/b");

        Assert.StartsWith("--- OLD\n+++ NEW\n", output);
    }

    [Fact]
    public void SuppressBlankEmptyLeavesEmptyContextLinesBare()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n\ny\n").File("/b", "x\n\nz\n");

        Assert.Contains("\n\n-y\n", Run(fs, "-u", "--suppress-blank-empty", "/a", "/b").Out);
    }

    [Fact]
    public void BinaryFilesAreReportedUnlessTextIsForced()
    {
        var fs = new MemoryFileSystem().File("/a", "a\0b").File("/b", "a\0c");

        Assert.Equal((1, "Binary files /a and /b differ\n", ""), Run(fs, "/a", "/b"));
        Assert.Contains("> a\0c", Run(fs, "-a", "/a", "/b").Out);
    }

    [Fact]
    public void MissingNewlineIsMarked()
    {
        var fs = new MemoryFileSystem().File("/a", "a").File("/b", "b");

        var (code, output, _) = Run(fs, "/a", "/b");

        Assert.Equal(1, code);
        Assert.Contains("\\ No newline at end of file\n", output);
    }

    [Fact]
    public void StandardInputIsAnOperand()
    {
        var fs = new MemoryFileSystem().File("/b", "one\n").Stdin("one\n");

        Assert.Equal((0, "", ""), Run(fs, "-", "/b"));
        Assert.Equal(1, Run(new MemoryFileSystem().File("/b", "one\n").Stdin("two\n"), "-", "/b").Code);
    }

    [Fact]
    public void HelpAndVersionExitSuccessfully()
    {
        var fs = new MemoryFileSystem();

        var help = Run(fs, "--help");
        Assert.Equal(0, help.Code);
        Assert.StartsWith("Usage: diff ", help.Out);

        var version = Run(fs, "--version");
        Assert.Equal(0, version.Code);
        Assert.StartsWith("diff (GNU diffutils) 3.12\n", version.Out);
    }

    [Fact]
    public void UsageErrorsExitWithTrouble()
    {
        var fs = new MemoryFileSystem();

        Assert.Equal(2, Run(fs).Code);
        Assert.Equal(2, Run(fs, "/a").Code);

        var unknown = Run(fs, "--no-such-option", "/a", "/b");
        Assert.Equal(2, unknown.Code);
        Assert.Contains("unrecognized option", unknown.Err);
    }

    [Fact]
    public void DirectoriesWithoutRecursionReportCommonSubdirectories()
    {
        var fs = new MemoryFileSystem()
            .File("/l/a", "1\n").File("/r/a", "1\n")
            .Directory("/l/sub").Directory("/r/sub");

        var (code, output, _) = Run(fs, "/l", "/r");

        Assert.Equal(0, code);
        Assert.Contains("Common subdirectories: /l/sub and /r/sub\n", output);
    }

    [Fact]
    public void ExcludePatternsSupportEscapesAndPosixClasses()
    {
        var fs = new MemoryFileSystem()
            .File("/l/1.txt", "1\n").File("/r/1.txt", "2\n")
            .File("/l/a*b", "1\n").File("/r/a*b", "2\n")
            .File("/l/axb", "1\n").File("/r/axb", "2\n")
            .File("/l/keep.txt", "1\n").File("/r/keep.txt", "2\n");

        Assert.DoesNotContain("1.txt", Run(fs, "-r", "-x", "[[:digit:]]*", "/l", "/r").Out);
        Assert.DoesNotContain("a*b", Run(fs, "-r", "-x", "a\\*b", "/l", "/r").Out);
        Assert.Contains("axb", Run(fs, "-r", "-x", "a\\*b", "/l", "/r").Out);
        Assert.Contains("keep.txt", Run(fs, "-r", "-x", "[[:digit:]]*", "/l", "/r").Out);
        Assert.DoesNotContain("keep.txt", Run(fs, "-r", "-x", "[!0-9]*", "/l", "/r").Out);

        string escapedRange = Run(fs, "-r", "-x", "[\\j-l]*", "/l", "/r").Out;
        Assert.DoesNotContain("keep.txt", escapedRange);
        Assert.Contains("axb", escapedRange);
    }

    [Theory]
    [InlineData("[\\j-l]*")]
    [InlineData("[j-\\l]*")]
    [InlineData("[\\j-\\l]*")]
    public void ExcludePatternsSupportEscapedRangeEndpoints(string pattern)
    {
        var fs = new MemoryFileSystem()
            .File("/l/jfile", "1\n").File("/r/jfile", "2\n")
            .File("/l/kfile", "1\n").File("/r/kfile", "2\n")
            .File("/l/lfile", "1\n").File("/r/lfile", "2\n")
            .File("/l/mfile", "1\n").File("/r/mfile", "2\n");

        string output = Run(fs, "-r", "-x", pattern, "/l", "/r").Out;

        Assert.DoesNotContain("jfile", output);
        Assert.DoesNotContain("kfile", output);
        Assert.DoesNotContain("lfile", output);
        Assert.Contains("mfile", output);
    }

    [Fact]
    public void ExcludePatternsFollowFnmatchForAClassAfterARangeHyphen()
    {
        var fs = new MemoryFileSystem()
            .File("/l/]file", "1\n").File("/r/]file", "2\n")
            .File("/l/1file", "1\n").File("/r/1file", "2\n");

        string output = Run(fs, "-r", "-x", "[a-[:digit:]]*", "/l", "/r").Out;

        // fnmatch reads '[' as the range endpoint, so the first ']' closes
        // the bracket and this pattern does not match a leading ']'.
        Assert.Contains("]file", output);
        Assert.Contains("1file", output);
    }

    [Theory]
    [InlineData("[[:foo:]a]*")]
    [InlineData("[![:foo:]]*")]
    public void ExcludePatternsWithAnUnknownClassMatchNothing(string pattern)
    {
        var fs = new MemoryFileSystem()
            .File("/l/afile", "1\n").File("/r/afile", "2\n")
            .File("/l/bfile", "1\n").File("/r/bfile", "2\n");

        string output = Run(fs, "-r", "-x", pattern, "/l", "/r").Out;

        Assert.Contains("afile", output);
        Assert.Contains("bfile", output);
    }

    [Fact]
    public void ExcludePatternsKeepAPriorMatchBeforeAnUnknownClass()
    {
        var fs = new MemoryFileSystem()
            .File("/l/afile", "1\n").File("/r/afile", "2\n")
            .File("/l/bfile", "1\n").File("/r/bfile", "2\n")
            .File("/l/1file", "1\n").File("/r/1file", "2\n")
            .File("/l/2file", "1\n").File("/r/2file", "2\n");

        string letters = Run(fs, "-r", "-x", "[a[:foo:]]*", "/l", "/r").Out;
        Assert.DoesNotContain("afile", letters);
        Assert.Contains("bfile", letters);

        string mixed = Run(fs, "-r", "-x", "[[:digit:]a[:foo:]]*", "/l", "/r").Out;
        Assert.DoesNotContain("1file", mixed);
        Assert.DoesNotContain("2file", mixed);
        Assert.DoesNotContain("afile", mixed);
        Assert.Contains("bfile", mixed);

        string negated = Run(fs, "-r", "-x", "[!a[:foo:]]*", "/l", "/r").Out;
        Assert.Contains("afile", negated);
        Assert.Contains("bfile", negated);
    }

    [Fact]
    public void ExcludePatternsFoldCaseWithIgnoreFileNameCase()
    {
        var fs = new MemoryFileSystem()
            .File("/l/SKIP.LOG", "1\n").File("/r/SKIP.LOG", "2\n")
            .File("/l/keep.txt", "1\n").File("/r/keep.txt", "2\n");

        var folded = Run(fs, "-r", "--ignore-file-name-case", "-x", "*.log", "/l", "/r");
        Assert.DoesNotContain("SKIP.LOG", folded.Out);
        Assert.Contains("keep.txt", folded.Out);

        Assert.Contains("SKIP.LOG", Run(fs, "-r", "-x", "*.log", "/l", "/r").Out);
    }

    [Fact]
    public void ExcludeClassTestsStayCaseSensitiveUnderNameFolding()
    {
        var fs = new MemoryFileSystem()
            .File("/l/abc", "1\n").File("/r/ABC", "2\n");

        var upper = Run(fs, "-r", "--ignore-file-name-case", "-x", "[[:upper:]]*", "/l", "/r");
        Assert.Contains("Only in /l: abc\n", upper.Out);
        Assert.DoesNotContain("ABC", upper.Out);

        var lower = Run(fs, "-r", "--ignore-file-name-case", "-x", "[[:lower:]]*", "/l", "/r");
        Assert.Contains("Only in /r: ABC\n", lower.Out);
        Assert.DoesNotContain("abc", lower.Out);
    }

    [Fact]
    public void TimeZoneOffsetsComeFromTheHost()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n", Time).File("/b", "y\n", Time);
        var settings = Settings(fs) with { UtcOffset = _ => new TimeSpan(2, 0, 0) };
        using var output = new MemoryStream();
        using var errors = new MemoryStream();

        DiffCommand.Run("diff", ["-u", "/a", "/b"], output, errors, settings);

        Assert.Contains("2024-07-01 14:34:56.123000000 +0200", Encoding.UTF8.GetString(output.ToArray()));
    }
}
