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

    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal)
    {
        ["/"] = new Node { Kind = FileKind.Directory },
    };

    public MemoryFileSystem File(string path, string text, DateTime? time = null)
    {
        Parent(path);
        _nodes[path] = new Node
        {
            Kind = FileKind.Regular,
            Data = System.Text.Encoding.UTF8.GetBytes(text),
            Time = time ?? DateTime.UnixEpoch,
        };
        return this;
    }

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

    public Stream OpenStandardInput() => new MemoryStream();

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

    private sealed class FailingStream(FileError error) : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count)
            => throw new FileErrorException(error);
    }
}
