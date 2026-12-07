// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

internal sealed class UsageException : Exception
{
    public UsageException(string? message) : base(message ?? "") { }
}

internal sealed class FatalException : Exception
{
    public FatalException(string message) : base(message) { }
}

/// <summary>
/// Standard output and standard error of a command. Standard output is
/// flushed before each diagnostic so that the two keep their order when
/// they go to the same place.
/// </summary>
internal sealed class CommandStreams(Stream stdout, Stream stderr)
{
    public Output Out { get; } = new(stdout);

    public Output Err { get; } = new(stderr);

    public void Write(string text) => Out.Text(text);

    public void Error(string text)
    {
        Out.Flush();
        Err.Text(text);
        Err.Flush();
    }

    public void Flush()
    {
        Out.Flush();
        Err.Flush();
    }

    public static int Run(string programName, Stream stdout, Stream stderr,
                          Func<CommandStreams, int> command, HostSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(programName);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        using IDisposable? scope = settings is null ? null : Host.Use(settings);
        var io = new CommandStreams(stdout, stderr);
        try
        {
            return command(io);
        }
        catch (UsageException ex)
        {
            if (!string.IsNullOrEmpty(ex.Message))
                io.Error($"{programName}: {ex.Message}\n");
            io.Error($"{programName}: Try '{programName} --help' for more information.\n");
            return 2;
        }
        catch (FatalException ex)
        {
            io.Error($"{programName}: {ex.Message}\n");
            return 2;
        }
        catch (FileErrorException ex)
        {
            io.Error($"{programName}: {ex.Error.Message}\n");
            return 2;
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            io.Error($"{programName}: regular expression too expensive to match\n");
            return 2;
        }
        finally
        {
            io.Flush();
        }
    }
}
