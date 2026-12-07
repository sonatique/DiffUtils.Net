// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils.Cli;

/// <summary>Standard output whose write failures can be told apart from input errors.</summary>
public static class StandardOutput
{
    public static Stream Open() => new GuardedStream(Console.OpenStandardOutput());

    private sealed class GuardedStream : Stream
    {
        private readonly Stream _inner;

        public GuardedStream(Stream inner) => _inner = inner;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
            => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            try
            {
                _inner.Write(buffer);
            }
            catch (IOException ex)
            {
                throw new StandardOutputException(ex);
            }
        }

        public override void Flush()
        {
            try
            {
                _inner.Flush();
            }
            catch (IOException ex)
            {
                throw new StandardOutputException(ex);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

public sealed class StandardOutputException : IOException
{
    public StandardOutputException(IOException inner)
        : base(inner.Message, inner)
    {
        HResult = inner.HResult;
    }
}
