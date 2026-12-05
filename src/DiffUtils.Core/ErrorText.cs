using System.Runtime.InteropServices;

namespace DiffUtils;

/// <summary>Turns .NET I/O exceptions into the strerror-style text GNU prints.</summary>
public static class ErrorText
{
    public const string FileTooLarge = "File too large";
    public const string MemoryExhausted = "memory exhausted";

    public static string Describe(Exception ex)
    {
        switch (ex)
        {
            case UnauthorizedAccessException:
                return "Permission denied";
            case FileNotFoundException:
            case DirectoryNotFoundException:
                return "No such file or directory";
            case PathTooLongException:
                return "File name too long";
            case OutOfMemoryException:
                return MemoryExhausted;
            case IOException io when !OperatingSystem.IsWindows()
                                     && io.HResult > 0 && io.HResult < 4096:
                // On Unix the runtime stores the raw errno in HResult.
                return Marshal.GetPInvokeErrorMessage(io.HResult);
            default:
                return ex.Message;
        }
    }
}
