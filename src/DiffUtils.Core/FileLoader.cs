using System.Text;

namespace DiffUtils;

public static class FileLoader
{
    private static int _nextDesc = 1;
    private static byte[]? _stdinBytes;
    private static bool _stdinConsumed;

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
                f.Desc = _nextDesc++;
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
                    f.Desc = _nextDesc++;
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
                f.Desc = _nextDesc++;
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
                    f.Desc = _nextDesc++;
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
            f.ErrorMessage = ex.Message;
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

    public static void Load(Session s, FileData f)
    {
        if (f.Loaded) return;
        f.Loaded = true;

        if (f.Kind == FileKind.Nonexistent || f.NonexistentOriginal)
        {
            f.Buffer = Array.Empty<byte>();
            return;
        }

        if (f.Kind == FileKind.Stdin)
        {
            if (!_stdinConsumed)
            {
                using var ms = new MemoryStream();
                Console.OpenStandardInput().CopyTo(ms);
                _stdinBytes = ms.ToArray();
                _stdinConsumed = true;
            }
            f.Buffer = _stdinBytes ?? Array.Empty<byte>();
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
            using var stream = new FileStream(f.Name, FileMode.Open, FileAccess.Read,
                                              FileShare.Read, 1,
                                              FileOptions.SequentialScan);
            long length = stream.Length;
            if (length < int.MaxValue - 16)
            {
                byte[] buffer = new byte[(int)length + 16];
                int off = 0;
                while (off < length)
                {
                    int n = stream.Read(buffer, off, (int)length - off);
                    if (n <= 0)
                        break;
                    off += n;
                }
                f.Buffer = buffer;
                f.Buffered = off;
                f.BufferPadded = true;
                f.Size = off;
            }
            else
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                f.Buffer = ms.ToArray();
                f.Size = f.Buffer.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            f.HadError = true;
            f.ErrorMessage = ex is UnauthorizedAccessException
                ? "Permission denied"
                : ex.Message;
            f.Buffer = Array.Empty<byte>();
        }
    }
}
