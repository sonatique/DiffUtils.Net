using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace DiffUtils.Hosting;

/// <summary>Builds the library's host settings from this process and machine.</summary>
public static class HostEnvironment
{
    /// <summary>
    /// Settings from the environment variables, the terminal, the time zone
    /// and the file system of this process.
    /// </summary>
    public static HostSettings Settings()
    {
        // Use the platform's native collation: NLS on Windows, ICU elsewhere.
        // LC_COLLATE ordering must follow each platform's libc, so this is
        // deliberately not forced to one algorithm. It takes effect only
        // before the process creates its first culture.
        if (OperatingSystem.IsWindows())
            AppContext.SetSwitch("System.Globalization.UseNls", true);

        LocaleSettings locale = LocaleSettings.Resolve(Environment.GetEnvironmentVariable);
        return new HostSettings
        {
            Flavor = OperatingSystem.IsWindows() ? Flavor.Msys : Flavor.Glibc,
            Locale = locale,
            UtcOffset = LazyUtcOffset(),
            PosixlyCorrect = Environment.GetEnvironmentVariable("POSIXLY_CORRECT") != null,
            OutputIsTerminal = !Console.IsOutputRedirected,
            FileSystem = SystemFileSystem.Instance,
            Collation = Collation(locale.Collate)?.GetStringComparer(CompareOptions.None),
            Editor = Environment.GetEnvironmentVariable("EDITOR") ?? "ed",
            RunProgram = RunProgram,
        };
    }

    // The exit statuses follow a shell's: 127 for a program that is not
    // found, 126 for one that cannot be run.
    private static int RunProgram(string program, string argument)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        start.ArgumentList.Add(argument);
        try
        {
            using Process? process = Process.Start(start);
            if (process == null)
                return 126;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            return ex.NativeErrorCode == 2 ? 127 : 126;
        }
    }

    internal static CompareInfo? Collation(string collate)
    {
        if (collate is "C" or "POSIX" || collate.StartsWith("C.", StringComparison.Ordinal))
            return null;

        string name = collate;
        int at = name.IndexOf('@');
        string? modifier = null;
        if (at >= 0)
        {
            modifier = name[(at + 1)..];
            name = name[..at];
        }
        int dot = name.IndexOf('.');
        if (dot >= 0)
            name = name[..dot];
        if (name.Length == 0 || name is "C" or "POSIX")
            return null;

        string[] parts = name.Split('_');
        string lang = parts[0];
        string region = parts.Length > 1 ? parts[1] : "";
        string? script = modifier?.ToLowerInvariant() switch
        {
            "latin" => "Latn",
            "cyrillic" => "Cyrl",
            "devanagari" => "Deva",
            "adlam" => "Adlm",
            _ => null,
        };

        string languageTag = lang
            + (region.Length != 0 ? "-" + region : "");
        string scriptedTag = lang
            + (script != null ? "-" + script : "")
            + (region.Length != 0 ? "-" + region : "");

        foreach (string candidate in new[] { scriptedTag, languageTag, lang })
        {
            try
            {
                return CultureInfo.GetCultureInfo(candidate).CompareInfo;
            }
            catch (CultureNotFoundException)
            {
            }
        }
        return null;
    }

    private static Func<DateTime, TimeSpan> LazyUtcOffset()
    {
        var offset = new Lazy<Func<DateTime, TimeSpan>>(UtcOffset);
        return utc => offset.Value(utc);
    }

    // .NET reads TZ only as a zone name, not as a POSIX string such as UTC+1.
    private static Func<DateTime, TimeSpan> UtcOffset()
    {
        string? tz = Environment.GetEnvironmentVariable("TZ");
        if (tz == null)
            return LocalOffset(TimeZoneInfo.Local);

        // Like glibc: a zone file first, then a POSIX string; a missing file
        // named with a leading colon is UTC.
        bool fileOnly = tz.StartsWith(':');
        if (Zone(fileOnly ? tz[1..] : tz) is { } zone)
            return LocalOffset(zone);
        if (fileOnly)
            return _ => TimeSpan.Zero;
        return PosixTimeZone.Parse(tz).Offset;
    }

    private static Func<DateTime, TimeSpan> LocalOffset(TimeZoneInfo zone) => utc => zone.GetUtcOffset(utc);

    private static TimeZoneInfo? Zone(string name)
    {
        if (name.Length == 0)
            return null;
        if (!OperatingSystem.IsWindows())
        {
            // TimeZoneInfo.Local reads the same TZ, including absolute paths.
            string dir = Environment.GetEnvironmentVariable("TZDIR") is { Length: > 0 } d ? d : "/usr/share/zoneinfo";
            return File.Exists(Path.IsPathRooted(name) ? name : Path.Combine(dir, name)) ? TimeZoneInfo.Local : null;
        }
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(name);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}
