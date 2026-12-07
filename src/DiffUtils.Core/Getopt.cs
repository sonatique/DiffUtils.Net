// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

internal enum ArgKind
{
    None,
    Required,
    Optional,
}

internal sealed class LongOption
{
    public string Name = "";
    public ArgKind Kind;
    public string Id = "";

    public LongOption(string name, ArgKind kind, string id)
    {
        Name = name;
        Kind = kind;
        Id = id;
    }
}

internal sealed class ParsedOption
{
    public string Id = "";
    public string? Value;
}

internal sealed class GetoptResult
{
    public List<ParsedOption> Options = new();
    public List<string> Operands = new();
    public List<string> OptionTokens = new();
}

internal sealed class GetoptException : Exception
{
    public GetoptException(string message) : base(message) { }
}

/// <summary>
/// A small GNU getopt_long workalike: option permutation, long-option
/// abbreviation, and optional arguments attached with '='.
/// </summary>
internal static class Getopt
{
    private static bool Glibc => Host.Settings.Flavor == Flavor.Glibc;

    public static GetoptResult Parse(string[] args, string shortSpec,
                                     IReadOnlyList<LongOption> longOptions)
    {
        var result = new GetoptResult();
        var shortArgs = ParseShortSpec(shortSpec);
        bool endOptions = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (endOptions || arg.Length == 0 || arg == "-" || arg[0] != '-')
            {
                result.Operands.Add(arg);
                if (!endOptions && Host.Settings.PosixlyCorrect)
                {
                    for (i++; i < args.Length; i++)
                        result.Operands.Add(args[i]);
                    break;
                }
                continue;
            }

            if (arg == "--")
            {
                endOptions = true;
                result.OptionTokens.Add(arg);
                continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                string body = arg[2..];
                string name;
                string? attached = null;
                int eq = body.IndexOf('=');
                if (eq >= 0)
                {
                    name = body[..eq];
                    attached = body[(eq + 1)..];
                }
                else
                    name = body;

                LongOption? match = ResolveLong(arg, name, longOptions);
                if (match == null)
                    throw new GetoptException(Glibc
                        ? $"unrecognized option '{arg}'"
                        : $"unknown option -- {body}");

                string? value = null;
                result.OptionTokens.Add(arg);
                switch (match.Kind)
                {
                    case ArgKind.None:
                        if (attached != null)
                            throw new GetoptException(Glibc
                                ? $"option '--{match.Name}' doesn't allow an argument"
                                : $"option doesn't take an argument -- {match.Name}");
                        break;

                    case ArgKind.Optional:
                        value = attached;
                        break;

                    case ArgKind.Required:
                        if (attached != null)
                            value = attached;
                        else if (i + 1 < args.Length)
                        {
                            value = args[++i];
                            result.OptionTokens.Add(value);
                        }
                        else
                            throw new GetoptException(Glibc
                                ? $"option '--{match.Name}' requires an argument"
                                : $"option requires an argument -- {name}");
                        break;
                }

                result.Options.Add(new ParsedOption { Id = match.Id, Value = value });
                continue;
            }

            // Short option cluster.
            result.OptionTokens.Add(arg);
            int pos = 1;
            while (pos < arg.Length)
            {
                char c = arg[pos];
                if (!shortArgs.TryGetValue(c, out ArgKind kind))
                    throw new GetoptException(Glibc
                        ? $"invalid option -- '{c}'"
                        : $"unknown option -- {c}");

                string? value = null;
                pos++;
                if (kind == ArgKind.Required)
                {
                    if (pos < arg.Length)
                    {
                        value = arg[pos..];
                        pos = arg.Length;
                    }
                    else if (i + 1 < args.Length)
                    {
                        value = args[++i];
                        result.OptionTokens.Add(value);
                    }
                    else
                        throw new GetoptException(Glibc
                            ? $"option requires an argument -- '{c}'"
                            : $"option requires an argument -- {c}");
                }
                else if (kind == ArgKind.Optional && pos < arg.Length)
                {
                    value = arg[pos..];
                    pos = arg.Length;
                }

                result.Options.Add(new ParsedOption { Id = c.ToString(), Value = value });
            }
        }

        return result;
    }

    private static LongOption? ResolveLong(string arg, string name,
                                           IReadOnlyList<LongOption> options)
    {
        LongOption? exact = null;
        var matches = new List<LongOption>();
        foreach (var option in options)
        {
            if (option.Name == name)
            {
                exact = option;
                break;
            }
            if (option.Name.StartsWith(name, StringComparison.Ordinal))
                matches.Add(option);
        }

        if (exact != null) return exact;
        if (matches.Count == 1) return matches[0];
        if (matches.Count > 1)
        {
            throw new GetoptException(Glibc
                ? $"option '{arg}' is ambiguous; possibilities:"
                  + string.Concat(matches.Select(m => $" '--{m.Name}'"))
                : $"ambiguous option -- {name}");
        }
        return null;
    }

    private static Dictionary<char, ArgKind> ParseShortSpec(string spec)
    {
        var result = new Dictionary<char, ArgKind>();
        for (int i = 0; i < spec.Length; i++)
        {
            char c = spec[i];
            ArgKind kind = ArgKind.None;
            if (i + 1 < spec.Length && spec[i + 1] == ':')
            {
                kind = ArgKind.Required;
                i++;
                if (i + 1 < spec.Length && spec[i + 1] == ':')
                {
                    kind = ArgKind.Optional;
                    i++;
                }
            }
            result[c] = kind;
        }
        return result;
    }
}
