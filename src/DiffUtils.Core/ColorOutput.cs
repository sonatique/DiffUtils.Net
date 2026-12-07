// Copyright (C) 1988-2025 Free Software Foundation, Inc.
// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace DiffUtils;

internal enum ColorContext
{
    Reset = 0,
    Header,
    Add,
    Delete,
    Line,
}

/// <summary>
/// Port of util.c's colour indicators and --palette parser.  The default
/// palette matches GNU diff: lc "\e[", rc "m", rs "0", hd "1", ad "32",
/// de "31", ln "36"; ec is parsed but unused by diff itself.
/// </summary>
internal sealed class ColorPalette
{
    public byte[] Lc = Ascii("\x1b[");
    public byte[] Rc = Ascii("m");
    public byte[] Ec = Array.Empty<byte>();
    public byte[] Rs = Ascii("0");
    public byte[] Hd = Ascii("1");
    public byte[] Ad = Ascii("32");
    public byte[] De = Ascii("31");
    public byte[] Ln = Ascii("36");

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static readonly string[] Names =
        { "lc", "rc", "ec", "rs", "hd", "ad", "de", "ln" };

    /// <summary>
    /// Parse PALETTE in place of the defaults.  Returns false when GNU would
    /// call the palette unparsable or contain an unrecognized prefix; errors
    /// holds the exact messages (without the program-name prefix).
    /// </summary>
    public static bool TryParse(string? palette, out ColorPalette result,
                                out List<string> errors)
    {
        result = new ColorPalette();
        errors = new List<string>();
        if (string.IsNullOrEmpty(palette))
            return true;

        byte[] src = Encoding.UTF8.GetBytes(palette);
        int p = 0;

        while (true)
        {
            if (p >= src.Length)
                return true;

            if (src[p] == (byte)':')
            {
                p++;
                continue;
            }

            if (src[p] == (byte)'*')
            {
                // "*.ext=color": parsed and ignored, as util.c does.
                p++;
                if (!GetFunkyString(src, ref p, true, out _, out _)
                    || p >= src.Length || src[p] != (byte)'=')
                    break;
                p++;
                if (!GetFunkyString(src, ref p, false, out _, out _))
                    break;
                continue;
            }

            if (p + 1 >= src.Length)
                break;
            string label = $"{(char)src[p]}{(char)src[p + 1]}";
            p += 2;
            if (p >= src.Length || src[p] != (byte)'=')
                break;
            p++;

            int index = Array.IndexOf(Names, label);
            if (index < 0)
            {
                errors.Add($"unrecognized prefix: {label}");
                break;
            }
            if (!GetFunkyString(src, ref p, false, out byte[] value, out _))
                break;
            switch (index)
            {
                case 0: result.Lc = value; break;
                case 1: result.Rc = value; break;
                case 2: result.Ec = value; break;
                case 3: result.Rs = value; break;
                case 4: result.Hd = value; break;
                case 5: result.Ad = value; break;
                case 6: result.De = value; break;
                case 7: result.Ln = value; break;
            }
        }

        errors.Add("unparsable value for --palette");
        return false;
    }

    /// <summary>Port of get_funky_string from util.c.</summary>
    private static bool GetFunkyString(byte[] src, ref int p, bool equalsEnd,
                                       out byte[] value, out bool ended)
    {
        var dest = new List<byte>();
        ended = false;
        while (true)
        {
            if (p >= src.Length)
            {
                ended = true;
                value = dest.ToArray();
                return true;
            }
            byte c = src[p];
            if (c == (byte)':')
            {
                ended = true;
                value = dest.ToArray();
                return true;
            }
            if (equalsEnd && c == (byte)'=')
            {
                ended = true;
                value = dest.ToArray();
                return true;
            }
            if (c != (byte)'\\')
            {
                if (c == (byte)'^')
                {
                    p++;
                    if (p >= src.Length)
                    {
                        value = dest.ToArray();
                        return false;
                    }
                    byte caret = src[p];
                    if (caret >= (byte)'@' && caret <= (byte)'~')
                    {
                        dest.Add((byte)(caret & 037));
                        p++;
                    }
                    else if (caret == (byte)'?')
                    {
                        dest.Add(127);
                        p++;
                    }
                    else
                    {
                        value = dest.ToArray();
                        return false;
                    }
                    continue;
                }
                dest.Add(c);
                p++;
                continue;
            }

            p++;
            if (p >= src.Length)
            {
                value = dest.ToArray();
                return false;
            }
            byte e = src[p++];
            switch ((char)e)
            {
                case 'a': dest.Add(7); break;
                case 'b': dest.Add(8); break;
                case 'e': dest.Add(27); break;
                case 'f': dest.Add(12); break;
                case 'n': dest.Add(10); break;
                case 'r': dest.Add(13); break;
                case 't': dest.Add(9); break;
                case 'v': dest.Add(11); break;
                case '?': dest.Add(127); break;
                case '_': dest.Add((byte)' '); break;
                case 'x':
                case 'X':
                    {
                        int num = 0;
                        while (p < src.Length && IsHex(src[p]))
                            num = (num << 4) + HexValue(src[p++]);
                        dest.Add((byte)num);
                        break;
                    }
                case '0':
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                    {
                        int num = e - '0';
                        while (p < src.Length && src[p] >= (byte)'0'
                               && src[p] <= (byte)'7')
                            num = (num << 3) + (src[p++] - '0');
                        dest.Add((byte)num);
                        break;
                    }
                default:
                    dest.Add(e);
                    break;
            }
        }
    }

    private static bool IsHex(byte c) =>
        (c >= (byte)'0' && c <= (byte)'9') ||
        (c >= (byte)'a' && c <= (byte)'f') ||
        (c >= (byte)'A' && c <= (byte)'F');

    private static int HexValue(byte c) =>
        c <= (byte)'9' ? c - '0' :
        c >= (byte)'a' ? c - 'a' + 10 : c - 'A' + 10;
}
