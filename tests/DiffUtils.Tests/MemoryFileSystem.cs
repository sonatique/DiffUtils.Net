namespace DiffUtils.Tests;

internal sealed class MemoryFileSystem : IFileSystem
{
    private sealed class Node
    {
        public FileKind Kind;
        public byte[] Data = [];
        public DateTime Time = DateTime.UnixEpoch;
        public FileError? OpenError;
        public FileError? ReadError;
    }

    private byte[] _stdin = [];
    private int _temporaryFiles;

    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal)
    {
        ["/"] = new Node { Kind = FileKind.Directory },
    };

    public MemoryFileSystem File(string path, string text, DateTime? time = null)
        => Bytes(path, System.Text.Encoding.UTF8.GetBytes(text), time);

    public MemoryFileSystem Bytes(string path, byte[] data, DateTime? time = null)
    {
        Parent(path);
        _nodes[path] = new Node
        {
            Kind = FileKind.Regular,
            Data = data,
            Time = time ?? DateTime.UnixEpoch,
        };
        return this;
    }

    public MemoryFileSystem Stdin(string text)
    {
        _stdin = System.Text.Encoding.UTF8.GetBytes(text);
        return this;
    }

    public string? Text(string path)
        => _nodes.TryGetValue(path, out Node? node) && node.Kind == FileKind.Regular
            ? System.Text.Encoding.UTF8.GetString(node.Data)
            : null;

    public MemoryFileSystem Directory(string path)
    {
        Parent(path);
        _nodes.TryAdd(path, new Node { Kind = FileKind.Directory });
        return this;
    }

    public MemoryFileSystem FailOpen(string path, FileError error)
    {
        _nodes[path].OpenError = error;
        return this;
    }

    public MemoryFileSystem FailRead(string path, FileError error)
    {
        _nodes[path].ReadError = error;
        return this;
    }

    private void Parent(string path)
    {
        int slash = path.LastIndexOf('/');
        if (slash > 0)
            Directory(path[..slash]);
    }

    public FileResult<FileStatus> Status(string path, bool followLinks)
    {
        if (!_nodes.TryGetValue(path, out Node? node))
            return FileError.NotFound;
        long size = node.Kind == FileKind.Directory ? -1 : node.Data.Length;
        return new FileStatus(node.Kind, size, node.Time);
    }

    public FileResult<Stream> OpenRead(string path)
    {
        if (!_nodes.TryGetValue(path, out Node? node))
            return FileError.NotFound;
        if (node.OpenError != null)
            return node.OpenError;
        if (node.ReadError != null)
            return new FailingStream(node.ReadError);
        return new MemoryStream(node.Data, writable: false);
    }

    public Stream OpenStandardInput() => new MemoryStream(_stdin, writable: false);

    public FileResult<Stream> OpenWrite(string path)
    {
        if (_nodes.TryGetValue(path, out Node? existing) && existing.Kind == FileKind.Directory)
            return new FileError(FileErrorKind.IsDirectory, "Is a directory");
        Parent(path);
        var node = new Node { Kind = FileKind.Regular };
        _nodes[path] = node;
        return new WriteStream(node);
    }

    public FileResult<(string Path, Stream Stream)> CreateTemporaryFile(string prefix)
    {
        string path = $"/tmp/{prefix}{++_temporaryFiles}";
        FileResult<Stream> opened = OpenWrite(path);
        return (path, opened.Value!);
    }

    public void Delete(string path) => _nodes.Remove(path);

    public FileResult<string[]> ListDirectory(string path)
    {
        if (!_nodes.TryGetValue(path, out Node? node) || node.Kind != FileKind.Directory)
            return FileError.NotFound;
        if (node.OpenError != null)
            return node.OpenError;
        string prefix = path.EndsWith('/') ? path : path + "/";
        return _nodes.Keys
            .Where(k => k.Length > prefix.Length && k.StartsWith(prefix, StringComparison.Ordinal)
                        && k.IndexOf('/', prefix.Length) < 0)
            .Select(k => k[prefix.Length..])
            .ToArray();
    }

    public string? RealPath(string path, bool followFinal = true) => path;

    public bool IsLink(string path) => false;

    public bool SamePath(string? a, string? b) => a != null && b != null && a == b;

    public string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    public string Join(string directory, string name) => directory.TrimEnd('/') + "/" + name;

    private sealed class WriteStream(Node node) : MemoryStream
    {
        public override void Flush() => node.Data = ToArray();

        protected override void Dispose(bool disposing)
        {
            node.Data = ToArray();
            base.Dispose(disposing);
        }
    }

    private sealed class FailingStream(FileError error) : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count)
            => throw new FileErrorException(error);
    }
}
