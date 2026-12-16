// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

/// <summary>The output format, as diff's options select it.</summary>
public enum OutputStyle
{
    /// <summary>The default, which is <see cref="Normal"/>.</summary>
    Unspecified,
    /// <summary>The default format.</summary>
    Normal,
    /// <summary>-c.</summary>
    Context,
    /// <summary>-u.</summary>
    Unified,
    /// <summary>-e.</summary>
    Ed,
    /// <summary>-f.</summary>
    ForwardEd,
    /// <summary>-n.</summary>
    Rcs,
    /// <summary>-D.</summary>
    Ifdef,
    /// <summary>-y.</summary>
    Sdiff,
}

internal enum WhiteSpace
{
    None = 0,
    TabExpansion = 1,
    TrailingSpace = 2,
    TabExpansionAndTrailingSpace = 3,
    SpaceChange = 4,
    AllSpace = 5,
}

internal enum ColorsStyle
{
    Never,
    Auto,
    Always,
}

internal enum Changes
{
    Unchanged = 0,
    Old = 1,
    New = 2,
    Changed = 3,
}

/// <summary>
/// Command line options for the diff program.  Mirrors the global variables
/// in GNU diff's diff.h / diff.c.
/// </summary>
internal sealed class DiffOptions
{
    public OutputStyle Style = OutputStyle.Unspecified;
    public WhiteSpace IgnoreWhiteSpace = WhiteSpace.None;
    public bool IgnoreBlankLines;
    public bool IgnoreCase;
    public bool IgnoreFileNameCase;
    public bool NoDereferenceSymlinks;
    public bool Text;
    public bool Brief;
    public bool ExpandTabs;
    public bool InitialTab;
    public bool SuppressBlankEmpty;
    public bool StripTrailingCr;
    public bool Minimal;
    public bool SpeedLargeFiles;
    public bool NewFile;
    public bool UnidirectionalNewFile;
    public bool ReportIdenticalFiles;
    public bool Recursive;
    public bool Paginate;
    public bool NoDirectory;
    public bool PresumeOutputTty;
    public bool SdiffMergeAssist;
    public bool LeftColumn;
    public bool SuppressCommonLines;
    public bool Binary;

    public long Context;
    public long HorizonLines;
    public long Tabsize = 8;
    public long Width = 130;
    public long SdiffHalfWidth;
    public long SdiffColumn2Offset;

    public string?[] FileLabel = new string?[2];
    public string? StartingFile;
    public string?[] GroupFormat = new string?[4];
    public string?[] LineFormat = new string?[3];

    public bool NoDiffMeansNoOutput = true;
    public bool FilesCanBeTreatedAsBinary;

    public string SwitchString = "";
    public string? FromFile;
    public string? ToFile;

    public ColorsStyle Colors = ColorsStyle.Never;
    public string? ColorPalette;

    public List<(string Pattern, bool IgnoreCase)> ExcludePatterns = new();

    public bool RobustOutputStyle => Style != OutputStyle.Ed && Style != OutputStyle.ForwardEd;

    public bool HasIgnoreRegexp => IgnoreRegexps.Count != 0;
    public bool HasFunctionRegexp => FunctionRegexps.Count != 0;

    public List<string> IgnoreRegexps = new();
    public List<string> FunctionRegexps = new();

    /// <summary>
    /// Derives the settings that depend on the others, as diff does once its
    /// options are parsed. Call it after setting the options and before
    /// comparing.
    /// </summary>
    public void Complete()
    {
        if (Style == OutputStyle.Unspecified)
            Style = OutputStyle.Normal;

        if (HorizonLines < Context)
            HorizonLines = Context;

        long t = ExpandTabs ? 1 : Tabsize;
        long w = Width;
        long tPlusG = t + 3;
        long unaligned = (w >> 1) + (tPlusG >> 1) + (w & tPlusG & 1);
        long off = unaligned - unaligned % t;
        SdiffHalfWidth = Math.Max(0, Math.Min(off - 3, w - off));
        SdiffColumn2Offset = SdiffHalfWidth != 0 ? off : w;

        if (Style == OutputStyle.Ifdef)
        {
            for (int i = 0; i < 3; i++)
                LineFormat[i] ??= "%l\n";
            GroupFormat[1] ??= GroupFormat[3] ?? "%<";
            GroupFormat[2] ??= GroupFormat[3] ?? "%>";
            GroupFormat[0] ??= "%=";
            GroupFormat[3] ??= GroupFormat[1] + GroupFormat[2];
        }

        NoDiffMeansNoOutput = Style == OutputStyle.Ifdef
            ? string.IsNullOrEmpty(GroupFormat[0])
              || (GroupFormat[0] == "%=" && string.IsNullOrEmpty(LineFormat[0]))
            : Style != OutputStyle.Sdiff || SuppressCommonLines;

        // GNU reads in binary mode unless the platform has a text mode.
        bool binary = Binary || Host.Settings.Flavor == Flavor.Glibc;
        FilesCanBeTreatedAsBinary = Brief && binary
            && !(IgnoreBlankLines || IgnoreCase || StripTrailingCr
                 || IgnoreRegexps.Count != 0 || IgnoreWhiteSpace != WhiteSpace.None);
    }
}
