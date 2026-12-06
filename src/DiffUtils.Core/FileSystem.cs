using System.Diagnostics.CodeAnalysis;

namespace DiffUtils;

/// <summary>Why a file operation failed.</summary>
public enum FileErrorKind
{
    NotFound,
    PermissionDenied,
    NotDirectory,
    IsDirectory,
    NameTooLong,
    TooLarge,
    OutOfMemory,
    Io,
    Other,
}

/// <summary>A failed file operation: what went wrong and the text diff prints for it.</summary>
public sealed record FileError(FileErrorKind Kind, string Message)
{
    public static FileError NotFound { get; } = new(FileErrorKind.NotFound, "No such file or directory");
    public static FileError TooLarge { get; } = new(FileErrorKind.TooLarge, "File too large");
    public static FileError OutOfMemory { get; } = new(FileErrorKind.OutOfMemory, "memory exhausted");
}

/// <summary>Thrown by streams of an <see cref="IFileSystem"/> when reading fails.</summary>
public sealed class FileErrorException(FileError error) : IOException(error.Message)
{
    public FileError Error { get; } = error;
}

/// <summary>The outcome of a file operation: a value or an error.</summary>
public readonly struct FileResult<T>
{
    private FileResult(T? value, FileError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public FileError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool Ok => Error is null;

    public static implicit operator FileResult<T>(T value) => new(value, null);

    public static implicit operator FileResult<T>(FileError error) => new(default, error);
}

/// <summary>What a file is, as stat or lstat reports it.</summary>
/// <param name="Size">Length in bytes, or -1 for a directory.</param>
/// <param name="LinkTarget">Target of a symbolic link, when Kind is Symlink.</param>
public sealed record FileStatus(FileKind Kind, long Size, DateTime LastWriteUtc,
                                string? LinkTarget = null);

/// <summary>
/// Everything the library needs from a file system. Path syntax and
/// semantics (separators, case, symbolic links) belong to the implementation.
/// </summary>
public interface IFileSystem
{
    /// <summary>
    /// Status of PATH. With FOLLOWLINKS false a symbolic link, even a broken
    /// one, is reported as a link.
    /// </summary>
    FileResult<FileStatus> Status(string path, bool followLinks);

    /// <summary>Opens PATH for reading. The stream reports read failures as <see cref="FileErrorException"/>.</summary>
    FileResult<Stream> OpenRead(string path);

    /// <summary>Standard input, with the same failure reporting as <see cref="OpenRead"/>.</summary>
    Stream OpenStandardInput();

    /// <summary>Creates or truncates PATH and opens it for writing.</summary>
    FileResult<Stream> OpenWrite(string path);

    /// <summary>
    /// Creates a new empty file whose name starts with PREFIX in the
    /// directory for temporary files, and opens it for writing.
    /// </summary>
    FileResult<(string Path, Stream Stream)> CreateTemporaryFile(string prefix);

    /// <summary>Deletes PATH if it can; failures are ignored.</summary>
    void Delete(string path);

    /// <summary>Names of the entries of a directory, without "." and "..".</summary>
    FileResult<string[]> ListDirectory(string path);

    /// <summary>
    /// PATH with every symbolic link resolved, or null when that fails. With
    /// FOLLOWFINAL false a link in the last component is kept, as lstat does.
    /// </summary>
    string? RealPath(string path, bool followFinal = true);

    bool IsLink(string path);

    /// <summary>True when both paths are non-null and name the same file.</summary>
    bool SamePath(string? a, string? b);

    /// <summary>The last component of PATH.</summary>
    string FileName(string path);

    string Join(string directory, string name);
}

/// <summary>The file system of a host that has not configured one.</summary>
internal sealed class NoFileSystem : IFileSystem
{
    public static NoFileSystem Instance { get; } = new();

    private static InvalidOperationException Missing()
        => new("No file system is configured; set HostSettings.FileSystem.");

    public FileResult<FileStatus> Status(string path, bool followLinks) => throw Missing();
    public FileResult<Stream> OpenRead(string path) => throw Missing();
    public Stream OpenStandardInput() => throw Missing();
    public FileResult<Stream> OpenWrite(string path) => throw Missing();
    public FileResult<(string Path, Stream Stream)> CreateTemporaryFile(string prefix) => throw Missing();
    public void Delete(string path) => throw Missing();
    public FileResult<string[]> ListDirectory(string path) => throw Missing();
    public string? RealPath(string path, bool followFinal = true) => throw Missing();
    public bool IsLink(string path) => throw Missing();
    public bool SamePath(string? a, string? b) => throw Missing();
    public string FileName(string path) => throw Missing();
    public string Join(string directory, string name) => throw Missing();
}
