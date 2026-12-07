using System.Text;
using DiffUtils.Hosting;

namespace DiffUtils.Tests;

public class ApiSurfaceTests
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

    [Fact]
    public void Diff2FilesReturnsTextAndStatus()
    {
        var fs = new MemoryFileSystem().File("/a", "one\n").File("/b", "two\n");
        var settings = Settings(fs);

        string text = DiffEngine.Diff2Files("/a", "/b", OutputStyle.Unified, out int code, out string errors, settings);

        Assert.Equal(1, code);
        Assert.Equal("", errors);
        Assert.Contains("-one\n+two\n", text);

        Assert.Equal("1c1\n< one\n---\n> two\n",
                     DiffEngine.Diff2Files("/a", "/b", OutputStyle.Normal, settings: settings));
    }

    [Fact]
    public void Diff2FilesReportsTroubleBothWays()
    {
        var fs = new MemoryFileSystem().File("/a", "one\n");
        var settings = Settings(fs);

        string text = DiffEngine.Diff2Files("/a", "/missing", OutputStyle.Unified, out int code, out string errors, settings);
        Assert.Equal(2, code);
        Assert.Equal("", text);
        Assert.Contains("/missing: No such file or directory", errors);

        var thrown = Assert.Throws<DiffException>(() => DiffEngine.Diff2Files("/a", "/missing", settings: settings));
        Assert.Equal(2, thrown.ExitCode);
        Assert.Contains("/missing", thrown.Errors);
    }

    [Fact]
    public void Diff2StreamsWritesIncrementallyAndKeepsStreamsOpen()
    {
        using var a = new MemoryStream("x\n"u8.ToArray());
        using var b = new MemoryStream("y\n"u8.ToArray());
        using var output = new MemoryStream();
        using var errors = new MemoryStream();

        int code = DiffEngine.Diff2Streams(a, b, output, errors, OutputStyle.Normal,
                                           new HostSettings { Clock = new FixedClock(Time) });

        Assert.Equal(1, code);
        Assert.Equal("1c1\n< x\n---\n> y\n", Encoding.UTF8.GetString(output.ToArray()));
        Assert.True(a.CanRead);
        Assert.True(output.CanWrite);

        output.SetLength(0);
        Assert.Equal(0, DiffEngine.Diff2Streams(new MemoryStream("x\n"u8.ToArray()),
                                                new MemoryStream("x\n"u8.ToArray()), output));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void FileResultsCarryValuesOrErrors()
    {
        FileResult<int> value = 7;
        FileResult<int> error = FileError.NotFound;

        Assert.True(value.Ok);
        Assert.Equal(7, value.Value);
        Assert.False(error.Ok);
        Assert.Equal(FileErrorKind.NotFound, error.Error!.Kind);
        Assert.Equal("No such file or directory", error.Error.Message);

        Assert.Equal(FileErrorKind.OutOfMemory, FileError.OutOfMemory.Kind);
        Assert.Equal(FileErrorKind.TooLarge, FileError.TooLarge.Kind);

        var exception = new FileErrorException(FileError.TooLarge);
        Assert.Same(FileError.TooLarge, exception.Error);
    }

    [Fact]
    public void FileStatusComparesByValue()
    {
        var status = new FileStatus(FileKind.Regular, 3, Time, "target");

        Assert.Equal(FileKind.Regular, status.Kind);
        Assert.Equal(3, status.Size);
        Assert.Equal(Time, status.LastWriteUtc);
        Assert.Equal("target", status.LinkTarget);
        Assert.Equal(status, new FileStatus(FileKind.Regular, 3, Time, "target"));
    }

    [Fact]
    public void LocaleSettingsResolvePrefersTheNarrowestVariable()
    {
        var values = new Dictionary<string, string?>
        {
            ["LC_ALL"] = "de_DE.UTF-8",
            ["LC_CTYPE"] = "ja_JP.UTF-8",
            ["LANG"] = "fr_FR.UTF-8",
            ["LC_TIME"] = "",
        };

        LocaleSettings resolved = LocaleSettings.Resolve(name => values.GetValueOrDefault(name));

        Assert.Equal("de_DE.UTF-8", resolved.Ctype);
        Assert.Equal("de_DE.UTF-8", resolved.Collate);
        Assert.Equal("de_DE.UTF-8", resolved.Messages);
        Assert.Equal("de_DE.UTF-8", resolved.Time);

        values.Remove("LC_ALL");
        resolved = LocaleSettings.Resolve(name => values.GetValueOrDefault(name));
        Assert.Equal("ja_JP.UTF-8", resolved.Ctype);
        Assert.Equal("fr_FR.UTF-8", resolved.Collate);
        Assert.Equal("fr_FR.UTF-8", resolved.Time);

        Assert.Equal("C", LocaleSettings.Resolve(_ => null).Ctype);
    }

    [Fact]
    public void HostEncodesTextInTheLocale()
    {
        using var scope = Host.Use(new HostSettings
        {
            Locale = new LocaleSettings { Ctype = "C.UTF-8" },
        });

        Assert.Equal("abc"u8.ToArray(), Host.Encode("abc"));
        Assert.Equal("é"u8.ToArray(), Host.Encode("é"));
        Assert.Equal(Encoding.UTF8.CodePage, Host.TextEncoding.CodePage);
        Assert.NotNull(Host.Settings);
    }

    [Fact]
    public void SystemFileSystemRoundTripsAFile()
    {
        string root = Path.Combine(Path.GetTempPath(), "diffutils-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "file.txt");
        string nested = Path.Combine(root, "nested");
        var fs = SystemFileSystem.Instance;
        try
        {
            using (Stream stream = fs.OpenWrite(file).Value!)
                stream.Write("hello"u8);

            using (Stream read = fs.OpenRead(file).Value!)
                Assert.Equal("hello", new StreamReader(read).ReadToEnd());
            FileResult<FileStatus> status = fs.Status(file, true);
            Assert.Equal(FileKind.Regular, status.Value!.Kind);
            Assert.Equal(5, status.Value.Size);

            Assert.Equal("file.txt", fs.FileName(file));
            Assert.Equal(Path.Combine(root, "x"), fs.Join(root, "x"));
            Assert.NotNull(fs.RealPath(file));
            Assert.True(fs.SamePath(file, file));
            Assert.False(fs.SamePath(file, file + ".other"));
            Assert.False(fs.IsLink(file));
            Assert.Equal(["file.txt"], fs.ListDirectory(root).Value!);

            Directory.CreateDirectory(nested);
            Assert.Equal(FileKind.Directory, fs.Status(nested, true).Value!.Kind);

            fs.Delete(file);
            Assert.Equal(FileErrorKind.NotFound, fs.OpenRead(file).Error!.Kind);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ErrorTextDescribesCommonFailures()
    {
        Assert.Contains("No such file", ErrorText.Describe(new FileNotFoundException()));
        Assert.Contains("Permission", ErrorText.Describe(new UnauthorizedAccessException()));
        Assert.NotEmpty(ErrorText.Describe(new IOException("boom")));
        Assert.Equal(FileErrorKind.PermissionDenied, ErrorText.Error(new UnauthorizedAccessException()).Kind);
    }

    [Fact]
    public void HostEnvironmentBuildsSettingsFromTheProcess()
    {
        HostSettings settings = HostEnvironment.Settings();

        Assert.NotNull(settings.FileSystem);
        Assert.NotNull(settings.Clock);
        Assert.NotNull(settings.UtcOffset);
        Assert.NotNull(settings.RunProgram);
        Assert.NotNull(settings.Locale.Ctype);
    }
}
