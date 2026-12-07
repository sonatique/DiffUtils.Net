// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils.Hosting;

/// <summary>The file system of the machine, through System.IO.</summary>
public sealed class SystemFileSystem : IFileSystem
{
    /// <summary>The shared instance.</summary>
    public static SystemFileSystem Instance { get; } = new();

    private const string DevNull = "/dev/null";

    // MSYS provides this device; Windows has no such path.
    private static bool IsDevice(string path, string device) =>
        OperatingSystem.IsWindows() && path == device;

    // Cygwin reports the current time, in whole seconds, as a device's mtime.
    private static DateTime DeviceTime()
    {
        DateTime now = Host.Settings.Clock.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    /// <inheritdoc/>
    public FileResult<FileStatus> Status(string path, bool followLinks)
    {
        if (IsDevice(path, DevNull))
            return new FileStatus(FileKind.CharacterSpecial, 0, DeviceTime());

        try
        {
            // A path that ends in a separator but names a regular file is
            // ENOTDIR, e.g. "diff file/ other". FileInfo ignores the separator.
            if (Path.EndsInDirectorySeparator(path) && !Directory.Exists(path))
            {
                string trimmed = path.TrimEnd(Path.DirectorySeparatorChar,
                                              Path.AltDirectorySeparatorChar);
                return trimmed.Length != 0 && File.Exists(trimmed)
                    ? new FileError(FileErrorKind.NotDirectory, "Not a directory")
                    : FileError.NotFound;
            }

            if (!followLinks && IsReparsePoint(path))
            {
                var linkInfo = new FileInfo(path);
                return new FileStatus(FileKind.Symlink,
                    linkInfo.Exists ? linkInfo.Length : 0,
                    linkInfo.LastWriteTimeUtc, ReadLinkTarget(path));
            }

            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                    return new FileStatus(FileKind.Regular, info.Length, info.LastWriteTimeUtc);
            }
            catch (ArgumentException)
            {
                // Fall through to the nonexistent path diagnostics.
            }

            if (Directory.Exists(path))
                return new FileStatus(FileKind.Directory, -1,
                    new DirectoryInfo(path).LastWriteTimeUtc);

            // A broken symbolic link still exists as a link.
            if (!followLinks && ReadLinkTarget(path) is { } target)
                return new FileStatus(FileKind.Symlink, 0, DateTime.UnixEpoch, target);

            return FileError.NotFound;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Error(ex);
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadLinkTarget(string path)
    {
        try
        {
            // The target as stored in the link, not resolved to a full path.
            // GNU compares and prints the stored text.
            return new FileInfo(path).LinkTarget;
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public FileResult<Stream> OpenRead(string path)
    {
        if (IsDevice(path, DevNull))
            return Stream.Null;

        try
        {
            return new ErrorStream(new FileStream(path, FileMode.Open, FileAccess.Read,
                                                  FileShare.ReadWrite, 1,
                                                  FileOptions.SequentialScan));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Error(ex);
        }
    }

    /// <inheritdoc/>
    public Stream OpenStandardInput() =>
        new NonClosingStream(new ErrorStream(Console.OpenStandardInput()));

    /// <inheritdoc/>
    public FileResult<Stream> OpenWrite(string path)
    {
        if (IsDevice(path, DevNull))
            return Stream.Null;

        try
        {
            if (Directory.Exists(path))
                return new FileError(FileErrorKind.IsDirectory, "Is a directory");
            return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Error(ex);
        }
    }

    /// <inheritdoc/>
    public FileResult<(string Path, Stream Stream)> CreateTemporaryFile(string prefix)
    {
        string dir = Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath();
        if (dir.Length != 0 && dir[^1] is not ('/' or '\\'))
            dir += Path.DirectorySeparatorChar;

        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        for (int attempt = 0; ; attempt++)
        {
            var name = new System.Text.StringBuilder(dir).Append(prefix);
            for (int i = 0; i < 6; i++)
                name.Append(alphabet[Random.Shared.Next(alphabet.Length)]);

            string path = name.ToString();
            try
            {
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.Read,
                };
                // mkstemp creates private files; .NET's default is 0666 & ~umask.
                if (!OperatingSystem.IsWindows())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                return (path, new FileStream(path, options));
            }
            catch (IOException) when (attempt < 100 && File.Exists(path))
            {
                // Another file has this name: try another.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ErrorText.Error(ex);
            }
        }
    }

    /// <inheritdoc/>
    public void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <inheritdoc/>
    public FileResult<string[]> ListDirectory(string path)
    {
        try
        {
            var names = new List<string>();
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                string name = Path.GetFileName(entry);
                if (name is not ("." or ".."))
                    names.Add(name);
            }
            return names.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Error(ex);
        }
    }

    /// <inheritdoc/>
    public string? RealPath(string path, bool followFinal = true)
        => FileIdentity.RealPath(path, followFinal);

    /// <inheritdoc/>
    public bool IsLink(string path) => FileIdentity.IsLink(path);

    /// <inheritdoc/>
    public bool SamePath(string? a, string? b) => FileIdentity.SamePath(a, b);

    /// <inheritdoc/>
    public string FileName(string path) => Path.GetFileName(path);

    /// <inheritdoc/>
    public string Join(string directory, string name) => Path.Join(directory, name);

    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
            => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override int ReadByte() => inner.ReadByte();

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        // Standard input belongs to the process, not to one command.
        protected override void Dispose(bool disposing) { }
    }

    private sealed class ErrorStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                return inner.Read(buffer, offset, count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new FileErrorException(ErrorText.Error(ex));
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
