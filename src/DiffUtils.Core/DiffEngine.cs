// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace DiffUtils;

/// <summary>
/// Port of GNU diff's compare_files / compare_prepped_files / diff_2_files,
/// plus the directory walk from dir.c.
/// </summary>
public static class DiffEngine
{
    private static IFileSystem FileSystem => Host.Settings.FileSystem;

    /// <summary>Exit status: no differences.</summary>
    public const int Success = 0;

    /// <summary>Exit status: differences found.</summary>
    public const int Different = 1;

    /// <summary>Exit status: trouble, such as an unreadable input.</summary>
    public const int Trouble = 2;

    internal static int Run(Session s, string name0, string name1)
    {
        return CompareFiles(s, name0, name1, null, true);
    }

    /// <summary>
    /// Compare two paths and return the diff text (unified format by
    /// default). Throws <see cref="DiffException"/> when diff reports
    /// trouble, such as an unreadable input. SETTINGS, when given, are used
    /// instead of <see cref="Host.Settings"/>.
    /// </summary>
    public static string Diff2Files(string path0, string path1,
                                    OutputStyle style = OutputStyle.Unified,
                                    HostSettings? settings = null)
    {
        string text = Diff2Files(path0, path1, style, out int exitCode, out string errors, settings);
        if (exitCode >= Trouble)
            throw new DiffException(exitCode, errors);
        return text;
    }

    /// <summary>
    /// Compare two streams and write the diff text to <paramref name="output"/>
    /// as it is produced. Both inputs are read to the end first: the diff
    /// algorithm needs each complete input and its line table, so memory is
    /// still O(size of both inputs). Diff output itself is streamed with the
    /// normal 64 KB buffer. The input streams are left open.
    /// Throws <see cref="DiffException"/> when diff reports trouble.
    /// SETTINGS, when given, are used instead of <see cref="Host.Settings"/>.
    /// </summary>
    public static int Diff2Streams(Stream input0, Stream input1, Stream output,
                                   OutputStyle style = OutputStyle.Unified,
                                   HostSettings? settings = null)
    {
        using IDisposable? scope = settings is null ? null : Host.Use(settings);
        using var errors = new MemoryStream();
        int code = Diff2Streams(input0, input1, output, errors, style);
        if (code >= Trouble)
            throw new DiffException(code, Locale.TextEncoding.GetString(errors.ToArray()));
        return code;
    }

    /// <summary>
    /// Compare two streams, writing diff output to <paramref name="output"/>
    /// and diagnostics to <paramref name="error"/>. Returns diff's exit code
    /// (0 same, 1 different, 2 trouble) without throwing on trouble.
    /// SETTINGS, when given, are used instead of <see cref="Host.Settings"/>.
    /// </summary>
    public static int Diff2Streams(Stream input0, Stream input1, Stream output,
                                   Stream error, OutputStyle style = OutputStyle.Unified,
                                   HostSettings? settings = null)
        => Diff2Streams(input0, input1, output, error,
                        new StreamDiffOptions { Style = style }, settings);

    /// <summary>
    /// Compare two streams with explicit options, writing diff output to
    /// <paramref name="output"/> and diagnostics to <paramref name="error"/>.
    /// Returns diff's exit code (0 same, 1 different, 2 trouble) without
    /// throwing on trouble. Both inputs are read to the end first, and every
    /// stream is left open. SETTINGS, when given, are used instead of
    /// <see cref="Host.Settings"/>.
    /// Throws <see cref="ArgumentOutOfRangeException"/> when
    /// <see cref="StreamDiffOptions.ContextLines"/> is negative, and
    /// <see cref="ArgumentException"/> when an
    /// <see cref="StreamDiffOptions.IgnoreMatchingLines"/> pattern is invalid.
    /// </summary>
    public static int Diff2Streams(Stream input0, Stream input1, Stream output,
                                   Stream error, StreamDiffOptions options,
                                   HostSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(input0);
        ArgumentNullException.ThrowIfNull(input1);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.IgnoreMatchingLines);
        if (options.ContextLines < 0)
            throw new ArgumentOutOfRangeException(nameof(StreamDiffOptions.ContextLines),
                options.ContextLines, "Context lines cannot be negative.");
        foreach (string pattern in options.IgnoreMatchingLines)
            if (pattern is null)
                throw new ArgumentException(
                    "Ignore patterns cannot be null.", nameof(options));

        using IDisposable? scope = settings is null ? null : Host.Use(settings);

        var diffOptions = new DiffOptions
        {
            Style = options.Style,
            Context = options.Style is OutputStyle.Context or OutputStyle.Unified
                ? options.ContextLines
                : 0,
            Text = options.TreatAsText,
            IgnoreCase = options.IgnoreCase,
            IgnoreWhiteSpace = options.IgnoreAllSpace
                ? WhiteSpace.AllSpace
                : options.IgnoreSpaceChange ? WhiteSpace.SpaceChange : WhiteSpace.None,
            IgnoreBlankLines = options.IgnoreBlankLines,
            StripTrailingCr = options.StripTrailingCr,
            Tabsize = 8,
            Width = 130,
        };
        diffOptions.FileLabel[0] = options.OldLabel;
        diffOptions.FileLabel[1] = options.NewLabel;
        diffOptions.IgnoreRegexps = options.IgnoreMatchingLines.ToList();
        diffOptions.Complete();

        var session = new Session(diffOptions,
            new Output(output),
            new Output(error))
        {
            ProgramName = "diff",
            OutputIsPipe = true,
        };

        foreach (string pattern in diffOptions.IgnoreRegexps)
        {
            try { session.IgnoreRegexes.Add(new GnuRegex(pattern)); }
            catch (Exception ex)
            {
                throw new ArgumentException(
                    $"Invalid ignore pattern {Quote.Shell(pattern)}: {ex.Message}",
                    nameof(options), ex);
            }
        }

        int code = Diff2Files(session,
            StreamFile(input0, "stream 0", 1),
            StreamFile(input1, "stream 1", 2),
            recursive: false);

        session.Out.Flush();
        session.Err.Flush();
        session.FlushMessages();
        return code;
    }

    private static FileData StreamFile(Stream stream, string name, int desc)
    {
        byte[] data = ReadAll(stream);
        return new FileData
        {
            Name = name,
            Kind = FileKind.Regular,
            Desc = desc,
            Loaded = true,
            Buffer = data,
            Size = data.Length,
            LastWriteUtc = Host.Settings.Clock.GetUtcNow().UtcDateTime,
        };
    }

    private static byte[] ReadAll(Stream stream)
    {
        try
        {
            if (stream.CanSeek && stream.Length >= stream.Position)
            {
                long remaining = stream.Length - stream.Position;
                if (remaining <= int.MaxValue)
                {
                    byte[] data = new byte[(int)remaining];
                    int off = 0;
                    while (off < data.Length)
                    {
                        int n = stream.Read(data, off, data.Length - off);
                        if (n <= 0)
                            break;
                        off += n;
                    }
                    if (off != data.Length)
                        Array.Resize(ref data, off);
                    return data;
                }
            }
        }
        catch (NotSupportedException)
        {
            // Fall back to the growing buffer below.
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Compare two paths and return the diff text with diff's exit code
    /// (0 same, 1 different, 2 trouble) and stderr text. SETTINGS, when
    /// given, are used instead of <see cref="Host.Settings"/>.
    /// </summary>
    public static string Diff2Files(string path0, string path1, OutputStyle style,
                                    out int exitCode, out string errors,
                                    HostSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(path0);
        ArgumentNullException.ThrowIfNull(path1);

        using IDisposable? scope = settings is null ? null : Host.Use(settings);
        var options = new DiffOptions
        {
            Style = style,
            Context = style is OutputStyle.Context or OutputStyle.Unified ? 3 : 0,
            Tabsize = 8,
            Width = 130,
        };
        options.Complete();

        using var outStream = new MemoryStream();
        using var errStream = new MemoryStream();
        var session = new Session(options,
            new Output(outStream),
            new Output(errStream))
        {
            ProgramName = "diff",
            OutputIsPipe = true,
        };

        exitCode = Run(session, path0, path1);
        session.Out.Flush();
        session.Err.Flush();
        session.FlushMessages();

        errors = Locale.TextEncoding.GetString(errStream.ToArray());
        return Locale.TextEncoding.GetString(outStream.ToArray());
    }

    /// <summary>
    /// Compare two files or directories.  NAME0/NAME1 are the names as the
    /// user sees them (for messages); PARENT, when non-null, holds the two
    /// parent directory names used for "Only in" messages.
    /// </summary>
    internal static int CompareFiles(Session s, string? name0, string? name1,
                                   string[]? parent, bool topLevel)
    {
        var opt = s.Opt;

        // A file that exists on only one side of a directory comparison.
        if (!((name0 != null && name1 != null)
              || (opt.UnidirectionalNewFile && name1 != null)
              || opt.NewFile))
        {
            string name = name0 ?? name1!;
            string dir = parent![name0 != null ? 0 : 1];
            s.Message($"Only in {Quote.Shell(dir)}: {Quote.Shell(FileSystem.FileName(name))}\n");
            return Different;
        }

        bool nonexistent0 = name0 == null;
        bool nonexistent1 = name1 == null;
        string actual0, actual1;
        if (nonexistent0)
        {
            actual0 = parent != null
                ? JoinName(parent[0], FileSystem.FileName(name1!))
                : name1!;
            actual1 = name1!;
        }
        else if (nonexistent1)
        {
            actual0 = name0!;
            actual1 = parent != null
                ? JoinName(parent[1], FileSystem.FileName(name0!))
                : name0!;
        }
        else
        {
            actual0 = name0!;
            actual1 = name1!;
        }

        var f0 = nonexistent0
            ? new FileData { Kind = FileKind.Nonexistent, Name = actual0, Size = 0 }
            : FileLoader.Probe(actual0, opt.NoDereferenceSymlinks);
        var f1 = nonexistent1
            ? new FileData { Kind = FileKind.Nonexistent, Name = actual1, Size = 0 }
            : FileLoader.Probe(actual1, opt.NoDereferenceSymlinks);

        if (!topLevel)
        {
            f0.Name = actual0;
            f1.Name = actual1;
        }

        // Same physical file: share the descriptor so read_files knows.
        if (!nonexistent0 && !nonexistent1 && SameFile(s, f0, f1, topLevel))
        {
            f1.Desc = f0.Desc;
            f1.Kind = f0.Kind;
            f1.Size = f0.Size;
        }

        // One argument is a directory and the other is a file: use the
        // file's basename inside the directory.
        if (topLevel && !opt.NoDirectory
            && !f0.HadError && !f1.HadError
            && f0.Exists && f1.Exists
            && f0.IsDirectory != f1.IsDirectory)
        {
            int fnmArg = f0.IsDirectory ? 1 : 0;
            int dirArg = 1 - fnmArg;
            var file = fnmArg == 0 ? f0 : f1;
            var dir = dirArg == 0 ? f0 : f1;
            if (file.Kind == FileKind.Stdin)
            {
                s.Error($"{s.ProgramName}: cannot compare '-' to a directory\n");
                return Trouble;
            }
            string baseName = FileSystem.FileName(file.Name);
            string candidate = JoinName(dir.Name, baseName);
            var replaced = FileLoader.Probe(candidate, opt.NoDereferenceSymlinks);
            if (dirArg == 0) { f0 = replaced; f1 = file; }
            else { f0 = file; f1 = replaced; }
        }

        // -N / -P: a missing file is treated as present only when its
        // counterpart exists, and GNU copies the other side's filetype and
        // mode, so a missing directory acts as an empty directory and a
        // missing file acts as an empty regular file.
        f0.NonexistentOriginal = f0.Kind == FileKind.Nonexistent;
        f1.NonexistentOriginal = f1.Kind == FileKind.Nonexistent;

        // GNU skips stat'ing the second operand when the first failed, so a
        // missing first operand leaves a directory second operand untyped;
        // the read stage then reports EISDIR.
        if (topLevel && f0.NonexistentOriginal && !f1.NonexistentOriginal
            && (opt.NewFile || opt.UnidirectionalNewFile) && f1.IsDirectory)
        {
            s.Error($"{s.ProgramName}: {f1.Name}: Is a directory\n");
            return Trouble;
        }

        for (int f = 0; f < 2; f++)
        {
            var file = f == 0 ? f0 : f1;
            var other = f == 0 ? f1 : f0;
            if ((opt.NewFile || (f == 0 && opt.UnidirectionalNewFile))
                && file.Kind == FileKind.Nonexistent
                && other.Kind != FileKind.Nonexistent
                && (file.Error is null
                    || file.Error.Kind is FileErrorKind.NotFound
                                             or FileErrorKind.NotDirectory))
            {
                file.Kind = other.Kind == FileKind.Stdin
                    ? FileKind.Regular
                    : other.Kind;
                file.Size = 0;
                file.Error = null;
                file.Desc = -1;
            }
        }

        // GNU zeroes the missing side's stat and, when the first side is
        // the missing one, the context header for both sides uses that
        // zero timestamp.  stdin keeps its current time.
        if ((nonexistent0 || f0.NonexistentOriginal)
            && f1.Kind is not (FileKind.Nonexistent or FileKind.Stdin)
            && (opt.NewFile || opt.UnidirectionalNewFile))
            f1.LastWriteUtc = DateTime.UnixEpoch;

        int status = Success;
        for (int f = 0; f < 2; f++)
        {
            var file = f == 0 ? f0 : f1;
            if (!file.Exists)
            {
                s.Error($"{s.ProgramName}: {Quote.Shell(file.Name)}: " +
                        (file.Error ?? FileError.NotFound).Message + "\n");
                status = Trouble;
            }
        }

        if (status != Success)
            return status;

        bool sameFiles = !nonexistent0 && !nonexistent1 && SameFile(s, f0, f1, topLevel);
        if (f0.Desc > 0 && f1.Desc > 0)
            f1.Desc = sameFiles ? f0.Desc : f0.Desc + 1;
        if (sameFiles && opt.NoDiffMeansNoOutput)
        {
            if (opt.ReportIdenticalFiles && !f0.IsDirectory)
                ReportIdentical(s, f0, f1);
            return Success;
        }

        // Both directories, or recursive comparison with a missing side
        // pretending to be an empty directory.
        bool dir0 = f0.IsDirectory;
        bool dir1 = f1.IsDirectory;
        bool missingDir0 = nonexistent0 && opt.NewFile;
        bool missingDir1 = nonexistent1 && (opt.NewFile || opt.UnidirectionalNewFile);

        if ((dir0 && dir1)
            || (opt.Recursive
                && ((dir1 && missingDir0) || (dir0 && missingDir1))))
        {
            if (opt.Style == OutputStyle.Ifdef)
            {
                s.Error($"{s.ProgramName}: -D option not supported with directories\n");
                return Trouble;
            }

            if (opt.Recursive || topLevel)
                return DiffDirs(s, f0, f1, topLevel);

            s.Message($"Common subdirectories: {Quote.Shell(f0.Name)} and {Quote.Shell(f1.Name)}\n");
            return Success;
        }

        // Only one file exists (in a directory walk).
        if ((!f0.Exists && !(opt.NewFile || opt.UnidirectionalNewFile))
            || (!f1.Exists && !opt.NewFile))
        {
            bool existing = !f0.Exists;
            var e = existing ? f1 : f0;
            if (parent != null)
            {
                string dname = parent[existing ? 1 : 0];
                string bname = FileSystem.FileName(e.Name);
                s.Message($"Only in {Quote.Shell(dname)}: {Quote.Shell(bname)}\n");
            }
            return Different;
        }

        // Different file types.  stdin counts as a regular file.
        if (!SameFileKind(f0.Kind, f1.Kind))
        {
            // At the top level GNU reports a type difference only when
            // exactly one operand is a symlink; otherwise it goes on to read
            // both names, so a directory fails with EISDIR (exit 2).
            if (!topLevel || f0.Kind == FileKind.Symlink || f1.Kind == FileKind.Symlink)
            {
                s.Message($"File {Label(opt, 0, f0)} is a {TypeName(f0)} " +
                          $"while file {Label(opt, 1, f1)} is a {TypeName(f1)}\n");
                return Different;
            }

            for (int f = 0; f < 2; f++)
            {
                var file = f == 0 ? f0 : f1;
                if (file.Kind == FileKind.Directory)
                {
                    s.Error($"{s.ProgramName}: {file.Name}: Is a directory\n");
                    return Trouble;
                }
            }
        }
        if (f0.Kind == FileKind.Symlink)
        {
            if (string.Equals(f0.LinkTarget, f1.LinkTarget, StringComparison.Ordinal))
                return Success;
            s.Message($"Symbolic links {Quote.Locale(f0.Name)} -> {Quote.Locale(f0.LinkTarget ?? "")} " +
                      $"and {Quote.Locale(f1.Name)} -> {Quote.Locale(f1.LinkTarget ?? "")} differ\n");
            return Different;
        }

        if (!topLevel && f0.Kind != FileKind.Regular && f0.Kind != FileKind.Stdin)
            return Success;

        if (opt.FilesCanBeTreatedAsBinary
            && f0.Kind == FileKind.Regular && f1.Kind == FileKind.Regular
            && f0.Size != f1.Size && f0.Size >= 0 && f1.Size >= 0)
        {
            s.Message($"Files {Label(opt, 0, f0)} and {Label(opt, 1, f1)} differ\n");
            return Different;
        }

        int result = Diff2Files(s, f0, f1, !topLevel);
        if (result == Success && opt.ReportIdenticalFiles && !f0.IsDirectory)
            ReportIdentical(s, f0, f1);
        return result;
    }

    private static void ReportIdentical(Session s, FileData f0, FileData f1)
    {
        s.Message($"Files {Label(s.Opt, 0, f0)} and {Label(s.Opt, 1, f1)} are identical\n");
    }

    private static string Label(DiffOptions opt, int f, FileData file)
        => opt.FileLabel[f] ?? Quote.Shell(file.Name);

    private static string TypeName(FileData f) => f.Kind switch
    {
        FileKind.Directory => "directory",
        FileKind.Regular => f.Size == 0 ? "regular empty file" : "regular file",
        FileKind.Stdin => "regular file",
        FileKind.Symlink => "symbolic link",
        FileKind.CharacterSpecial => "character special file",
        FileKind.BlockSpecial => "block special file",
        FileKind.Fifo => "fifo",
        FileKind.Socket => "socket",
        _ => "regular file",
    };

    private static bool SameFileKind(FileKind a, FileKind b)
    {
        if (a == b)
            return true;
        return (a == FileKind.Stdin && b == FileKind.Regular)
            || (a == FileKind.Regular && b == FileKind.Stdin);
    }

    private static bool SameFile(Session s, FileData a, FileData b, bool topLevel)
    {
        if (a.Kind == FileKind.Stdin && b.Kind == FileKind.Stdin) return true;
        if (a.Kind != b.Kind || a.Kind == FileKind.Stdin) return false;
        if (a.FullPath.Length == 0 || b.FullPath.Length == 0) return false;

        if (a.Size != b.Size || a.LastWriteUtc != b.LastWriteUtc) return false;

        bool followFinal = a.Kind != FileKind.Symlink;
        return FileSystem.SamePath(RealPath(s, a, 0, topLevel, followFinal),
                                     RealPath(s, b, 1, topLevel, followFinal));
    }

    /// <summary>
    /// In a directory walk the parent is already resolved, so only a link in
    /// the entry itself needs resolving.
    /// </summary>
    private static string? RealPath(Session s, FileData f, int side, bool topLevel,
                                    bool followFinal)
    {
        List<string?> stack = s.DirectoryStack[side];
        if (topLevel || stack.Count == 0 || stack[^1] is not string parent)
            return FileSystem.RealPath(f.FullPath, followFinal);

        string entry = FileSystem.Join(parent, FileSystem.FileName(f.FullPath));
        if (followFinal && FileSystem.IsLink(entry))
            return FileSystem.RealPath(entry);
        return entry;
    }

    internal static int DiffDirs(Session s, FileData d0, FileData d1, bool topLevel)
    {
        var dirs = new[] { d0, d1 };
        var real = new string?[2];
        var loop = new bool[2];
        for (int i = 0; i < 2; i++)
        {
            if (dirs[i].NonexistentOriginal || !dirs[i].Exists)
            {
                loop[i] = true;
                continue;
            }
            real[i] = FileSystem.RealPath(dirs[i].Name);
            string? path = real[i];
            loop[i] = path != null
                      && s.DirectoryStack[i].Exists(p => FileSystem.SamePath(p, path));
        }

        if (loop[0] && loop[1])
        {
            var named = dirs[dirs[0].NonexistentOriginal || !dirs[0].Exists ? 1 : 0];
            s.Error($"{s.ProgramName}: {Quote.Shell(named.Name)}: recursive directory loop\n");
            return Trouble;
        }

        s.DirectoryStack[0].Add(real[0]);
        s.DirectoryStack[1].Add(real[1]);
        try
        {
            return DiffDirEntries(s, d0, d1, topLevel);
        }
        finally
        {
            s.DirectoryStack[0].RemoveAt(s.DirectoryStack[0].Count - 1);
            s.DirectoryStack[1].RemoveAt(s.DirectoryStack[1].Count - 1);
        }
    }

    private static int DiffDirEntries(Session s, FileData d0, FileData d1, bool topLevel)
    {
        var opt = s.Opt;
        string? startFile = topLevel ? opt.StartingFile : null;
        string[]? names0 = ReadDirectory(s, d0, startFile);
        string[]? names1 = ReadDirectory(s, d1, startFile);
        if (names0 == null || names1 == null)
            return Trouble;

        // GNU sorts directory names with compare_names (strcoll, or
        // mbscasecmp with --ignore-file-name-case). Equal names keep the
        // directory's own order because qsort is stable.
        IComparer<string> comparer = opt.IgnoreFileNameCase
            ? LocaleCaseNameComparer.Instance
            : LocaleNameComparer.Instance;
        names0 = names0.OrderBy(n => n, comparer).ToArray();
        names1 = names1.OrderBy(n => n, comparer).ToArray();

        int val = Success;
        int i0 = 0, i1 = 0;

        while (i0 < names0.Length || i1 < names1.Length)
        {
            int order;
            if (i0 >= names0.Length) order = 1;
            else if (i1 >= names1.Length) order = -1;
            else order = CompareMergeNames(opt, names0[i0], names1[i1]);

            if (order == 0 && opt.IgnoreFileNameCase)
                PreferExactCaseMatch(opt, names0, ref i0, names1, ref i1);

            string? n0 = order > 0 ? null : names0[i0];
            string? n1 = order < 0 ? null : names1[i1];
            if (order <= 0) i0++;
            if (order >= 0) i1++;

            string? p0 = n0 == null ? null : JoinName(d0.Name, n0);
            string? p1 = n1 == null ? null : JoinName(d1.Name, n1);

            int v = CompareFiles(s, p0, p1, new[] { d0.Name, d1.Name }, false);
            if (val < v) val = v;
        }

        return val;
    }

    private static string JoinName(string dir, string name)
        => dir.EndsWith("/", StringComparison.Ordinal) || dir.EndsWith("\\", StringComparison.Ordinal)
            ? dir + name
            : dir + "/" + name;

    private static string[]? ReadDirectory(Session s, FileData dir, string? startFile)
    {
        if (dir.NonexistentOriginal || !dir.Exists) return Array.Empty<string>();

        FileResult<string[]> entries = FileSystem.ListDirectory(dir.Name);
        if (!entries.Ok)
        {
            s.Error($"{s.ProgramName}: {Quote.Shell(dir.Name)}: {entries.Error.Message}\n");
            return null;
        }

        var result = new List<string>();
        foreach (string name in entries.Value)
        {
            if (startFile != null
                && CompareNamesForStart(s.Opt, name, startFile) < 0) continue;
            if (IsExcluded(s.Opt, name)) continue;
            result.Add(name);
        }
        return result.ToArray();
    }

    private static bool IsExcluded(DiffOptions opt, string name)
    {
        foreach ((string pattern, bool ignoreCase) in opt.ExcludePatterns)
        {
            if (GlobMatch(pattern, name, ignoreCase)) return true;
        }
        return false;
    }

    private static bool GlobMatch(string pattern, string text, bool ignoreCase)
    {
        int p = 0, t = 0;
        int starP = -1, starT = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length)
            {
                if (pattern[p] == '*')
                {
                    starP = p++;
                    starT = t;
                    continue;
                }
                if (MatchAtom(pattern, ref p, text[t], ignoreCase))
                {
                    t++;
                    continue;
                }
            }
            if (starP >= 0)
            {
                p = starP + 1;
                t = ++starT;
                continue;
            }
            return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    // One fnmatch atom: a literal, '?', an escape, or a bracket expression.
    private static bool MatchAtom(string pattern, ref int p, char c, bool ignoreCase)
    {
        char Fold(char x) => ignoreCase ? char.ToLowerInvariant(x) : x;

        if (pattern[p] == '\\')
        {
            if (p + 1 >= pattern.Length)
            {
                // fnmatch treats a trailing backslash as a literal one.
                if (Fold('\\') != Fold(c))
                    return false;
                p++;
                return true;
            }
            if (Fold(pattern[p + 1]) != Fold(c))
                return false;
            p += 2;
            return true;
        }

        if (pattern[p] == '?')
        {
            p++;
            return true;
        }

        if (pattern[p] == '[')
        {
            int end = FindBracketEnd(pattern, p);
            if (end < 0)
            {
                // An unmatched '[' is an ordinary character.
                if (Fold('[') != Fold(c))
                    return false;
                p++;
                return true;
            }
            if (!MatchBracket(pattern, p, end, c, ignoreCase))
                return false;
            p = end + 1;
            return true;
        }

        if (Fold(pattern[p]) != Fold(c))
            return false;
        p++;
        return true;
    }

    // Index of the ']' that closes the bracket expression starting at START,
    // or -1. A ']' first in the list, escaped characters and [:class:] names
    // do not close it. The scan follows fnmatch's item parsing: a range reads
    // its high endpoint even when that endpoint is '[', so a class name after
    // a range hyphen does not get special treatment.
    private static int FindBracketEnd(string pattern, int start)
    {
        int k = start + 1;
        if (k < pattern.Length && pattern[k] is '!' or '^')
            k++;
        if (k < pattern.Length && pattern[k] == ']')
            k++;

        while (k < pattern.Length)
        {
            if (pattern[k] == ']')
                return k;

            if (pattern[k] == '[' && k + 1 < pattern.Length && pattern[k + 1] == ':')
            {
                int close = pattern.IndexOf(":]", k + 2, StringComparison.Ordinal);
                if (close >= 0)
                {
                    k = close + 2;
                    continue;
                }
            }

            if (pattern[k] == '\\' && k + 1 < pattern.Length)
                k++;
            k++;

            if (k + 1 < pattern.Length && pattern[k] == '-' && pattern[k + 1] != ']')
            {
                k++;
                if (pattern[k] == '\\' && k + 1 < pattern.Length)
                    k++;
                k++;
            }
        }
        return -1;
    }

    private static bool MatchBracket(string pattern, int start, int end, char c, bool ignoreCase)
    {
        char Fold(char x) => ignoreCase ? char.ToLowerInvariant(x) : x;

        bool neg = pattern[start + 1] is '!' or '^';
        int k = start + 1 + (neg ? 1 : 0);
        bool hit = false;

        while (k < end)
        {
            if (pattern[k] == '[' && k + 1 < end && pattern[k + 1] == ':')
            {
                int close = pattern.IndexOf(":]", k + 2, StringComparison.Ordinal);
                if (close >= 0 && close <= end)
                {
                    // fnmatch stops parsing at an unknown class name. A
                    // match already found still counts in a plain bracket;
                    // a negated bracket matches nothing.
                    bool? inClass = ClassMatches(pattern[(k + 2)..close], c);
                    if (inClass is null)
                        return hit && !neg;
                    if (inClass.Value)
                        hit = true;
                    k = close + 2;
                    continue;
                }
            }

            // A leading ']' is read here as a literal; either end of a range
            // may be escaped, as in fnmatch.
            char lo = ReadBracketChar(pattern, ref k, end);
            char hi = lo;
            if (k + 1 < end && pattern[k] == '-')
            {
                k++;
                hi = ReadBracketChar(pattern, ref k, end);
            }
            if (Fold(lo) <= Fold(c) && Fold(c) <= Fold(hi))
                hit = true;
        }

        return hit != neg;
    }

    private static char ReadBracketChar(string pattern, ref int k, int end)
    {
        if (pattern[k] == '\\' && k + 1 < end)
            k++;
        return pattern[k++];
    }

    // The names fnmatch accepts in [:name:]; null for an unknown name.
    // FNM_CASEFOLD folds literal characters but not class tests, so
    // --ignore-file-name-case leaves [[:lower:]] and [[:upper:]] exact.
    private static bool? ClassMatches(string name, char c)
    {
        return name switch
        {
            "alnum" => char.IsLetterOrDigit(c),
            "alpha" => char.IsLetter(c),
            "blank" => c is ' ' or '\t',
            "cntrl" => char.IsControl(c),
            "digit" => char.IsDigit(c),
            "graph" => !char.IsWhiteSpace(c) && !char.IsControl(c),
            "lower" => char.IsLower(c),
            "print" => !char.IsControl(c),
            "punct" => char.IsPunctuation(c) || char.IsSymbol(c),
            "space" => char.IsWhiteSpace(c),
            "upper" => char.IsUpper(c),
            "xdigit" => char.IsAsciiHexDigit(c),
            _ => null,
        };
    }

    // dir.c compares directory names with compare_names, which ignores case
    // without a raw-order tiebreak; compare_names_for_qsort uses the same.
    private static int CompareMergeNames(DiffOptions opt, string a, string b)
        => opt.IgnoreFileNameCase
            ? Locale.CompareCase(a, b)
            : Locale.CompareNames(a, b);

    /// <summary>
    /// Names reach GNU as UTF-8 bytes and directory order is strcmp/strcoll
    /// byte order, not UTF-16 code-unit order (astral characters sort after
    /// the BMP private-use area).
    /// </summary>
    private static int CompareUtf8(string a, string b)
    {
        byte[] ba = System.Text.Encoding.UTF8.GetBytes(a);
        byte[] bb = System.Text.Encoding.UTF8.GetBytes(b);
        return ba.AsSpan().SequenceCompareTo(bb);
    }

    /// <summary>
    /// dir.c's "Prefer a file_name_cmp match if available": when both heads
    /// compare equal ignoring case but differ in raw bytes, look ahead in the
    /// raw-lesser list for an exact-case match and move it to the front.
    /// </summary>
    private static void PreferExactCaseMatch(
        DiffOptions opt, string[] names0, ref int i0, string[] names1, ref int i1)
    {
        int rawOrder = CompareUtf8(names0[i0], names1[i1]);
        if (rawOrder == 0)
            return;

        if (rawOrder < 0)
            SwapExactMatch(opt, names0, i0, names1[i1]);
        else
            SwapExactMatch(opt, names1, i1, names0[i0]);
    }

    private static void SwapExactMatch(DiffOptions opt, string[] names, int index,
                                       string greaterName)
    {
        for (int p = index + 1; p < names.Length; p++)
        {
            if (CompareMergeNames(opt, names[p], greaterName) != 0)
                return;
            int c = CompareUtf8(names[p], greaterName);
            if (c < 0)
                continue;
            if (c == 0)
            {
                string match = names[p];
                Array.Copy(names, index, names, index + 1, p - index);
                names[index] = match;
            }
            return;
        }
    }

    // dir.c filters the starting file with compare_names alone; mbscasecmp
    // reports 0 for names that differ only in case, so they must not be
    // skipped.  The raw-order tiebreak is only for sorting.
    private static int CompareNamesForStart(DiffOptions opt, string a, string b)
        => opt.IgnoreFileNameCase
            ? Locale.CompareCase(a, b)
            : Locale.CompareNames(a, b);

    private sealed class LocaleNameComparer : IComparer<string>
    {
        public static readonly LocaleNameComparer Instance = new();

        public int Compare(string? a, string? b) => Locale.CompareNames(a!, b!);
    }

    private sealed class LocaleCaseNameComparer : IComparer<string>
    {
        public static readonly LocaleCaseNameComparer Instance = new();

        public int Compare(string? a, string? b) => Locale.CompareCase(a!, b!);
    }

    internal static int Diff2Files(Session s, FileData f0, FileData f1, bool recursive)
    {
        if (!s.Opt.Paginate)
            return Diff2FilesCore(s, f0, f1, recursive);

        // -l: GNU pipes each pair's output through a fresh "pr -h NAME".
        // Capture it, then paginate it to the real output stream.
        Output saved = s.Out;
        var buffer = new MemoryStream();
        s.Out = new Output(buffer);
        try
        {
            return Diff2FilesCore(s, f0, f1, recursive);
        }
        finally
        {
            s.Out.Flush();
            s.Out = saved;
            Paginator.Write(saved, buffer.ToArray(), s.PaginateHeader, s.PaginateTime);
        }
    }

    private static int Diff2FilesCore(Session s, FileData f0, FileData f1, bool recursive)
    {
        var opt = s.Opt;
        var files = new[] { f0, f1 };
        var comparison = new Comparison { File = files };
        if (recursive) comparison.Parent = new Comparison();
        s.Curr = comparison;
        s.OutputStarted = false;

        int changes;

        if (!LoadInputs(s, files))
            return Trouble;

        if (Io.ReadFiles(s, files, opt.FilesCanBeTreatedAsBinary))
        {
            changes = BinaryChanges(files);
            BrieflyReport(s, changes, files);
            return changes;
        }

        f0.AllocateChanged();
        f1.AllocateChanged();

        Analyze.DiscardConfusingLines(s, files);
        Analyze.Compare(s, files);
        Analyze.ShiftBoundaries(s, files);

        Change? script = opt.Style == OutputStyle.Ed
            ? Analyze.BuildReverseScript(files)
            : Analyze.BuildScript(files);

        if (opt.IgnoreBlankLines || s.HasIgnoreRegexp)
        {
            changes = 0;
            for (Change? next = script; next != null && changes == 0;)
            {
                Change thisHunk = next;
                Change end = OutputRoutines.FindChange(next);
                next = end.Link;
                end.Link = null;
                if (OutputRoutines.AnalyzeHunk(s, thisHunk, out _, out _, out _, out _)
                    != Changes.Unchanged)
                    changes = 1;
                end.Link = next;
            }
        }
        else
        {
            changes = script != null ? 1 : 0;
        }

        if (opt.Brief)
        {
            BrieflyReport(s, changes, files);
        }
        else if (changes != 0 || !opt.NoDiffMeansNoOutput)
        {
            SetupOutput(s, files);
            switch (opt.Style)
            {
                case OutputStyle.Context:
                    OutputRoutines.PrintContextScript(s, script, false);
                    break;
                case OutputStyle.Unified:
                    OutputRoutines.PrintContextScript(s, script, true);
                    break;
                case OutputStyle.Ed:
                    OutputRoutines.PrintEdScript(s, script);
                    break;
                case OutputStyle.ForwardEd:
                    OutputRoutines.PrintForwardEdScript(s, script);
                    break;
                case OutputStyle.Rcs:
                    OutputRoutines.PrintRcsScript(s, script);
                    break;
                case OutputStyle.Ifdef:
                    IfdefOutput.PrintScript(s, script);
                    break;
                case OutputStyle.Sdiff:
                    SdiffOutput.PrintScript(s, script);
                    break;
                case OutputStyle.Normal:
                default:
                    OutputRoutines.PrintNormalScript(s, script);
                    break;
            }
            s.Out.Flush();
        }

        if (!opt.RobustOutputStyle)
        {
            for (int f = 0; f < 2; f++)
            {
                if (files[f].MissingNewline)
                {
                    string name = opt.FileLabel[f] ?? Quote.Shell(files[f].Name);
                    // GNU's error() always appends a newline, and this
                    // message's format string already ends with one.
                    s.Error($"{s.ProgramName}: {name}: No newline at end of file\n\n");
                    changes = 2;
                }
            }
        }

        return changes;
    }

    private static bool LoadInputs(Session s, FileData[] files)
    {
        bool ok = true;
        for (int f = 0; f < 2; f++)
        {
            var file = files[f];
            if (f == 1 && Io.SameDesc(files[0], file))
                break;
            FileLoader.Load(s, file);
            if (file.HadError)
            {
                s.Error($"{s.ProgramName}: {Quote.Shell(file.Name)}: {file.Error!.Message}\n");
                ok = false;
            }
        }
        return ok;
    }

    private static void SetupOutput(Session s, FileData[] files)
    {
        s.CurrentName[0] = s.Opt.FileLabel[0] ?? files[0].Name;
        s.CurrentName[1] = s.Opt.FileLabel[1] ?? files[1].Name;
        s.CurrentlyRecursive = s.Curr.Parent != null;
        s.OutputStarted = false;
        s.PaginateHeader = "";
        s.PaginateStampSet = false;
    }

    private static int BinaryChanges(FileData[] files)
    {
        var f0 = files[0];
        var f1 = files[1];

        if (f0.Size != f1.Size && f0.Size >= 0 && f1.Size >= 0
            && (f0.Desc < 0 || f0.Kind == FileKind.Regular)
            && (f1.Desc < 0 || f1.Kind == FileKind.Regular))
            return 1;

        if (Io.SameDesc(f0, f1))
            return 0;

        ReadOnlySpan<byte> a = f0.Buffer.AsSpan(0, f0.Buffered);
        ReadOnlySpan<byte> b = f1.Buffer.AsSpan(0, f1.Buffered);
        return a.SequenceEqual(b) ? 0 : 1;
    }

    private static void BrieflyReport(Session s, int changes, FileData[] files)
    {
        if (changes == 0) return;
        string fmt = s.Opt.Brief
            ? "Files {0} and {1} differ\n"
            : "Binary files {0} and {1} differ\n";
        s.Message(string.Format(fmt,
            s.Opt.FileLabel[0] ?? Quote.Shell(files[0].Name),
            s.Opt.FileLabel[1] ?? Quote.Shell(files[1].Name)));
    }
}

/// <summary>Raised by <see cref="DiffEngine.Diff2Files(string,string,OutputStyle,HostSettings)"/>
/// and <see cref="DiffEngine.Diff2Streams(Stream,Stream,Stream,OutputStyle,HostSettings)"/>
/// when diff reports trouble (exit code 2).</summary>
public sealed class DiffException : Exception
{
    /// <summary>The exit status of diff.</summary>
    public int ExitCode { get; }

    /// <summary>The text diff wrote to standard error.</summary>
    public string Errors { get; }

    /// <summary>Creates the exception for EXITCODE and ERRORS.</summary>
    public DiffException(int exitCode, string errors)
        : base(errors.TrimEnd())
    {
        ExitCode = exitCode;
        Errors = errors;
    }
}
