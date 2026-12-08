// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

/// <summary>
/// Options for <see cref="DiffEngine.Diff2Streams(Stream,Stream,Stream,Stream,StreamDiffOptions,HostSettings?)"/>.
/// </summary>
public sealed record StreamDiffOptions
{
    /// <summary>The output format. The default is unified.</summary>
    public OutputStyle Style { get; init; } = OutputStyle.Unified;

    /// <summary>
    /// Context lines around each change, as -U NUM gives them. The value is
    /// used exactly as given, so 0 means 0. It applies to the unified and
    /// context styles and is ignored by the others. The command line raises
    /// it to at least 3 for -c/-u; this type does not.
    /// </summary>
    public int ContextLines { get; init; } = 3;

    /// <summary>Treat the inputs as text instead of probing for NUL bytes, as -a does.</summary>
    public bool TreatAsText { get; init; }

    /// <summary>Ignore case changes in the contents, as -i does.</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>
    /// Ignore all white space in the contents, as -w does. It takes
    /// precedence over <see cref="IgnoreSpaceChange"/>.
    /// </summary>
    public bool IgnoreAllSpace { get; init; }

    /// <summary>Ignore changes in the amount of white space, as -b does.</summary>
    public bool IgnoreSpaceChange { get; init; }

    /// <summary>
    /// Ignore changes that only insert or delete blank lines, as -B does.
    /// </summary>
    public bool IgnoreBlankLines { get; init; }

    /// <summary>
    /// Ignore changes where every changed line matches one of these regular
    /// expressions, as one -I per pattern does. The default is no pattern.
    /// </summary>
    public IReadOnlyList<string> IgnoreMatchingLines { get; init; } = [];

    /// <summary>
    /// Strip a trailing carriage return from each input line, as
    /// --strip-trailing-cr does.
    /// </summary>
    public bool StripTrailingCr { get; init; }

    /// <summary>
    /// Label of the first input, as the first --label gives it. It replaces
    /// the name and timestamp in headers and the name in messages.
    /// </summary>
    public string? OldLabel { get; init; }

    /// <summary>Label of the second input, as the second --label gives it.</summary>
    public string? NewLabel { get; init; }
}
