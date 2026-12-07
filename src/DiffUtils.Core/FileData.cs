// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils;

/// <summary>The type of a file.</summary>
public enum FileKind
{
    /// <summary>No file: the other side of a directory comparison.</summary>
    Nonexistent,
    /// <summary>A regular file.</summary>
    Regular,
    /// <summary>A directory.</summary>
    Directory,
    /// <summary>Standard input, named "-".</summary>
    Stdin,
    /// <summary>A symbolic link that is not followed.</summary>
    Symlink,
    /// <summary>A character device, such as /dev/null.</summary>
    CharacterSpecial,
    /// <summary>A block device.</summary>
    BlockSpecial,
    /// <summary>A named or unnamed pipe.</summary>
    Fifo,
    /// <summary>A socket.</summary>
    Socket,
    /// <summary>Any other type.</summary>
    Other,
}

/// <summary>
/// One input file, mirroring GNU diff's struct file_data.
/// All line numbers are internal: they count from zero at the first line
/// after the common prefix.
/// </summary>
internal sealed class FileData
{
    public string Name = "";
    public FileKind Kind = FileKind.Nonexistent;
    public bool IsStdin => Kind == FileKind.Stdin;
    public bool IsDirectory => Kind == FileKind.Directory;
    public bool IsSymlink => Kind == FileKind.Symlink;
    public bool Exists => Kind != FileKind.Nonexistent;
    /// <summary>
    /// The path itself does not exist; Kind and Size were inherited from the
    /// other side by -N/-P (GNU copies filetype and st_mode).
    /// </summary>
    public bool NonexistentOriginal;

    public long Size = -1;
    public DateTime LastWriteUtc = DateTime.UnixEpoch;
    public string? LinkTarget;
    public string FullPath = "";
    public bool HadError;
    public FileError? Error;
    public int Desc = -1; // -1 nonexistent, 0 stdin, >=1 open file; equal values mean one file
    public bool Loaded;

    /// <summary>Prepared text: original bytes plus an appended newline if needed.</summary>
    public byte[] Buffer = Array.Empty<byte>();
    /// <summary>Buffer carries at least 16 zero bytes past Buffered.</summary>
    public bool BufferPadded;
    public int Buffered;
    public bool MissingNewline;

    /// <summary>Offsets of line starts.  Indexed by internal line number minus LinbufBase.</summary>
    public int[] Linbuf = Array.Empty<int>();
    public int LinbufBase;

    public int PrefixLines;
    public int BufferedLines;
    public int ValidLines;
    public int PrefixEnd;
    public int SuffixBegin;

    public int[] Equivs = Array.Empty<int>();
    public int[] Undiscarded = Array.Empty<int>();
    public int[] RealIndexes = Array.Empty<int>();
    public int NondiscardedLines;
    public int EquivMax;

    /// <summary>changed[-1 .. BufferedLines], stored at index +1.</summary>
    public bool[] ChangedStorage = Array.Empty<bool>();

    public bool GetChanged(long i) => ChangedStorage[(int)i + 1];
    public void SetChanged(long i, bool value) => ChangedStorage[(int)i + 1] = value;

    public int LineStart(long i) => Linbuf[(int)(i - LinbufBase)];
    public int LineLimit(long i) => Linbuf[(int)(i + 1 - LinbufBase)];

    public ReadOnlySpan<byte> LineSpan(long i)
    {
        int a = LineStart(i);
        int b = LineLimit(i);
        return new ReadOnlySpan<byte>(Buffer, a, b - a);
    }

    public long TranslateLineNumber(long i) => i + PrefixLines + 1;

    public void TranslateRange(long a, long b, out long ta, out long tb)
    {
        ta = TranslateLineNumber(a - 1) + 1;
        tb = TranslateLineNumber(b + 1) - 1;
    }

    /// <summary>Number of lines in the whole prepared buffer.</summary>
    public int TotalLines => Linbuf.Length - 1;

    public void AllocateChanged()
    {
        ChangedStorage = new bool[BufferedLines + 2];
    }
}
