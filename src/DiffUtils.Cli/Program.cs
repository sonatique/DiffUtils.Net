namespace DiffUtils.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        // Use the platform's native collation: NLS on Windows, ICU elsewhere.
        // LC_COLLATE ordering must follow each platform's libc, so this is
        // deliberately not forced to one algorithm.
        if (OperatingSystem.IsWindows())
            AppContext.SetSwitch("System.Globalization.UseNls", true);

        // GNU writes raw bytes in the locale encoding. Console.Out/Error
        // would otherwise use the OEM code page and mangle non-ASCII text.
        try
        {
            Console.OutputEncoding = DiffUtils.Locale.TextEncoding;
        }
        catch
        {
            // No console; raw stream writes are unaffected.
        }

        string program = DetectProgram(args, out int start);
        string[] rest = args[start..];

        try
        {
            switch (program)
            {
                case "cmp":
                    return CmpCommand.Run(program, rest);
                case "diff3":
                    return Diff3Command.Run(program, rest);
                case "sdiff":
                    return SdiffCommand.Run(program, rest);
                default:
                    return DiffCommand.Run("diff", rest);
            }
        }
        catch (UsageException ex)
        {
            var err = Console.OpenStandardError();
            if (!string.IsNullOrEmpty(ex.Message))
                Write(err, $"{program}: {ex.Message}\n");
            Write(err, $"{program}: Try '{program} --help' for more information.\n");
            return 2;
        }
        catch (FatalException ex)
        {
            var err = Console.OpenStandardError();
            Write(err, $"{program}: {ex.Message}\n");
            return 2;
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            Report(program, "regular expression too expensive to match");
            return 2;
        }
        catch (StandardOutputException ex)
        {
            Report(program, $"standard output: {ErrorText.Describe(ex)}");
            return 2;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or OutOfMemoryException)
        {
            Report(program, ErrorText.Describe(ex));
            return 2;
        }
        catch (Exception ex)
        {
            Report(program, $"internal error: {ex.GetType().Name}: {ex.Message}");
            return 2;
        }
    }

    private static void Report(string program, string message)
    {
        try
        {
            Write(Console.OpenStandardError(), $"{program}: {message}\n");
        }
        catch (IOException)
        {
        }
    }

    private static string DetectProgram(string[] args, out int start)
    {
        string name = "";
        try
        {
            name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
        }
        catch
        {
            // ignore
        }

        name = name.ToLowerInvariant();
        if (name is "cmp" or "diff3" or "sdiff" or "diff")
        {
            start = 0;
            return name;
        }

        if (args.Length > 0)
        {
            string first = args[0].ToLowerInvariant();
            if (first is "cmp" or "diff3" or "sdiff" or "diff")
            {
                start = 1;
                return first;
            }
        }

        start = 0;
        return "diff";
    }

    private static void Write(Stream stream, string text)
    {
        byte[] bytes = DiffUtils.Locale.Encode(text);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }
}
