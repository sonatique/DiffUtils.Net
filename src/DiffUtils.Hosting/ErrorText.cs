// Copyright (C) 2026 diffutils.net contributors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace DiffUtils.Hosting;

/// <summary>Turns .NET I/O exceptions into the strerror-style errors GNU prints.</summary>
public static class ErrorText
{
    /// <summary>The text GNU prints for the error EX describes.</summary>
    public static string Describe(Exception ex) => Error(ex).Message;

    /// <summary>The error EX describes.</summary>
    public static FileError Error(Exception ex)
    {
        switch (ex)
        {
            case FileErrorException fe:
                return fe.Error;
            case UnauthorizedAccessException:
                return new(FileErrorKind.PermissionDenied, "Permission denied");
            case FileNotFoundException:
            case DirectoryNotFoundException:
                return FileError.NotFound;
            case PathTooLongException:
                return new(FileErrorKind.NameTooLong, "File name too long");
            case OutOfMemoryException:
                return FileError.OutOfMemory;
            case FileTooLargeException:
                return FileError.TooLarge;
            case IOException io when OperatingSystem.IsWindows()
                                     && (io.HResult & 0xFFFF0000) == 0x80070000
                                     && Win32Error(io.HResult & 0xFFFF) is { } error:
                return error;
            case IOException io when !OperatingSystem.IsWindows()
                                     && io.HResult > 0 && io.HResult < 4096
                                     && (OperatingSystem.IsLinux() || (io.HResult <= 34 && io.HResult != 11))
                                     && Errno(io.HResult) is { } error:
                // On Unix the runtime stores the raw errno in HResult.
                return error;
            default:
                return new(FileErrorKind.Other, ex.Message);
        }
    }

    /// <summary>
    /// The error MSYS reports for a Win32 error code: Cygwin's mapping to an
    /// errno, whose text matches glibc's. Null for codes not mapped here.
    /// </summary>
    internal static FileError? Win32Error(int code) => Errno(code switch
    {
        2 or 3 or 53 or 67 or 123 => 2,
        4 => 24,
        5 => 13,
        8 or 14 => 12,
        19 => 30,
        21 => 123,
        23 or 1117 => 5,
        32 or 33 => 16,
        39 or 112 => 28,
        80 or 183 => 17,
        87 => 22,
        109 or 232 => 32,
        145 => 39,
        206 => 36,
        267 => 20,
        _ => 0,
    });

    internal static FileError? Errno(int errno)
        => errno == 0 ? null : new FileError(Kind(errno), Strerror(errno));

    private static FileErrorKind Kind(int errno) => errno switch
    {
        2 => FileErrorKind.NotFound,
        5 => FileErrorKind.Io,
        12 => FileErrorKind.OutOfMemory,
        13 => FileErrorKind.PermissionDenied,
        20 => FileErrorKind.NotDirectory,
        21 => FileErrorKind.IsDirectory,
        27 => FileErrorKind.TooLarge,
        36 => FileErrorKind.NameTooLong,
        _ => FileErrorKind.Other,
    };

    /// <summary>glibc 2.39 strerror text for a Linux errno.</summary>
    private static string Strerror(int errno)
    {
        return errno switch
        {
            1 => "Operation not permitted",
            2 => "No such file or directory",
            3 => "No such process",
            4 => "Interrupted system call",
            5 => "Input/output error",
            6 => "No such device or address",
            7 => "Argument list too long",
            8 => "Exec format error",
            9 => "Bad file descriptor",
            10 => "No child processes",
            11 => "Resource temporarily unavailable",
            12 => "Cannot allocate memory",
            13 => "Permission denied",
            14 => "Bad address",
            15 => "Block device required",
            16 => "Device or resource busy",
            17 => "File exists",
            18 => "Invalid cross-device link",
            19 => "No such device",
            20 => "Not a directory",
            21 => "Is a directory",
            22 => "Invalid argument",
            23 => "Too many open files in system",
            24 => "Too many open files",
            25 => "Inappropriate ioctl for device",
            26 => "Text file busy",
            27 => "File too large",
            28 => "No space left on device",
            29 => "Illegal seek",
            30 => "Read-only file system",
            31 => "Too many links",
            32 => "Broken pipe",
            33 => "Numerical argument out of domain",
            34 => "Numerical result out of range",
            35 => "Resource deadlock avoided",
            36 => "File name too long",
            37 => "No locks available",
            38 => "Function not implemented",
            39 => "Directory not empty",
            40 => "Too many levels of symbolic links",
            42 => "No message of desired type",
            43 => "Identifier removed",
            44 => "Channel number out of range",
            45 => "Level 2 not synchronized",
            46 => "Level 3 halted",
            47 => "Level 3 reset",
            48 => "Link number out of range",
            49 => "Protocol driver not attached",
            50 => "No CSI structure available",
            51 => "Level 2 halted",
            52 => "Invalid exchange",
            53 => "Invalid request descriptor",
            54 => "Exchange full",
            55 => "No anode",
            56 => "Invalid request code",
            57 => "Invalid slot",
            59 => "Bad font file format",
            60 => "Device not a stream",
            61 => "No data available",
            62 => "Timer expired",
            63 => "Out of streams resources",
            64 => "Machine is not on the network",
            65 => "Package not installed",
            66 => "Object is remote",
            67 => "Link has been severed",
            68 => "Advertise error",
            69 => "Srmount error",
            70 => "Communication error on send",
            71 => "Protocol error",
            72 => "Multihop attempted",
            73 => "RFS specific error",
            74 => "Bad message",
            75 => "Value too large for defined data type",
            76 => "Name not unique on network",
            77 => "File descriptor in bad state",
            78 => "Remote address changed",
            79 => "Can not access a needed shared library",
            80 => "Accessing a corrupted shared library",
            81 => ".lib section in a.out corrupted",
            82 => "Attempting to link in too many shared libraries",
            83 => "Cannot exec a shared library directly",
            84 => "Invalid or incomplete multibyte or wide character",
            85 => "Interrupted system call should be restarted",
            86 => "Streams pipe error",
            87 => "Too many users",
            88 => "Socket operation on non-socket",
            89 => "Destination address required",
            90 => "Message too long",
            91 => "Protocol wrong type for socket",
            92 => "Protocol not available",
            93 => "Protocol not supported",
            94 => "Socket type not supported",
            95 => "Operation not supported",
            96 => "Protocol family not supported",
            97 => "Address family not supported by protocol",
            98 => "Address already in use",
            99 => "Cannot assign requested address",
            100 => "Network is down",
            101 => "Network is unreachable",
            102 => "Network dropped connection on reset",
            103 => "Software caused connection abort",
            104 => "Connection reset by peer",
            105 => "No buffer space available",
            106 => "Transport endpoint is already connected",
            107 => "Transport endpoint is not connected",
            108 => "Cannot send after transport endpoint shutdown",
            109 => "Too many references: cannot splice",
            110 => "Connection timed out",
            111 => "Connection refused",
            112 => "Host is down",
            113 => "No route to host",
            114 => "Operation already in progress",
            115 => "Operation now in progress",
            116 => "Stale file handle",
            117 => "Structure needs cleaning",
            118 => "Not a XENIX named type file",
            119 => "No XENIX semaphores available",
            120 => "Is a named type file",
            121 => "Remote I/O error",
            122 => "Disk quota exceeded",
            123 => "No medium found",
            124 => "Wrong medium type",
            125 => "Operation canceled",
            126 => "Required key not available",
            127 => "Key has expired",
            128 => "Key has been revoked",
            129 => "Key was rejected by service",
            130 => "Owner died",
            131 => "State not recoverable",
            132 => "Operation not possible due to RF-kill",
            133 => "Memory page has hardware error",
            _ => $"Unknown error {errno}",
        };
    }
}
