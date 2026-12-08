// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils.Hosting;

internal static class FileIdentity
{
    private const int MaxLinkHops = 40;

    private static readonly char[] Separators =
        { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };

    private static StringComparison NameComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static bool SamePath(string? a, string? b)
        => a != null && b != null && string.Equals(a, b, NameComparison);

    public static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static string? RealPath(string path, bool followFinal = true)
    {
        try
        {
            return Resolve(path, followFinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? Resolve(string path, bool followFinal)
    {
        // Windows resolves ".." lexically; POSIX applies it after following
        // links, so only Windows may normalize the whole path up front.
        string full = OperatingSystem.IsWindows()
            ? Path.GetFullPath(path)
            : Path.IsPathRooted(path) ? path : Path.Join(Environment.CurrentDirectory, path);

        string root = Path.GetPathRoot(full) ?? "";
        var pending = new List<string>(full[root.Length..].Split(
            Separators, StringSplitOptions.RemoveEmptyEntries));
        pending.Reverse();
        string current = root;
        int hops = 0;

        while (pending.Count != 0)
        {
            string name = pending[^1];
            pending.RemoveAt(pending.Count - 1);

            if (name == ".")
                continue;
            if (name == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            string candidate = Path.Join(current, name);
            string? target = !followFinal && pending.Count == 0
                ? null
                : new FileInfo(candidate).LinkTarget;
            if (target == null)
            {
                current = candidate;
                continue;
            }

            if (++hops > MaxLinkHops)
                return null;

            if (Path.IsPathRooted(target))
            {
                string targetRoot = Path.GetPathRoot(target) ?? "";
                current = targetRoot;
                target = target[targetRoot.Length..];
            }
            string[] parts = target.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = parts.Length - 1; i >= 0; i--)
                pending.Add(parts[i]);
        }

        return current;
    }
}
