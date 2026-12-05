using System.Text;

namespace DiffUtils;

public static class FileLoader
{
    /// <summary>Desc of every existing, non-stdin file after a probe.</summary>
    public const int OpenDesc = 1;

    public static int MaxInputSize => Array.MaxLength - 16;

    public static FileData Probe(string name, bool noDereference)
    {
        var f = new FileData { Name = name, FullPath = name };

        if (name == "-")
        {
            f.Kind = FileKind.Stdin;
            f.Desc = 0;
            f.Size = -1;
            f.LastWriteUtc = DateTime.UtcNow;
            return f;
        }

        try
        {
            if (noDereference && IsReparsePoint(name))
            {
                f.Kind = FileKind.Symlink;
                f.Desc = OpenDesc;
                f.LinkTarget = ReadLinkTarget(name);
                var linkInfo = new FileInfo(name);
                f.LastWriteUtc = linkInfo.LastWriteTimeUtc;
                f.Size = linkInfo.Exists ? linkInfo.Length : 0;
                return f;
            }

            try
            {
                var info = new FileInfo(name);
                if (info.Exists)
                {
                    f.Kind = FileKind.Regular;
                    f.Desc = OpenDesc;
                    f.LastWriteUtc = info.LastWriteTimeUtc;
                    f.Size = info.Length;
                    return f;
                }
            }
            catch (ArgumentException)
            {
                // Fall through to the nonexistent path diagnostics.
            }

            if (Directory.Exists(name))
            {
                f.Kind = FileKind.Directory;
                f.Desc = OpenDesc;
                var di = new DirectoryInfo(name);
                f.LastWriteUtc = di.LastWriteTimeUtc;
                f.Size = -1;
                return f;
            }

            // Broken symlink with --no-dereference still exists as a link.
            if (noDereference)
            {
                string? target = ReadLinkTarget(name);
                if (target != null)
                {
                    f.Kind = FileKind.Symlink;
                    f.Desc = OpenDesc;
                    f.LinkTarget = target;
                    f.LastWriteUtc = DateTime.UnixEpoch;
                    f.Size = 0;
                    return f;
                }
            }

            f.Kind = FileKind.Nonexistent;
            f.Desc = -1;
            f.Size = 0;
            f.ErrorMessage = "No such file or directory";

            // A path that ends in a separator but names a regular file is
            // ENOTDIR, e.g. "diff file/ other".
            if (Path.EndsInDirectorySeparator(name))
            {
                string trimmed = name.TrimEnd(Path.DirectorySeparatorChar,
                                              Path.AltDirectorySeparatorChar);
                if (trimmed.Length != 0 && File.Exists(trimmed))
                    f.ErrorMessage = "Not a directory";
            }
        }
        catch (UnauthorizedAccessException)
        {
            f.Kind = FileKind.Nonexistent;
            f.Desc = -1;
            f.Size = 0;
            f.ErrorMessage = "Permission denied";
        }
        catch (IOException ex)
        {
            f.Kind = FileKind.Nonexistent;
            f.Desc = -1;
            f.Size = 0;
            f.ErrorMessage = ErrorText.Describe(ex);
        }

        return f;
    }

    private static bool IsReparsePoint(string name)
    {
        try
        {
            return (File.GetAttributes(name) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadLinkTarget(string name)
    {
        try
        {
            var target = File.ResolveLinkTarget(name, returnFinalTarget: false);
            return target?.FullName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the file into a padded buffer. A failure sets HadError and
    /// ErrorMessage and leaves the buffer empty; the caller reports it.
    /// </summary>
    public static void Load(Session s, FileData f)
    {
        if (f.Loaded) return;
        f.Loaded = true;

        if (f.Kind == FileKind.Nonexistent || f.NonexistentOriginal)
        {
            f.Buffer = Array.Empty<byte>();
            return;
        }

        if (f.Kind == FileKind.Directory)
        {
            f.Buffer = Array.Empty<byte>();
            return;
        }

        if (f.Kind == FileKind.Symlink)
        {
            f.Buffer = Encoding.UTF8.GetBytes(f.LinkTarget ?? "");
            return;
        }

        try
        {
            if (f.Kind == FileKind.Stdin)
            {
                if (s.StdinBuffer == null)
                {
                    using Stream stdin = Console.OpenStandardInput();
                    s.StdinBuffer = ReadPadded(stdin, out s.StdinLength);
                }
                SetPadded(f, s.StdinBuffer, s.StdinLength);
                return;
            }

            using var stream = new FileStream(f.Name, FileMode.Open, FileAccess.Read,
                                              FileShare.Read, 1,
                                              FileOptions.SequentialScan);
            byte[] buffer = ReadPadded(stream, out int length);
            SetPadded(f, buffer, length);
            f.Size = length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or OutOfMemoryException)
        {
            f.HadError = true;
            f.ErrorMessage = ErrorText.Describe(ex);
            f.Buffer = Array.Empty<byte>();
            f.Buffered = 0;
            f.BufferPadded = false;
        }
    }

    private static void SetPadded(FileData f, byte[] buffer, int length)
    {
        f.Buffer = buffer;
        f.Buffered = length;
        f.BufferPadded = true;
    }

    /// <summary>
    /// Reads STREAM to the end into a buffer with at least 16 zero bytes
    /// after the data, so PrepareText does not need to copy it.
    /// </summary>
    public static byte[] ReadPadded(Stream stream, out int length)
    {
        long expected = -1;
        if (stream.CanSeek)
        {
            try
            {
                expected = Math.Max(0, stream.Length - stream.Position);
            }
            catch (NotSupportedException)
            {
            }
            catch (IOException)
            {
                // Character devices and similar report no usable length.
            }
        }

        if (expected > MaxInputSize)
            throw new FileTooLargeException();

        byte[] buffer = new byte[(expected > 0 ? (int)expected : 64 * 1024) + 16];
        byte[] probe = new byte[1];
        int used = 0;
        while (true)
        {
            if (buffer.Length - used <= 16)
            {
                if (stream.Read(probe, 0, 1) <= 0)
                    break;
                if (buffer.Length - 16 >= MaxInputSize)
                    throw new FileTooLargeException();
                long grown = Math.Min((long)MaxInputSize + 16, (long)buffer.Length * 2);
                Array.Resize(ref buffer, (int)grown);
                buffer[used++] = probe[0];
                continue;
            }

            int n = stream.Read(buffer, used, buffer.Length - 16 - used);
            if (n <= 0)
                break;
            used += n;
        }

        length = used;
        return buffer;
    }
}

/// <summary>The input does not fit the int-indexed line tables.</summary>
public sealed class FileTooLargeException : IOException
{
    public FileTooLargeException()
        : base(ErrorText.FileTooLarge)
    {
    }
}
