// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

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
            UtcOffset = LazyUtcOffset(Environment.GetEnvironmentVariable("TZ")),
            PosixlyCorrect = Environment.GetEnvironmentVariable("POSIXLY_CORRECT") != null,
            OutputIsTerminal = !Console.IsOutputRedirected,
            FileSystem = SystemFileSystem.Instance,
            Collation = Collation(locale.Collate)?.GetStringComparer(
                System.Globalization.CompareOptions.None),
            Editor = Environment.GetEnvironmentVariable("EDITOR") ?? "ed",
            RunProgram = RunProgram,
        };
    }

    // The exit statuses follow a shell's: 127 for a program that is not
    // found, 126 for one that cannot be run.
    private static int RunProgram(string program, string argument)
    {
        try
        {
            var start = new ProcessStartInfo(program) { UseShellExecute = false };
            start.ArgumentList.Add(argument);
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
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // An empty or malformed EDITOR never reaches exec.
            return 127;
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

    private static Func<DateTime, TimeSpan> LazyUtcOffset(string? tz)
    {
        var offset = new Lazy<Func<DateTime, TimeSpan>>(() => UtcOffset(tz));
        return utc => offset.Value(utc);
    }

    // .NET reads TZ only as a zone name, not as a POSIX string such as UTC+1.
    private static Func<DateTime, TimeSpan> UtcOffset(string? tz)
    {
        if (tz == null)
            return LocalOffset(TimeZoneInfo.Local);

        // Like glibc: a zone file first, then a POSIX string. A leading colon
        // only says to try the file first; the remainder is still parsed.
        string name = tz.StartsWith(':') ? tz[1..] : tz;
        if (Zone(name) is { } zone)
            return LocalOffset(zone);
        return PosixTimeZone.Parse(name).Offset;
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
