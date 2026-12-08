// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 DiffUtils.Net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace DiffUtils;

internal sealed class Comparison
{
    public FileData[] File = { new(), new() };
    public Comparison? Parent;

    public bool IsTopLevel => Parent is null;

    public Comparison()
    {
    }

    public Comparison(Comparison? parent)
    {
        Parent = parent;
    }
}

internal sealed class Output
{
    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[1 << 16];
    private int _used;

    public Output(Stream stream) => _stream = stream;

    public Stream Stream => _stream;

    private void FlushBuffer()
    {
        if (_used != 0)
        {
            _stream.Write(_buffer, 0, _used);
            _used = 0;
        }
    }

    public void Byte(byte b)
    {
        if (_used == _buffer.Length) FlushBuffer();
        _buffer[_used++] = b;
    }

    public void Bytes(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            if (_used == _buffer.Length) FlushBuffer();
            int n = Math.Min(bytes.Length, _buffer.Length - _used);
            bytes[..n].CopyTo(_buffer.AsSpan(_used));
            _used += n;
            bytes = bytes[n..];
        }
    }

    public void Ascii(string s)
    {
        foreach (char c in s) Byte((byte)c);
    }

    public void Text(string s) => Bytes(Locale.Encode(s));

    public void Int(long value) => Ascii(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Flush()
    {
        FlushBuffer();
        _stream.Flush();
    }
}

internal sealed class Session
{
    public DiffOptions Opt;
    public Output Out;
    public Output Err;
    public Comparison Curr = new();
    public bool OutputStarted;
    public bool CurrentlyRecursive;
    public string ProgramName = "diff";
    public string[] QuotedName = new string[2];
    public string[] CurrentName = new string[2];

    public long FindFunctionLastSearch;
    public long FindFunctionLastMatch = long.MaxValue;
    public long SdiffNext0;
    public long SdiffNext1;

    public ColorContext LastColor = ColorContext.Reset;
    public bool ColorsEnabled;
    public bool PaletteParsed;
    public bool OutputIsPipe;
    public ColorPalette Palette = new();

    // -l/--paginate: diff output per file pair is captured and passed
    // through Paginator; message() output is queued until the end, as GNU
    // does when it pipes through pr.
    public string PaginateHeader = "";
    public DateTime PaginateTime;
    public bool PaginateStampSet;
    public List<string> MessageQueue = new();

    public byte[]? StdinBuffer;
    public int StdinLength;

    public readonly List<string?>[] DirectoryStack = { new(), new() };

    public List<GnuRegex> IgnoreRegexes = new();
    public List<GnuRegex> FunctionRegexes = new();

    public bool HasIgnoreRegexp => IgnoreRegexes.Count != 0;
    public bool HasFunctionRegexp => FunctionRegexes.Count != 0;

    public Session(DiffOptions opt, Output output, Output error)
    {
        Opt = opt;
        Out = output;
        Err = error;
    }

    /// <summary>Port of util.c check_color_output plus parse_diff_color.</summary>
    public void UpdateColors()
    {
        if (Opt.Colors == ColorsStyle.Never)
            return;

        bool tty = Opt.PresumeOutputTty
                   || (!OutputIsPipe && !Opt.Paginate
                       && Host.Settings.OutputIsTerminal);
        ColorsEnabled = Opt.Colors == ColorsStyle.Always
                        || (Opt.Colors == ColorsStyle.Auto && tty);

        if (!ColorsEnabled || PaletteParsed)
            return;

        PaletteParsed = true;
        if (!ColorPalette.TryParse(Opt.ColorPalette, out ColorPalette palette,
                                   out List<string> errors))
        {
            ColorsEnabled = false;
            foreach (string message in errors)
                Error($"{ProgramName}: {message}\n");
            return;
        }
        Palette = palette;
    }

    /// <summary>Port of util.c set_color_context.</summary>
    public void SetColor(ColorContext context)
    {
        if (!ColorsEnabled || LastColor == context)
            return;

        Out.Bytes(Palette.Lc);
        byte[] indicator = context switch
        {
            ColorContext.Header => Palette.Hd,
            ColorContext.Add => Palette.Ad,
            ColorContext.Delete => Palette.De,
            ColorContext.Line => Palette.Ln,
            _ => Palette.Rs,
        };
        Out.Bytes(indicator);
        Out.Bytes(Palette.Rc);
        LastColor = context;
    }

    public void Message(string text)
    {
        if (Opt.Paginate)
        {
            MessageQueue.Add(text);
            return;
        }
        Out.Text(text);
    }

    /// <summary>Port of util.c print_message_queue.</summary>
    public void FlushMessages()
    {
        foreach (string message in MessageQueue)
            Out.Text(message);
        MessageQueue.Clear();
    }

    public void Error(string text)
    {
        Err.Text(text);
    }

    public void ResetOutput()
    {
        OutputStarted = false;
    }
}
