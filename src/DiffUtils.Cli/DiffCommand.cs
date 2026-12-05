using System.Globalization;
using System.Text;

namespace DiffUtils.Cli;

public sealed class UsageException : Exception
{
    public UsageException(string? message) : base(message ?? "") { }
}

public sealed class FatalException : Exception
{
    public FatalException(string message) : base(message) { }
}

public static class DiffCommand
{
    private const string VersionText =
        "diff (GNU diffutils) 3.12\n" +
        "Copyright (C) 2025 Free Software Foundation, Inc.\n" +
        "License GPLv3+: GNU GPL version 3 or later <https://gnu.org/licenses/gpl.html>.\n" +
        "This is free software: you are free to change and redistribute it.\n" +
        "There is NO WARRANTY, to the extent permitted by law.\n" +
        "\n" +
        "Written by Paul Eggert, Mike Haertel, David Hayes,\n" +
        "Richard Stallman, and Len Tower.\n";

    private const string ShortSpec =
        "0123456789abBcC:dD:eEfF:hHiI:lL:nNpPqrsS:tTuU:vwW:x:X:yZ";

    private static readonly LongOption[] LongOptions =
    {
        new("binary", ArgKind.None, "binary"),
        new("brief", ArgKind.None, "q"),
        new("changed-group-format", ArgKind.Required, "changed-group-format"),
        new("color", ArgKind.Optional, "color"),
        new("context", ArgKind.Optional, "C"),
        new("ed", ArgKind.None, "e"),
        new("exclude", ArgKind.Required, "x"),
        new("exclude-from", ArgKind.Required, "X"),
        new("expand-tabs", ArgKind.None, "t"),
        new("forward-ed", ArgKind.None, "f"),
        new("from-file", ArgKind.Required, "from-file"),
        new("help", ArgKind.None, "help"),
        new("horizon-lines", ArgKind.Required, "horizon-lines"),
        new("ifdef", ArgKind.Required, "D"),
        new("ignore-all-space", ArgKind.None, "w"),
        new("ignore-blank-lines", ArgKind.None, "B"),
        new("ignore-case", ArgKind.None, "i"),
        new("ignore-file-name-case", ArgKind.None, "ignore-file-name-case"),
        new("ignore-matching-lines", ArgKind.Required, "I"),
        new("ignore-space-change", ArgKind.None, "b"),
        new("ignore-tab-expansion", ArgKind.None, "E"),
        new("ignore-trailing-space", ArgKind.None, "Z"),
        new("inhibit-hunk-merge", ArgKind.None, "inhibit-hunk-merge"),
        new("initial-tab", ArgKind.None, "T"),
        new("label", ArgKind.Required, "L"),
        new("left-column", ArgKind.None, "left-column"),
        new("line-format", ArgKind.Required, "line-format"),
        new("minimal", ArgKind.None, "d"),
        new("new-file", ArgKind.None, "N"),
        new("new-group-format", ArgKind.Required, "new-group-format"),
        new("new-line-format", ArgKind.Required, "new-line-format"),
        new("no-dereference", ArgKind.None, "no-dereference"),
        new("no-ignore-file-name-case", ArgKind.None, "no-ignore-file-name-case"),
        new("normal", ArgKind.None, "normal"),
        new("old-group-format", ArgKind.Required, "old-group-format"),
        new("old-line-format", ArgKind.Required, "old-line-format"),
        new("paginate", ArgKind.None, "l"),
        new("palette", ArgKind.Required, "palette"),
        new("rcs", ArgKind.None, "n"),
        new("recursive", ArgKind.None, "r"),
        new("report-identical-files", ArgKind.None, "s"),
        new("sdiff-merge-assist", ArgKind.None, "sdiff-merge-assist"),
        new("show-c-function", ArgKind.None, "p"),
        new("show-function-line", ArgKind.Required, "F"),
        new("side-by-side", ArgKind.None, "y"),
        new("speed-large-files", ArgKind.None, "H"),
        new("starting-file", ArgKind.Required, "S"),
        new("strip-trailing-cr", ArgKind.None, "strip-trailing-cr"),
        new("suppress-blank-empty", ArgKind.None, "suppress-blank-empty"),
        new("suppress-common-lines", ArgKind.None, "suppress-common-lines"),
        new("tabsize", ArgKind.Required, "tabsize"),
        new("text", ArgKind.None, "a"),
        new("to-file", ArgKind.Required, "to-file"),
        new("unchanged-group-format", ArgKind.Required, "unchanged-group-format"),
        new("unchanged-line-format", ArgKind.Required, "unchanged-line-format"),
        new("unidirectional-new-file", ArgKind.None, "P"),
        new("unified", ArgKind.Optional, "U"),
        new("version", ArgKind.None, "v"),
        new("width", ArgKind.Required, "W"),
        new("-no-directory", ArgKind.None, "no-directory"),
        new("-presume-output-tty", ArgKind.None, "presume-output-tty"),
    };

    public static int Run(string programName, string[] args)
        => Run(programName, args, null, null);

    public static int Run(string programName, string[] args, Stream? stdout, Stream? stderr)
    {
        var opt = new DiffOptions();
        long ocontext = -1;
        bool explicitContext = false;
        bool showCFunction = false;
        bool widthSpecified = false;
        bool tabsizeSpecified = false;
        string? fromFile = null, toFile = null;
        var excludePatterns = new List<string>();
        var ignorePatterns = new List<string>();
        var functionPatterns = new List<string>();

        GetoptResult parsed;
        try
        {
            parsed = Getopt.Parse(args, ShortSpec, LongOptions);
        }
        catch (GetoptException ex)
        {
            throw new UsageException(ex.Message);
        }

        string prev = "";
        try
        {
            foreach (var item in parsed.Options)
            {
                string id = item.Id;
                string? value = item.Value;

                if (id.Length == 1 && id[0] >= '0' && id[0] <= '9')
                {
                    if (!(prev.Length == 1 && prev[0] >= '0' && prev[0] <= '9'))
                        ocontext = 0;
                    long digit = id[0] - '0';
                    if (ocontext > (long.MaxValue - digit) / 10)
                        ocontext = long.MaxValue;
                    else
                        ocontext = ocontext * 10 + digit;
                    prev = id;
                    continue;
                }

                switch (id)
                {
                    case "a": opt.Text = true; break;
                    case "b":
                        if (opt.IgnoreWhiteSpace < WhiteSpace.SpaceChange)
                            opt.IgnoreWhiteSpace = WhiteSpace.SpaceChange;
                        break;
                    case "Z":
                        if (opt.IgnoreWhiteSpace < WhiteSpace.SpaceChange)
                            opt.IgnoreWhiteSpace |= WhiteSpace.TrailingSpace;
                        break;
                    case "B": opt.IgnoreBlankLines = true; break;
                    case "C":
                    case "U":
                        {
                            long numval = value == null
                                ? 3
                                : ParseStrtol(value, "invalid context length");
                            if (numval < 0)
                                throw new UsageException(
                                    $"invalid context length {Quote.Locale(value!)}");
                            SpecifyStyle(opt, id == "U" ? OutputStyle.Unified : OutputStyle.Context);
                            if (opt.Context < numval) opt.Context = numval;
                            explicitContext = true;
                        }
                        break;
                    case "c":
                        SpecifyStyle(opt, OutputStyle.Context);
                        if (opt.Context < 3) opt.Context = 3;
                        break;
                    case "d": opt.Minimal = true; break;
                    case "D":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SetIfdefFormats(opt, value!);
                        break;
                    case "e": SpecifyStyle(opt, OutputStyle.Ed); break;
                    case "E":
                        if (opt.IgnoreWhiteSpace < WhiteSpace.SpaceChange)
                            opt.IgnoreWhiteSpace |= WhiteSpace.TabExpansion;
                        break;
                    case "f": SpecifyStyle(opt, OutputStyle.ForwardEd); break;
                    case "F": functionPatterns.Add(value!); break;
                    case "h": break;
                    case "H": opt.SpeedLargeFiles = true; break;
                    case "i": opt.IgnoreCase = true; break;
                    case "I": ignorePatterns.Add(value!); break;
                    case "l": opt.Paginate = true; break;
                    case "L":
                        if (opt.FileLabel[0] == null) opt.FileLabel[0] = value;
                        else if (opt.FileLabel[1] == null) opt.FileLabel[1] = value;
                        else throw new FatalException("too many file label options");
                        break;
                    case "n": SpecifyStyle(opt, OutputStyle.Rcs); break;
                    case "N": opt.NewFile = true; break;
                    case "p":
                        showCFunction = true;
                        functionPatterns.Add("^[[:alpha:]$_]");
                        break;
                    case "P": opt.UnidirectionalNewFile = true; break;
                    case "q": opt.Brief = true; break;
                    case "r": opt.Recursive = true; break;
                    case "s": opt.ReportIdenticalFiles = true; break;
                    case "S": SpecifyValue(ref opt.StartingFile, value, "-S"); break;
                    case "t": opt.ExpandTabs = true; break;
                    case "T": opt.InitialTab = true; break;
                    case "u":
                        SpecifyStyle(opt, OutputStyle.Unified);
                        if (opt.Context < 3) opt.Context = 3;
                        break;
                    case "v":
                        Console.Out.Write(VersionText);
                        return 0;
                    case "w": opt.IgnoreWhiteSpace = WhiteSpace.AllSpace; break;
                    case "x": excludePatterns.Add(value!); break;
                    case "X":
                        try
                        {
                            foreach (string line in File.ReadAllLines(value!))
                                excludePatterns.Add(line.TrimEnd('\r'));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            throw new FatalException($"{Quote.Shell(value!)}: {ex.Message}");
                        }
                        break;
                    case "y": SpecifyStyle(opt, OutputStyle.Sdiff); break;
                    case "W":
                        {
                            long numval = ParseStrtol(value!, "invalid width");
                            if (numval <= 0)
                                throw new UsageException(
                                    $"invalid width {Quote.Locale(value!)}");
                            if (opt.Width != numval)
                            {
                                if (widthSpecified) throw new FatalException("conflicting width options");
                                opt.Width = numval;
                                widthSpecified = true;
                            }
                        }
                        break;

                    case "binary": opt.Binary = true; break;
                    case "from-file": SpecifyValue(ref fromFile, value, "--from-file"); break;
                    case "to-file": SpecifyValue(ref toFile, value, "--to-file"); break;
                    case "help":
                        Console.Out.Write(UsageText(programName).Replace("\r\n", "\n"));
                        return 0;
                    case "horizon-lines":
                        {
                            long numval = ParseStrtol(value!, "invalid horizon length");
                            if (numval < 0)
                                throw new UsageException(
                                    $"invalid horizon length {Quote.Locale(value!)}");
                            if (opt.HorizonLines < numval) opt.HorizonLines = numval;
                        }
                        break;
                    case "ignore-file-name-case": opt.IgnoreFileNameCase = true; break;
                    case "no-ignore-file-name-case": opt.IgnoreFileNameCase = false; break;
                    case "inhibit-hunk-merge": break;
                    case "left-column": opt.LeftColumn = true; break;
                    case "line-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        for (int i = 0; i < 3; i++)
                            SpecifyValue(ref opt.LineFormat[i], value, "--line-format");
                        break;
                    case "unchanged-line-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.LineFormat[0], value, "--unchanged-line-format");
                        break;
                    case "old-line-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.LineFormat[1], value, "--old-line-format");
                        break;
                    case "new-line-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.LineFormat[2], value, "--new-line-format");
                        break;
                    case "unchanged-group-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.GroupFormat[0], value, "--unchanged-group-format");
                        break;
                    case "old-group-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.GroupFormat[1], value, "--old-group-format");
                        break;
                    case "new-group-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.GroupFormat[2], value, "--new-group-format");
                        break;
                    case "changed-group-format":
                        SpecifyStyle(opt, OutputStyle.Ifdef);
                        SpecifyValue(ref opt.GroupFormat[3], value, "--changed-group-format");
                        break;
                    case "no-dereference": opt.NoDereferenceSymlinks = true; break;
                    case "normal": SpecifyStyle(opt, OutputStyle.Normal); break;
                    case "sdiff-merge-assist":
                        SpecifyStyle(opt, OutputStyle.Sdiff);
                        opt.SdiffMergeAssist = true;
                        break;
                    case "strip-trailing-cr": opt.StripTrailingCr = true; break;
                    case "suppress-blank-empty": opt.SuppressBlankEmpty = true; break;
                    case "suppress-common-lines": opt.SuppressCommonLines = true; break;
                    case "tabsize":
                        {
                            long numval = ParseStrtol(value!, "invalid tabsize");
                            if (!(0 < numval && numval <= long.MaxValue - 3))
                                throw new UsageException(
                                    $"invalid tabsize {Quote.Locale(value!)}");
                            if (opt.Tabsize != numval)
                            {
                                if (tabsizeSpecified) throw new FatalException("conflicting tabsize options");
                                opt.Tabsize = numval;
                                tabsizeSpecified = true;
                            }
                        }
                        break;
                    case "color":
                        SetColor(opt, value);
                        break;
                    case "palette": opt.ColorPalette = value; break;
                    case "no-directory": opt.NoDirectory = true; break;
                    case "presume-output-tty": opt.PresumeOutputTty = true; break;

                    default:
                        throw new UsageException(null);
                }

                prev = id;
            }
        }
        catch (FormatException ex)
        {
            throw new UsageException(ex.Message);
        }

        if (opt.Style == OutputStyle.Unspecified)
        {
            if (showCFunction)
            {
                SpecifyStyle(opt, OutputStyle.Context);
                if (ocontext < 0) opt.Context = 3;
            }
            else
                SpecifyStyle(opt, OutputStyle.Normal);
        }

        if (0 <= ocontext
            && (opt.Style == OutputStyle.Context || opt.Style == OutputStyle.Unified)
            && (opt.Context < ocontext
                || (ocontext < opt.Context && !explicitContext)))
            opt.Context = ocontext;

        if (opt.HorizonLines < opt.Context)
            opt.HorizonLines = opt.Context;

        long t = opt.ExpandTabs ? 1 : opt.Tabsize;
        long w = opt.Width;
        long tPlusG = t + 3;
        long unaligned = (w >> 1) + (tPlusG >> 1) + (w & tPlusG & 1);
        long off = unaligned - unaligned % t;
        opt.SdiffHalfWidth = Math.Max(0, Math.Min(off - 3, w - off));
        opt.SdiffColumn2Offset = opt.SdiffHalfWidth != 0 ? off : w;

        if (opt.Style == OutputStyle.Ifdef)
        {
            for (int i = 0; i < 3; i++)
                opt.LineFormat[i] ??= "%l\n";
            opt.GroupFormat[1] ??= opt.GroupFormat[3] ?? "%<";
            opt.GroupFormat[2] ??= opt.GroupFormat[3] ?? "%>";
            opt.GroupFormat[0] ??= "%=";
            opt.GroupFormat[3] ??= opt.GroupFormat[1] + opt.GroupFormat[2];
        }

        opt.NoDiffMeansNoOutput = opt.Style == OutputStyle.Ifdef
            ? string.IsNullOrEmpty(opt.GroupFormat[0])
              || (opt.GroupFormat[0] == "%=" && string.IsNullOrEmpty(opt.LineFormat[0]))
            : opt.Style != OutputStyle.Sdiff || opt.SuppressCommonLines;

        opt.FilesCanBeTreatedAsBinary = opt.Brief && opt.Binary
            && !(opt.IgnoreBlankLines || opt.IgnoreCase || opt.StripTrailingCr
                 || ignorePatterns.Count != 0 || opt.IgnoreWhiteSpace != WhiteSpace.None);

        opt.ExcludePatterns = excludePatterns;
        opt.SwitchString = BuildSwitchString(parsed.OptionTokens);

        var session = new Session(opt,
            new Output(stdout ?? Console.OpenStandardOutput()),
            new Output(stderr ?? Console.OpenStandardError()))
        {
            ProgramName = programName,
            OutputIsPipe = stdout != null,
        };

        foreach (string pattern in ignorePatterns)
        {
            try { session.IgnoreRegexes.Add(new GnuRegex(pattern)); }
            catch (Exception ex) { throw new FatalException($"{Quote.Shell(pattern)}: {ex.Message}"); }
        }
        foreach (string pattern in functionPatterns)
        {
            try { session.FunctionRegexes.Add(new GnuRegex(pattern)); }
            catch (Exception ex) { throw new FatalException($"{Quote.Shell(pattern)}: {ex.Message}"); }
        }

        int exitStatus = 0;

        try
        {
            if (fromFile != null)
            {
                if (toFile != null)
                    throw new FatalException("--from-file and --to-file both specified");
                foreach (string operand in parsed.Operands)
                    exitStatus = Math.Max(exitStatus,
                        DiffEngine.Run(session, fromFile, operand));
            }
            else if (toFile != null)
            {
                foreach (string operand in parsed.Operands)
                    exitStatus = Math.Max(exitStatus,
                        DiffEngine.Run(session, operand, toFile));
            }
            else
            {
                if (parsed.Operands.Count != 2)
                {
                    if (parsed.Operands.Count < 2)
                    {
                        // GNU quotes argv[argc - 1] after getopt permutation:
                        // with an operand present it is the last operand,
                        // otherwise the last raw argument.
                        string last = parsed.Operands.Count > 0
                            ? parsed.Operands[^1]
                            : args.Length == 0 ? programName : args[^1];
                        throw new UsageException(
                            $"missing operand after {Quote.Locale(last)}");
                    }
                    throw new UsageException(
                        $"extra operand {Quote.Locale(parsed.Operands[2])}");
                }

                exitStatus = DiffEngine.Run(session, parsed.Operands[0], parsed.Operands[1]);
            }
        }
        finally
        {
            session.FlushMessages();
            session.Out.Flush();
            session.Err.Flush();
        }

        return exitStatus;
    }

    private static void SpecifyStyle(DiffOptions opt, OutputStyle style)
    {
        if (opt.Style != style)
        {
            if (opt.Style != OutputStyle.Unspecified)
                throw new UsageException("conflicting output style options");
            opt.Style = style;
        }
    }

    private static void SpecifyValue(ref string? variable, string? value, string option)
    {
        if (variable != null && variable != value)
            throw new UsageException(
                $"conflicting {option} option value {Quote.Locale(value ?? "")}");
        variable = value;
    }

    private static void SetIfdefFormats(DiffOptions opt, string name)
    {
        string oldFmt = "#ifndef " + name + "\n%<#endif /* ! " + name + " */\n";
        string newFmt = "#ifdef " + name + "\n%>#endif /* " + name + " */\n";
        string changedFmt = "#ifndef " + name + "\n%<#else /* " + name + " */\n%>"
                            + "#endif /* " + name + " */\n";
        SpecifyValue(ref opt.GroupFormat[0], "%=", "-D");
        SpecifyValue(ref opt.GroupFormat[1], oldFmt, "-D");
        SpecifyValue(ref opt.GroupFormat[2], newFmt, "-D");
        SpecifyValue(ref opt.GroupFormat[3], changedFmt, "-D");
    }

    private static void SetColor(DiffOptions opt, string? value)
    {
        if (value == null || value == "auto") opt.Colors = ColorsStyle.Auto;
        else if (value == "always") opt.Colors = ColorsStyle.Always;
        else if (value == "never") opt.Colors = ColorsStyle.Never;
        else throw new UsageException($"invalid color {Quote.Locale(value)}");
    }

    /// <summary>
    /// Port of strtoimax (base 10) as used by diff's numeric options:
    /// leading spaces and an optional sign, decimal digits only, INTMAX
    /// saturation on overflow, and an empty string yields zero.
    /// </summary>
    private static bool TryStrtol(string s, out long value)
    {
        value = 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;

        bool negative = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            negative = s[i] == '-';
            i++;
        }

        int digits = 0;
        bool overflow = false;
        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9')
        {
            int d = s[i] - '0';
            digits++;
            if (!overflow)
            {
                if (v > (long.MaxValue - d) / 10)
                {
                    overflow = true;
                    v = long.MaxValue;
                }
                else
                {
                    v = v * 10 + d;
                }
            }
            i++;
        }

        if (digits == 0)
        {
            // strtoimax leaves the end pointer at the start, so only an
            // empty string leaves it at '\0'.
            return s.Length == 0;
        }
        if (i != s.Length)
            return false;

        value = overflow ? long.MaxValue : v;
        if (negative)
            value = overflow ? long.MinValue : -value;
        return true;
    }

    private static long ParseStrtol(string value, string what)
    {
        if (!TryStrtol(value, out long result))
            throw new UsageException($"{what} {Quote.Locale(value)}");
        return result;
    }

    private static string BuildSwitchString(List<string> tokens)
    {
        var sb = new StringBuilder();
        foreach (string token in tokens)
        {
            sb.Append(' ');
            sb.Append(Quote.ShellQuote(token));
        }
        return sb.ToString();
    }

    private static string UsageText(string programName)
    {
        return
$@"Usage: {Quote.Shell(programName)} [OPTION]... FILES
Compare FILES line by line.

Mandatory arguments to long options are mandatory for short options too.
      --normal                  output a normal diff (the default)
  -q, --brief                   report only when files differ
  -s, --report-identical-files  report when two files are the same
  -c, -C NUM, --context[=NUM]   output NUM (default 3) lines of copied context
  -u, -U NUM, --unified[=NUM]   output NUM (default 3) lines of unified context
  -e, --ed                      output an ed script
  -n, --rcs                     output an RCS format diff
  -y, --side-by-side            output in two columns
  -W, --width=NUM               output at most NUM (default 130) print columns
      --left-column             output only the left column of common lines
      --suppress-common-lines   do not output common lines

  -p, --show-c-function         show which C function each change is in
  -F, --show-function-line=RE   show the most recent line matching RE
      --label LABEL             use LABEL instead of file name and timestamp
                                  (can be repeated)

  -t, --expand-tabs             expand tabs to spaces in output
  -T, --initial-tab             make tabs line up by prepending a tab
      --tabsize=NUM             tab stops every NUM (default 8) print columns
      --suppress-blank-empty    suppress space or tab before empty output lines
  -l, --paginate                pass output through 'pr' to paginate it

  -r, --recursive                 recursively compare any subdirectories found
      --no-dereference            don't follow symbolic links
  -N, --new-file                  treat absent files as empty
      --unidirectional-new-file   treat absent first files as empty
      --ignore-file-name-case     ignore case when comparing file names
      --no-ignore-file-name-case  consider case when comparing file names
  -x, --exclude=PAT               exclude files that match PAT
  -X, --exclude-from=FILE         exclude files that match any pattern in FILE
  -S, --starting-file=FILE        start with FILE when comparing directories
      --from-file=FILE1           compare FILE1 to all operands;
                                    FILE1 can be a directory
      --to-file=FILE2             compare all operands to FILE2;
                                    FILE2 can be a directory

  -i, --ignore-case               ignore case differences in file contents
  -E, --ignore-tab-expansion      ignore changes due to tab expansion
  -Z, --ignore-trailing-space     ignore white space at line end
  -b, --ignore-space-change       ignore changes in the amount of white space
  -w, --ignore-all-space          ignore all white space
  -B, --ignore-blank-lines        ignore changes where lines are all blank
  -I, --ignore-matching-lines=RE  ignore changes where all lines match RE

  -a, --text                      treat all files as text
      --strip-trailing-cr         strip trailing carriage return on input
      --binary                    read and write data in binary mode

  -D, --ifdef=NAME                output merged file with '#ifdef NAME' diffs
      --GTYPE-group-format=GFMT   format GTYPE input groups with GFMT
      --line-format=LFMT          format all input lines with LFMT
      --LTYPE-line-format=LFMT    format LTYPE input lines with LFMT
    These format options provide fine-grained control over the output
      of diff, generalizing -D/--ifdef.
    LTYPE is 'old', 'new', or 'unchanged'.  GTYPE is LTYPE or 'changed'.
    GFMT (only) may contain:
      %<  lines from FILE1
      %>  lines from FILE2
      %=  lines common to FILE1 and FILE2
      %[-][WIDTH][.[PREC]]{{doxX}}LETTER  printf-style spec for LETTER
        LETTERs are as follows for new group, lower case for old group:
          F  first line number
          L  last line number
          N  number of lines = L-F+1
          E  F-1
          M  L+1
      %(A=B?T:E)  if A equals B then T else E
    LFMT (only) may contain:
      %L  contents of line
      %l  contents of line, excluding any trailing newline
      %[-][WIDTH][.[PREC]]{{doxX}}n  printf-style spec for input line number
    Both GFMT and LFMT may contain:
      %%  %
      %c'C'  the single character C
      %c'\OOO'  the character with octal code OOO
      C    the character C (other characters represent themselves)

  -d, --minimal            try hard to find a smaller set of changes
      --horizon-lines=NUM  keep NUM lines of the common prefix and suffix
      --speed-large-files  assume large files and many scattered small changes
      --color[=WHEN]       color output; WHEN is 'never', 'always', or 'auto';
                             plain --color means --color='auto'
      --palette=PALETTE    the colors to use when --color is active; PALETTE is
                             a colon-separated list of terminfo capabilities

      --help               display this help and exit
  -v, --version            output version information and exit

FILES are 'FILE1 FILE2' or 'DIR1 DIR2' or 'DIR FILE' or 'FILE DIR'.
If --from-file or --to-file is given, there are no restrictions on FILE(s).
If a FILE is '-', read standard input.
Exit status is 0 if inputs are the same, 1 if different, 2 if trouble.

Report bugs to: bug-diffutils@gnu.org
GNU diffutils home page: <https://www.gnu.org/software/diffutils/>
General help using GNU software: <https://www.gnu.org/gethelp/>
";
    }
}
