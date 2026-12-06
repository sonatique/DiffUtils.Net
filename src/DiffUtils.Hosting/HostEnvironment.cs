using System.Globalization;

namespace DiffUtils.Hosting;

/// <summary>Builds the library's host settings from this process and machine.</summary>
public static class HostEnvironment
{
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
            UtcOffset = UtcOffset(),
            PosixlyCorrect = Environment.GetEnvironmentVariable("POSIXLY_CORRECT") != null,
            OutputIsTerminal = !Console.IsOutputRedirected,
            FileSystem = SystemFileSystem.Instance,
            Collation = Collation(locale.Collate)?.GetStringComparer(CompareOptions.None),
        };
    }

    private static CompareInfo? Collation(string collate)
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

    private static readonly string[] UtcNames = { "UTC", "GMT", "UCT", "Z" };

    // .NET does not read POSIX offset forms of TZ such as UTC+1 or -0500.
    private static Func<DateTime, TimeSpan> UtcOffset()
    {
        if (TryFixedOffset(Environment.GetEnvironmentVariable("TZ"), out int minutes))
        {
            var offset = TimeSpan.FromMinutes(minutes);
            return _ => offset;
        }
        TimeZoneInfo zone = TimeZoneInfo.Local;
        return utc => zone.GetUtcOffset(utc);
    }

    private static bool TryFixedOffset(string? tz, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrEmpty(tz)) return false;
        tz = tz.Trim();
        if (tz.Length >= 3 && tz[0] == ':') tz = tz[1..];

        foreach (string u in UtcNames)
            if (string.Equals(tz, u, StringComparison.OrdinalIgnoreCase)) return true;

        string s = tz;
        if (s.StartsWith("UTC", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("GMT", StringComparison.OrdinalIgnoreCase))
            s = s[3..];
        if (s.Length < 2) return false;
        int sign;
        if (s[0] == '+') sign = 1;
        else if (s[0] == '-') sign = -1;
        else return false;
        s = s[1..];
        string[] parts = s.Split(':');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int h))
            return false;
        int m = 0;
        if (parts.Length > 1 &&
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m))
            return false;
        // POSIX TZ offsets are west-positive, e.g. TZ=UTC+1 means UTC-1.
        minutes = -sign * (h * 60 + m);
        return true;
    }
}
