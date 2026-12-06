using DiffUtils.Hosting;

namespace DiffUtils.Tests;

public class ErrorTextTests
{
    [Theory]
    [InlineData(2, FileErrorKind.NotFound, "No such file or directory")]
    [InlineData(5, FileErrorKind.PermissionDenied, "Permission denied")]
    [InlineData(32, FileErrorKind.Other, "Device or resource busy")]
    [InlineData(112, FileErrorKind.Other, "No space left on device")]
    [InlineData(206, FileErrorKind.NameTooLong, "File name too long")]
    [InlineData(267, FileErrorKind.NotDirectory, "Not a directory")]
    [InlineData(1117, FileErrorKind.Io, "Input/output error")]
    public void Win32CodesUseMsysErrors(int code, FileErrorKind kind, string text)
    {
        Assert.Equal(new FileError(kind, text), ErrorText.Win32Error(code));
    }

    [Fact]
    public void UnmappedWin32CodesHaveNoError()
    {
        Assert.Null(ErrorText.Win32Error(1));
    }

    [Theory]
    [InlineData(5, FileErrorKind.Io, "Input/output error")]
    [InlineData(21, FileErrorKind.IsDirectory, "Is a directory")]
    [InlineData(36, FileErrorKind.NameTooLong, "File name too long")]
    [InlineData(4000, FileErrorKind.Other, "Unknown error 4000")]
    public void ErrnoUsesGlibcText(int errno, FileErrorKind kind, string text)
    {
        Assert.Equal(new FileError(kind, text), ErrorText.Errno(errno));
    }

    [Fact]
    public void ExceptionTypesMapToKinds()
    {
        Assert.Equal(FileErrorKind.PermissionDenied, ErrorText.Error(new UnauthorizedAccessException()).Kind);
        Assert.Equal(FileError.NotFound, ErrorText.Error(new FileNotFoundException()));
        Assert.Equal(FileError.TooLarge, ErrorText.Error(new FileTooLargeException()));
    }
}
