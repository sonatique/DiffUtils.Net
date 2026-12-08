// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace DiffUtils;

internal static class FileLoader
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
            f.LastWriteUtc = Host.Settings.Clock.GetUtcNow().UtcDateTime;
            return f;
        }

        FileResult<FileStatus> status = Host.Settings.FileSystem.Status(name, !noDereference);
        if (status.Ok)
        {
            f.Kind = status.Value.Kind;
            f.Desc = OpenDesc;
            f.Size = status.Value.Size;
            f.LastWriteUtc = status.Value.LastWriteUtc;
            f.LinkTarget = status.Value.LinkTarget;
        }
        else
        {
            f.Kind = FileKind.Nonexistent;
            f.Desc = -1;
            f.Size = 0;
            f.Error = status.Error;
        }
        return f;
    }

    /// <summary>
    /// Reads the file into a padded buffer. A failure sets HadError and
    /// Error and leaves the buffer empty; the caller reports it.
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
                    using Stream stdin = Host.Settings.FileSystem.OpenStandardInput();
                    s.StdinBuffer = ReadPadded(stdin, out s.StdinLength);
                }
                SetPadded(f, s.StdinBuffer, s.StdinLength);
                return;
            }

            FileResult<Stream> opened = Host.Settings.FileSystem.OpenRead(f.Name);
            if (!opened.Ok)
            {
                Fail(f, opened.Error);
                return;
            }
            using Stream stream = opened.Value;
            byte[] buffer = ReadPadded(stream, out int length);
            SetPadded(f, buffer, length);
            f.Size = length;
        }
        catch (FileErrorException ex)
        {
            Fail(f, ex.Error);
        }
        catch (FileTooLargeException)
        {
            Fail(f, FileError.TooLarge);
        }
        catch (OutOfMemoryException)
        {
            Fail(f, FileError.OutOfMemory);
        }
    }

    private static void Fail(FileData f, FileError error)
    {
        f.HadError = true;
        f.Error = error;
        f.Buffer = Array.Empty<byte>();
        f.Buffered = 0;
        f.BufferPadded = false;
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
    /// <summary>Creates the exception with the message "File too large".</summary>
    public FileTooLargeException()
        : base("File too large")
    {
    }
}
