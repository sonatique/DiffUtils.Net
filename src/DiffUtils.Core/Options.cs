namespace DiffUtils;

public enum OutputStyle
{
    Unspecified,
    Normal,
    Context,
    Unified,
    Ed,
    ForwardEd,
    Rcs,
    Ifdef,
    Sdiff,
}

public enum WhiteSpace
{
    None = 0,
    TabExpansion = 1,
    TrailingSpace = 2,
    TabExpansionAndTrailingSpace = 3,
    SpaceChange = 4,
    AllSpace = 5,
}

public enum ColorsStyle
{
    Never,
    Auto,
    Always,
}

public enum Changes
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
public sealed class DiffOptions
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

    public List<string> ExcludePatterns = new();

    public bool RobustOutputStyle => Style != OutputStyle.Ed && Style != OutputStyle.ForwardEd;

    public bool HasIgnoreRegexp => IgnoreRegexps.Count != 0;
    public bool HasFunctionRegexp => FunctionRegexps.Count != 0;

    public List<string> IgnoreRegexps = new();
    public List<string> FunctionRegexps = new();
}
