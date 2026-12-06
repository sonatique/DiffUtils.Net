namespace DiffUtils;

/// <summary>The GNU build whose behavior is followed where builds differ.</summary>
public enum Flavor
{
    /// <summary>GNU diffutils linked with glibc, as on Linux.</summary>
    Glibc,

    /// <summary>GNU diffutils built for MSYS2, as on Windows.</summary>
    Msys,
}

/// <summary>Facts about the host that the library does not look up itself.</summary>
public sealed record HostSettings
{
    public Flavor Flavor { get; init; } = Flavor.Glibc;

    public LocaleSettings Locale { get; init; } = new();

    /// <summary>Source of the current time.</summary>
#pragma warning disable RS0030 // The one default that reads the machine.
    public TimeProvider Clock { get; init; } = TimeProvider.System;
#pragma warning restore RS0030

    /// <summary>Offset of local time from UTC at a given UTC time.</summary>
    public Func<DateTime, TimeSpan> UtcOffset { get; init; } = _ => TimeSpan.Zero;

    /// <summary>True when POSIXLY_CORRECT is set.</summary>
    public bool PosixlyCorrect { get; init; }

    /// <summary>True when standard output is a terminal.</summary>
    public bool OutputIsTerminal { get; init; }

    public IFileSystem FileSystem { get; init; } = NoFileSystem.Instance;

    /// <summary>
    /// Order of file names under LC_COLLATE, as strcoll gives it; null
    /// means byte order, as in the C locale.
    /// </summary>
    public IComparer<string>? Collation { get; init; }

    /// <summary>The editor sdiff runs, as EDITOR names it.</summary>
    public string Editor { get; init; } = "ed";

    /// <summary>
    /// Runs a program with one argument, attached to the standard streams,
    /// and returns its exit status: 126 when it could not be invoked, 127
    /// when it was not found. The default runs nothing and returns 127.
    /// </summary>
    public Func<string, string, int> RunProgram { get; init; } = (_, _) => 127;
}

/// <summary>Effective locale names of the categories GNU diffutils uses.</summary>
public sealed record LocaleSettings
{
    public string Ctype { get; init; } = "C";
    public string Collate { get; init; } = "C";
    public string Messages { get; init; } = "C";
    public string Time { get; init; } = "C";

    /// <summary>
    /// Resolves each category from LC_ALL, then its own variable, then LANG,
    /// then C; empty values count as unset.
    /// </summary>
    public static LocaleSettings Resolve(Func<string, string?> variable)
    {
        string Category(string name)
        {
            foreach (string v in new[] { "LC_ALL", name, "LANG" })
            {
                string? value = variable(v);
                if (!string.IsNullOrEmpty(value))
                    return value;
            }
            return "C";
        }

        return new LocaleSettings
        {
            Ctype = Category("LC_CTYPE"),
            Collate = Category("LC_COLLATE"),
            Messages = Category("LC_MESSAGES"),
            Time = Category("LC_TIME"),
        };
    }
}

/// <summary>
/// The host settings in effect. A program sets process-wide settings once
/// with <see cref="Configure"/> before using the library; the first read
/// fixes them, and defaults apply if none were set. <see cref="Use"/>
/// overrides them for the calling flow of execution until disposed, as do
/// the settings given to an entry point such as <see cref="DiffCommand.Run"/>.
/// </summary>
public static class Host
{
    private sealed class Context(HostSettings settings)
    {
        public readonly HostSettings Settings = settings;
        public readonly LocaleState Locale = new(settings);
    }

    private static Context? _global;
    private static readonly AsyncLocal<Context?> Scoped = new();
    // Set before a scope's first use on the thread that creates it.
    private static bool _anyScope;

    private static Context Current
    {
        get
        {
            if (_anyScope && Scoped.Value is { } scoped)
                return scoped;
            return _global ?? Global();
        }
    }

    private static Context Global()
    {
        Interlocked.CompareExchange(ref _global, new Context(new HostSettings()), null);
        return _global!;
    }

    public static HostSettings Settings => Current.Settings;

    internal static LocaleState LocaleState => Current.Locale;

    public static void Configure(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Interlocked.CompareExchange(ref _global, new Context(settings), null) != null)
            throw new InvalidOperationException("Host settings are already in use.");
    }

    /// <summary>
    /// Uses SETTINGS for the calling thread and the tasks it starts until the
    /// returned scope is disposed. Scopes nest.
    /// </summary>
    public static IDisposable Use(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _anyScope = true;
        var scope = new Scope(Scoped.Value);
        Scoped.Value = new Context(settings);
        return scope;
    }

    private sealed class Scope(Context? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Scoped.Value = previous;
        }
    }
}
