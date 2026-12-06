using System.Text;

namespace DiffUtils.Tests;

public class CoreTests
{
    private static readonly DateTime Time = new(2024, 7, 1, 12, 34, 56, 123, DateTimeKind.Utc);

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    private static HostSettings Settings(IFileSystem fs, string ctype = "C") => new()
    {
        FileSystem = fs,
        Clock = new FixedClock(Time),
        Locale = new LocaleSettings { Ctype = ctype },
    };

    private static (int Code, string Out, string Err) Run(string a, string b, Action<DiffOptions>? configure = null)
    {
        var (code, output, errors) = RunBytes(a, b, configure);
        return (code, Encoding.UTF8.GetString(output), Encoding.UTF8.GetString(errors));
    }

    private static (int Code, byte[] Out, byte[] Err) RunBytes(string a, string b, Action<DiffOptions>? configure = null)
    {
        var options = new DiffOptions { Style = OutputStyle.Normal, Context = 3, Tabsize = 8, Width = 130 };
        configure?.Invoke(options);
        options.Complete();
        using var output = new MemoryStream();
        using var errors = new MemoryStream();
        var session = new Session(options, new Output(output), new Output(errors))
        {
            ProgramName = "diff",
            OutputIsPipe = true,
        };
        int code = DiffEngine.Run(session, a, b);
        session.Out.Flush();
        session.Err.Flush();
        session.FlushMessages();
        return (code, output.ToArray(), errors.ToArray());
    }

    [Fact]
    public void UnifiedHeadersUseFileTimesAndTheHostOffset()
    {
        var fs = new MemoryFileSystem().File("/a", "one\ntwo\n", Time).File("/b", "one\nTWO\n", Time);
        using var scope = Host.Use(Settings(fs) with { UtcOffset = _ => new TimeSpan(5, 30, 0) });

        var (code, output, errors) = Run("/a", "/b", o => o.Style = OutputStyle.Unified);

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Equal(
            "--- /a\t2024-07-01 18:04:56.123000000 +0530\n" +
            "+++ /b\t2024-07-01 18:04:56.123000000 +0530\n" +
            "@@ -1,2 +1,2 @@\n one\n-two\n+TWO\n", output);
    }

    [Fact]
    public void MissingFileIsTrouble()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n");
        using var scope = Host.Use(Settings(fs));

        var (code, output, errors) = Run("/a", "/missing");

        Assert.Equal(2, code);
        Assert.Equal("", output);
        Assert.Equal("diff: /missing: No such file or directory\n", errors);
    }

    [Fact]
    public void OpenFailureIsReportedWithItsText()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n").File("/b", "y\n")
            .FailOpen("/b", new FileError(FileErrorKind.PermissionDenied, "Permission denied"));
        using var scope = Host.Use(Settings(fs));

        var (code, _, errors) = Run("/a", "/b");

        Assert.Equal(2, code);
        Assert.Equal("diff: /b: Permission denied\n", errors);
    }

    [Fact]
    public void ReadFailureIsReportedWithItsText()
    {
        var fs = new MemoryFileSystem().File("/a", "x\n").File("/b", "y\n")
            .FailRead("/b", new FileError(FileErrorKind.Io, "Input/output error"));
        using var scope = Host.Use(Settings(fs));

        var (code, _, errors) = Run("/a", "/b");

        Assert.Equal(2, code);
        Assert.Equal("diff: /b: Input/output error\n", errors);
    }

    [Fact]
    public void RecursiveWalkReportsDifferencesAndOnlyIn()
    {
        var fs = new MemoryFileSystem()
            .File("/l/same", "s\n").File("/r/same", "s\n")
            .File("/l/changed", "1\n").File("/r/changed", "2\n")
            .File("/l/left", "l\n").File("/r/sub/right", "r\n");
        using var scope = Host.Use(Settings(fs));

        var (code, output, errors) = Run("/l", "/r", o => o.Recursive = true);

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Equal(
            "diff /l/changed /r/changed\n1c1\n< 1\n---\n> 2\n" +
            "Only in /l: left\n" +
            "Only in /r: sub\n", output);
    }

    [Fact]
    public void UnreadableDirectoryStopsItsComparison()
    {
        var fs = new MemoryFileSystem()
            .File("/l/sub/x", "1\n").File("/r/sub/x", "1\n").File("/r/sub/y", "2\n")
            .FailOpen("/l/sub", new FileError(FileErrorKind.PermissionDenied, "Permission denied"));
        using var scope = Host.Use(Settings(fs));

        var (code, output, errors) = Run("/l", "/r", o => o.Recursive = true);

        Assert.Equal(2, code);
        Assert.Equal("", output);
        Assert.Equal("diff: /l/sub: Permission denied\n", errors);
    }

    [Fact]
    public void IgnoreCaseFoldsNonAsciiOnlyInUtf8()
    {
        var fs = new MemoryFileSystem().File("/a", "École\n").File("/b", "école\n");

        using (Host.Use(Settings(fs, "C.UTF-8")))
            Assert.Equal(0, Run("/a", "/b", o => o.IgnoreCase = true).Code);
        using (Host.Use(Settings(fs, "C")))
            Assert.Equal(1, Run("/a", "/b", o => o.IgnoreCase = true).Code);
    }

    [Fact]
    public async Task ScopesAreIndependentAcrossConcurrentFlows()
    {
        var fs = new MemoryFileSystem();
        var gate = new Barrier(2);

        async Task<bool[]> Observe(string ctype)
        {
            await Task.Yield();
            using var scope = Host.Use(Settings(fs, ctype));
            gate.SignalAndWait();
            bool before = Locale.Utf8;
            await Task.Delay(10);
            gate.SignalAndWait();
            return [before, Locale.Utf8];
        }

        bool[][] results = await Task.WhenAll(Observe("C.UTF-8"), Observe("C"));

        Assert.Equal([true, true], results[0]);
        Assert.Equal([false, false], results[1]);
    }

    [Fact]
    public void DisposingAScopeRestoresTheOuterSettings()
    {
        var fs = new MemoryFileSystem();
        using var outer = Host.Use(Settings(fs, "C.UTF-8"));
        using (Host.Use(Settings(fs, "C")))
            Assert.False(Locale.Utf8);
        Assert.True(Locale.Utf8);
    }

    [Fact]
    public void FileNamesKeepTheirBytesUnderGlibcAndUseTheLocaleCodesetUnderMsys()
    {
        var fs = new MemoryFileSystem().File("/\u65E5 \u8A9E.txt", "x\n").File("/b", "x\n");
        Encoding latin1 = Encoding.Latin1;

        // The UTF-8 bytes of the name, read as EUC-JP, as GNU 3.12 on Linux prints them.
        using (Host.Use(Settings(fs, "ja_JP") with { Flavor = Flavor.Glibc }))
            Assert.Equal(
                "Files '/'$'\\346\\227\\245'' \xE8\xAA'$'\\236''.txt' and /b are identical\n",
                latin1.GetString(RunBytes("/\u65E5 \u8A9E.txt", "/b", o => o.ReportIdenticalFiles = true).Out));

        // MSYS converts the name to EUC-JP, where it is printable.
        using (Host.Use(Settings(fs, "ja_JP") with { Flavor = Flavor.Msys }))
            Assert.Equal(
                "Files '/\xC6\xFC \xB8\xEC.txt' and /b are identical\n",
                latin1.GetString(RunBytes("/\u65E5 \u8A9E.txt", "/b", o => o.ReportIdenticalFiles = true).Out));
    }

    [Fact]
    public void FlavorSetsCLocaleWidthOfC1Controls()
    {
        var fs = new MemoryFileSystem();
        using (Host.Use(Settings(fs) with { Flavor = Flavor.Glibc }))
            Assert.Equal(1, Locale.DisplayWidth(0x85));
        using (Host.Use(Settings(fs) with { Flavor = Flavor.Msys }))
            Assert.Equal(0, Locale.DisplayWidth(0x85));
    }

    [Fact]
    public void PathCallsWithoutFileSystemFail()
    {
        using var scope = Host.Use(new HostSettings());

        Assert.Throws<InvalidOperationException>(() => Run("/a", "/b"));
    }

    [Fact]
    public void PathCallsRejectNull()
    {
        Assert.Throws<ArgumentNullException>(() => DiffEngine.Diff2Files(null!, "/b"));
        Assert.Throws<ArgumentNullException>(() => DiffEngine.Diff2Files("/a", null!));
    }

    [Theory]
    [InlineData("ja_JP.CP932", 932)]
    [InlineData("zh_CN.CP936", 936)]
    [InlineData("ko_KR.CP949", 949)]
    [InlineData("zh_TW.CP950", 950)]
    public void CodePageLocalesResolveToTheirEncoding(string ctype, int codePage)
    {
        var state = new LocaleState(new HostSettings
        {
            Locale = new LocaleSettings { Ctype = ctype },
        });

        Assert.Equal(codePage, state.Multibyte?.CodePage);
    }

    [Fact]
    public void IgnoreFileNameCaseFollowsTheLocale()
    {
        using (Host.Use(new HostSettings { Locale = new LocaleSettings { Ctype = "C" } }))
        {
            Assert.Equal(0, Locale.CompareCase("A", "a"));
            Assert.NotEqual(0, Locale.CompareCase("Ä", "ä"));
        }

        using (Host.Use(new HostSettings { Locale = new LocaleSettings { Ctype = "C.UTF-8" } }))
        {
            Assert.Equal(0, Locale.CompareCase("Ä", "ä"));
            Assert.Equal(0, Locale.CompareCase("ß", "ẞ"));
        }
    }

    [Fact]
    public void PosixlyCorrectStopsOptionPermutation()
    {
        using var scope = Host.Use(new HostSettings { PosixlyCorrect = true });

        GetoptResult parsed = Getopt.Parse(
            new[] { "a", "-u", "b" }, "u", Array.Empty<LongOption>());

        Assert.Empty(parsed.Options);
        Assert.Equal(new[] { "a", "-u", "b" }, parsed.Operands);
    }

    [Fact]
    public void SingleByteLocalesTreatCarriageReturnAsSpace()
    {
        using var scope = Host.Use(new HostSettings
        {
            Locale = new LocaleSettings { Ctype = "en_US.ISO-8859-1" },
        });

        Assert.True(Locale.IsSpace((byte)'\r'));
        Assert.False(Locale.IsPrint((byte)'\r'));
        Assert.Contains("\\u000d", Locale.ClassContent("space"));
        Assert.Contains("\\u000d", Locale.ClassContent("cntrl"));
    }

    [Fact]
    public void HeaderTimesIgnoreTheHostCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture =
                new System.Globalization.CultureInfo("fi-FI");
            using var scope = Host.Use(new HostSettings
            {
                Clock = new FixedClock(Time),
                UtcOffset = _ => TimeSpan.Zero,
            });

            Assert.Equal("2024-07-01 12:34:56.123000000 +0000",
                         TimeFormat.Format(Time));
            Assert.Equal("Mon Jul  1 12:34:56 2024", TimeFormat.FormatCTime(Time));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void StreamsNeedNoFileSystem()
    {
        using var scope = Host.Use(new HostSettings { Clock = new FixedClock(Time) });
        using var a = new MemoryStream("x\n"u8.ToArray());
        using var b = new MemoryStream("y\n"u8.ToArray());
        using var output = new MemoryStream();

        int code = DiffEngine.Diff2Streams(a, b, output);

        Assert.Equal(1, code);
        Assert.Contains("-x\n+y\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void SettingsGivenToAStreamCallApplyToThatCallOnly()
    {
        using var scope = Host.Use(new HostSettings());
        using var a = new MemoryStream("x\n"u8.ToArray());
        using var b = new MemoryStream("y\n"u8.ToArray());
        using var output = new MemoryStream();

        int code = DiffEngine.Diff2Streams(a, b, output, settings: new HostSettings { Clock = new FixedClock(Time) });

        Assert.Equal(1, code);
        Assert.Contains("\t2024-07-01 12:34:56.123", Encoding.UTF8.GetString(output.ToArray()));
        Assert.Same(TimeProvider.System, Host.Settings.Clock);
    }
}
