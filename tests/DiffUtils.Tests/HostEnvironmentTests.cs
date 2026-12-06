using DiffUtils.Hosting;

namespace DiffUtils.Tests;

public class HostEnvironmentTests
{
    // Expected offsets are those GNU diff 3.12 prints with glibc 2.39.
    [Theory]
    [InlineData("UTC+1", "2024-07-01 12:00:00", -60)]
    [InlineData("UTC-5", "2024-07-01 12:00:00", 300)]
    [InlineData("GMT+5:30", "2024-07-01 12:00:00", -330)]
    [InlineData("UTC+20", "2024-07-01 12:00:00", -1200)]
    [InlineData("UTC+25", "2024-07-01 12:00:00", -1440)]
    [InlineData("EST5", "2024-07-01 12:00:00", -300)]
    [InlineData("<+0530>-5:30", "2024-07-01 12:00:00", 330)]
    [InlineData("-0500", "2024-07-01 12:00:00", 0)]
    [InlineData("AB5", "2024-07-01 12:00:00", 0)]
    [InlineData("UTC", "2024-07-01 12:00:00", 0)]
    [InlineData("", "2024-07-01 12:00:00", 0)]
    [InlineData("CET-1CEST,M3.5.0,M10.5.0/3", "2024-03-31 00:59:59", 60)]
    [InlineData("CET-1CEST,M3.5.0,M10.5.0/3", "2024-03-31 01:00:00", 120)]
    [InlineData("CET-1CEST,M3.5.0,M10.5.0/3", "2024-10-27 00:59:59", 120)]
    [InlineData("CET-1CEST,M3.5.0,M10.5.0/3", "2024-10-27 01:00:00", 60)]
    [InlineData("AAA-10BBB,M10.1.0,M4.1.0/3", "2024-07-01 00:00:00", 600)]
    [InlineData("AAA-10BBB,M10.1.0,M4.1.0/3", "2024-01-15 00:00:00", 660)]
    [InlineData("AAA3BBB,J60/2,J300/2", "2024-03-01 04:59:59", -180)]
    [InlineData("AAA3BBB,J60/2,J300/2", "2024-03-01 05:00:00", -120)]
    [InlineData("AAA3BBB,J60/2,J300/2", "2023-03-01 05:00:00", -120)]
    [InlineData("EST5EDT", "2024-07-01 00:00:00", -240)]
    [InlineData("EST5EDT4", "2024-01-15 00:00:00", -300)]
    [InlineData("EST5EDT4,J0,J300", "2024-07-01 12:00:00", -300)]
    [InlineData("EST5x", "2024-07-01 12:00:00", 0)]
    [InlineData("EST5EDT,M3.2.0,M11.1.0,x", "2024-07-01 12:00:00", -240)]
    public void PosixTimeZoneMatchesGlibc(string tz, string utc, int minutes)
    {
        var time = DateTime.SpecifyKind(DateTime.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        Assert.Equal(TimeSpan.FromMinutes(minutes), PosixTimeZone.Parse(tz).Offset(time));
    }

    [Theory]
    [InlineData("C")]
    [InlineData("POSIX")]
    [InlineData("C.UTF-8")]
    [InlineData("C.utf8")]
    [InlineData(".UTF-8")]
    public void ByteOrderLocalesHaveNoCollation(string collate)
    {
        Assert.Null(HostEnvironment.Collation(collate));
    }

    [Theory]
    [InlineData("en_US.UTF-8", "en-US")]
    [InlineData("de_DE@euro", "de-DE")]
    [InlineData("sr_RS.UTF-8@latin", "sr-Latn-RS")]
    [InlineData("fr", "fr")]
    public void LocaleNamesMapToCultures(string collate, string culture)
    {
        Assert.Equal(culture, HostEnvironment.Collation(collate)?.Name);
    }

    [Fact]
    public void DevNullIsAnEmptyDeviceOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        FileResult<FileStatus> status = SystemFileSystem.Instance.Status("/dev/null", true);
        FileResult<Stream> stream = SystemFileSystem.Instance.OpenRead("/dev/null");

        Assert.Equal(FileKind.CharacterSpecial, status.Value!.Kind);
        Assert.Equal(-1, stream.Value!.ReadByte());
    }

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    [Fact]
    public void DevNullTimeComesFromTheHostClock()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var time = new DateTime(2024, 7, 1, 12, 34, 56, 789, DateTimeKind.Utc);
        using var scope = Host.Use(new HostSettings { Clock = new FixedTime(time) });

        FileResult<FileStatus> status = SystemFileSystem.Instance.Status("/dev/null", true);

        // Cygwin reports whole seconds.
        Assert.Equal(new DateTime(2024, 7, 1, 12, 34, 56, DateTimeKind.Utc),
                     status.Value!.LastWriteUtc);
    }

    [Fact]
    public void AFileNamedAsADirectoryIsNotADirectory()
    {
        string path = Path.GetTempFileName();
        try
        {
            FileResult<FileStatus> status = SystemFileSystem.Instance.Status(path + Path.DirectorySeparatorChar, true);

            Assert.Equal(FileErrorKind.NotDirectory, status.Error?.Kind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TemporaryFilesAreNewAndWritable()
    {
        var created = SystemFileSystem.Instance.CreateTemporaryFile("test");
        string path = created.Value.Path;
        try
        {
            using (created.Value.Stream)
                created.Value.Stream.Write("x"u8);

            Assert.StartsWith("test", Path.GetFileName(path));
            Assert.Equal("x", File.ReadAllText(path));
        }
        finally
        {
            SystemFileSystem.Instance.Delete(path);
        }
        Assert.False(File.Exists(path));
    }
}
