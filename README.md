# DiffUtils.Net

[![NuGet](https://img.shields.io/nuget/v/DiffUtils.Core.svg?label=DiffUtils.Core)](https://www.nuget.org/packages/DiffUtils.Core)
[![NuGet](https://img.shields.io/nuget/v/DiffUtils.Hosting.svg?label=DiffUtils.Hosting)](https://www.nuget.org/packages/DiffUtils.Hosting)
[![CI](https://github.com/sonatique/DiffUtils.Net/actions/workflows/ci.yml/badge.svg)](https://github.com/sonatique/DiffUtils.Net/actions/workflows/ci.yml)
[![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue.svg)](LICENSE)

A 100% managed C# port of GNU diffutils 3.12: `diff`, `cmp`, `diff3` and
`sdiff`, targeting the output, diagnostics and exit codes of the reference
implementation.

The comparison engine is a direct port of GNU diff's algorithm, not a
line-based wrapper around another library. A conformance harness compares
stdout, stderr and exit codes against a local GNU diffutils 3.12 oracle.

## Install

The libraries are published on NuGet. Install them with:

```powershell
dotnet add package DiffUtils.Core --version 0.2.1.32
dotnet add package DiffUtils.Hosting --version 0.2.1.32
```

The libraries target `net8.0` and `net10.0`; the CLI targets `net10.0`.

`DiffUtils.Core` contains the comparison engine and the four command APIs.
`DiffUtils.Hosting` supplies the process file system, locale, clock and
terminal settings. The `diff`, `cmp`, `diff3` and `sdiff` executables are
built or published from source.

## Requirements

- .NET 10 SDK
- For the conformance suite: GNU diffutils 3.12
  - Default oracle directory: `C:\Program Files\Git\usr\bin`
  - Override with `DIFFUTILS_ORACLE` (directory) and `DIFFUTILS_OURS`
    (executable)

## Build and run

```powershell
dotnet build DiffUtils.slnx -c Release
```

The build creates one executable plus the four tool shims:

```
src\DiffUtils.Cli\bin\Release\net10.0\
    diffutils.exe
    diff.exe  cmp.exe  diff3.exe  sdiff.exe
    diffutils.dll  DiffUtils.Core.dll  DiffUtils.Hosting.dll
```

All five executables are the same apphost; the program name selects the tool.
`diffutils.exe diff ...` also works.

## Publish

Two publish profiles are included for `win-x64`:

```powershell
# Framework-dependent, ReadyToRun compiled: fastest startup, small output.
dotnet publish src\DiffUtils.Cli -c Release -p:PublishProfile=win-x64-r2r

# NativeAOT, self-contained: best medium/large-file time, no runtime install.
# Requires the C++ build tools for NativeAOT.
dotnet publish src\DiffUtils.Cli -c Release -p:PublishProfile=win-x64-aot
```

Output goes to `src\DiffUtils.Cli\bin\publish\<profile>\`, including
`diff.exe`, `cmp.exe`, `diff3.exe` and `sdiff.exe`.

NativeAOT also lowers the process baseline: a 2000-file directory scan peaks
at about 23 MB instead of 42 MB for the JIT build, and a 2M-line sparse
comparison at about 265 MB instead of 284 MB.

## Performance

Measured against GNU diffutils 3.12 on Windows, Release build:

- large sparse comparisons: 0.74-0.80x GNU wall time
- 2M identical lines: 0.80x
- 200k-line `-u`: 0.92x
- dense `-q`: 0.90x
- recursive directory walks: 0.85-0.91x
- small inputs: 0.88x; `--version` 0.78x

`tests/perf/bench.py` reproduces these comparisons. Peak working set is
comparable to GNU for large files; the fixed runtime baseline is lower with
the AOT profile.

For other platforms, use `-r linux-x64` / `-r osx-arm64` and the same
properties. Globalization is enabled, so non-Windows builds need ICU for
locale-aware collation and character handling; the Windows NativeAOT profile
uses NLS and needs no ICU. CI publishes a Linux NativeAOT build and smoke
tests it.

## Using DiffUtils.Core

Reference the `DiffUtils.Core` package and, to work on real files,
`DiffUtils.Hosting` (or the projects), then use the convenience API.
`dotnet pack DiffUtils.slnx -c Release` builds both packages; CI keeps them
as the `packages` artifact of the Linux job.

The library does not look at the machine it runs on. A program passes in
what it needs as `HostSettings`: the GNU flavor to follow (`Glibc` or
`Msys`), the locale, the clock and time zone, the file name collation and an
`IFileSystem` for any path-based call. `DiffUtils.Hosting` builds these from
the real machine, as the command-line tools do. Without a configured file
system, path-based calls throw `InvalidOperationException`; stream and buffer
calls need none.

`Host.Configure` sets the settings for the whole process, once, before the
library is used. `Host.Use` overrides them for the calling code until the
returned scope is disposed, so one process can compare under different
locales or file systems. The entry points (`DiffEngine.Diff2Files`,
`DiffEngine.Diff2Streams` and the `Run` method of `DiffCommand`,
`CmpCommand`, `Diff3Command` and `SdiffCommand`) also take the settings as a
last argument, which apply to that call only and need neither.

```csharp
using DiffUtils;
using DiffUtils.Hosting;

Host.Configure(HostEnvironment.Settings());

using (Host.Use(HostEnvironment.Settings() with { Locale = new() { Ctype = "C.UTF-8" } }))
{
    // Compared as UTF-8 text here.
}

// Diff two paths and get the text.
string patch = DiffEngine.Diff2Files(@"C:\a.txt", @"C:\b.txt");

// The same, with settings for this call only.
string other = DiffEngine.Diff2Files(@"C:\a.txt", @"C:\b.txt",
                                     settings: HostEnvironment.Settings());

// Context format, with exit code and stderr.
string text = DiffEngine.Diff2Files(a, b, OutputStyle.Context,
                                    out int exitCode, out string errors);
// exitCode: 0 identical, 1 different, 2 trouble

// Large inputs: stream the diff to a caller-provided stream.
using var output = File.Create("changes.patch");
int status = DiffEngine.Diff2Streams(streamA, streamB, output);
```

`Diff2Streams` reads both inputs fully (the algorithm needs them) but writes
the diff incrementally. It leaves the caller's streams open. Pass a
`StreamDiffOptions` to choose the style, context length, text mode and the two
labels for one call; the labels replace the default `stream 0` and `stream 1`
names in headers and messages:

```csharp
int status = DiffEngine.Diff2Streams(streamA, streamB, output, errors,
    new StreamDiffOptions
    {
        Style = OutputStyle.Unified,
        ContextLines = 1,
        TreatAsText = true,
        OldLabel = "before.txt",
        NewLabel = "after.txt",
    });
```

`IgnoreCase` (`-i`), `IgnoreAllSpace` (`-w`), `IgnoreSpaceChange` (`-b`),
`IgnoreBlankLines` (`-B`), `IgnoreMatchingLines` (one `-I` per entry) and
`StripTrailingCr` (`--strip-trailing-cr`) follow the corresponding flags.
`IgnoreAllSpace` wins over `IgnoreSpaceChange`, as `-w` does.

Each tool also runs as it does from the command line, with its arguments,
exit status and messages, reading files through the configured file system:

```csharp
using var stdout = new MemoryStream();
using var stderr = new MemoryStream();
int status = CmpCommand.Run("cmp", ["-l", "a.bin", "b.bin"], stdout, stderr);
// Likewise DiffCommand.Run, Diff3Command.Run and SdiffCommand.Run.
```

`sdiff -o` reads the user's choices from `IFileSystem.OpenStandardInput`
and runs `HostSettings.Editor` through `HostSettings.RunProgram`, which by
default runs nothing.

Other options are given as command-line arguments to `DiffCommand.Run`.
The public API of each library is listed in its `PublicAPI.Unshipped.txt`
and `PublicAPI.Shipped.txt`; the build fails when the code and the lists
differ.

## Tests

```powershell
dotnet test tests\DiffUtils.Tests
dotnet run --project tests\DiffUtils.Conformance -c Debug
```

`DiffUtils.Tests` runs Core against an in-memory file system and fixed clock,
and checks the error texts of `DiffUtils.Hosting`; it needs no oracle.

The harness runs 388 cases with per-case locales and normalizes the oracle's
program names. The differential fuzzers, error-path matrices and performance
benchmarks live under `tests/fuzz` and `tests/perf`; see `tests/README.md`.

## Releasing

The package version lives in `src/Directory.Build.props`; it is `0.2.1.32`
for this release.
Build and validate the packages with:

```powershell
dotnet build DiffUtils.slnx -c Release
dotnet test tests\DiffUtils.Tests -c Release --no-build
dotnet run --project tests\DiffUtils.Conformance -c Release --no-build
dotnet pack DiffUtils.slnx -c Release --no-build -o artifacts
```

The release workflow publishes with NuGet Trusted Publishing: GitHub Actions
issues a short-lived OIDC token and NuGet.org exchanges it for a one-hour API
key, so no long-lived `NUGET_API_KEY` secret is stored. Before publishing,
make sure the following are configured:

1. On nuget.org, open **Account > Trusted Publishing** and add a policy:
   - Repository Owner: `sonatique`
   - Repository: `DiffUtils.Net`
   - Workflow File: `release.yml`
   - Environment: leave empty
   If the policy asks for package scopes, allow new packages and new versions
   matching `DiffUtils.*`.
2. In GitHub, open **Settings > Secrets and variables > Actions > Variables**
   and add `NUGET_USER` with your nuget.org profile name, not your email.
   A secret with the same name also works.

Pushing the tag `v0.2.1.32` then runs `.github/workflows/release.yml`. It
first calls the full CI workflow (Windows, Linux, macOS, NativeAOT and
performance). If that passes, it builds, packs and creates a GitHub release
with the package artifacts. Only after that succeeds does the workflow request
the one-hour key through GitHub OIDC and publish both packages and their
symbols to NuGet. The workflow also uploads the `.nupkg` and `.snupkg` files
as artifacts. Manual publishing would still need a separate API key; use the
tag workflow instead. See the
[Trusted Publishing documentation](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
for the full policy reference.

## Known limitations

- Non-C `LC_COLLATE` uses the platform collation (NLS on Windows, ICU
  elsewhere), so exotic ordering and tailorings can differ from a particular
  libc.
- On Windows, `/dev/null` is mapped as MSYS does; other MSYS special paths,
  such as `/dev/stdin`, are not, and GNU's MSYS build also reports those paths
  missing when it is started from a native shell.
- `diff3`/`sdiff` always use the internal diff; `--diff-program` is accepted
  but not executed.
- `cmp` treats a redirected Windows stdin as non-seekable, so overflowed skips
  on stdin redirected from a regular file report EOVERFLOW where GNU reports
  EOF.
- Path names whose final component ends in a dot or space, and `.`/`..`
  components after a regular file, follow the host platform's path rules
  rather than MSYS's POSIX layer.
- File times have the 100 ns resolution of .NET, so on Linux the last two
  digits of nanosecond times in `-u`/`-c` headers are `00`.
- A `TZ` value with daylight saving time but no rules, such as `CET-1CEST`,
  follows the US rules; glibc takes the rules from its `posixrules` file
  when it has one.
- A locale is used from its name even if it is not installed; glibc falls back
  to C in that case.
- Single-byte character-class data was probed from Cygwin; a few bytes, such
  as non-breaking space in ISO-8859-1, can differ from glibc. Single-byte
  encodings without probed data use an ASCII approximation for POSIX classes
  in `-I`/`-F`.
- Turkish single-byte locales use Unicode case mapping rather than glibc's
  dotless-I mapping.
- `-I`/`-F` patterns with back references or word anchors run on a
  backtracking engine with a 2-second limit; GNU has no such limit.
- Binary detection probes the first 64 KiB. GNU sizes the probe from the file
  system block size (often 4 KiB on Linux), so a NUL later in that window can
  be classified differently.
- System.IO hides the error behind a failed stat, so permission-denied,
  symlink-loop and ENOTDIR paths can be reported as missing; with `-N` they
  can then be treated as empty files.
- `diff3 -m` with `-` as the first file does not reopen standard input as GNU
  does.
- `--from-file=-` and `--to-file=-` reuse the cached standard input for every
  operand instead of failing after the first comparison.
- `-x`/`-X` patterns support `*`, `?`, bracket expressions, backslash
  escapes and `[:class:]` names, and match Unicode characters rather than
  bytes; `-X` files are read as UTF-8. GNU matches file name bytes, so a
  pattern can differ for names that are not valid in the locale's codeset.
- `cmp -l` reads both inputs into memory; very large files need that much
  memory, where GNU streams them.
- On Linux, .NET reads arguments and file names as UTF-8, so bytes that are
  not valid UTF-8 in them are not kept.
- `HostEnvironment.Settings()` selects NLS collation on Windows with a
  process-wide switch; a host that has already initialized globalization
  keeps ICU and can order names differently from the MSYS tools.
- System.IO exposes no stat file type on Unix, so FIFOs, sockets and devices
  are treated as regular files rather than as special files.
- Hard links are not recognized as one file; every path is read separately.
- Non-UTF-8 multibyte locales are supported for EUC-JP, CP932/Shift_JIS,
  GB2312, GBK, GB18030, EUC-KR and Big5. Invalid byte sequences are treated
  as one undecodable unit for display and hashing; GNU's exact behavior for
  malformed input can differ.

## License

GPLv3 or later. See `LICENSE`.

DiffUtils.Net is a C# port of GNU diffutils 3.12, Copyright (C) 1988-2025
Free Software Foundation, Inc. `NOTICE` lists this and the other third-party
material.
