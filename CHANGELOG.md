# Changelog

## 0.3.1.32 - 2026-12-16

Third public release. The project is renamed to `DiffUtils.Net`, and
`diff -q` under the glibc flavor compares files as GNU does on POSIX hosts.

### Changed

- Rename the project and repository to `DiffUtils.Net`; package IDs are
  unchanged.

### Fixed

- `diff -q` under the glibc flavor treats files as binary without
  `--binary`, as GNU does on POSIX hosts: regular files of different sizes
  are reported without being read, and same-size files are compared as
  bytes instead of line by line. `-q` with `-e` or `-f` no longer reports a
  missing final newline.

### Validation

- 178 unit tests on `net8.0` and on `net10.0`.
- 388 conformance cases against GNU diffutils 3.12.
- Differential fuzzers for `diff`, `cmp`, `diff3`, `sdiff`, directories,
  pagination, UTF-8 and multibyte locales.
- 50.3% line and 46.0% branch coverage.

## 0.2.1.32 - 2026-12-08

Second public release. The libraries target .NET 8 and .NET 10, stream
comparisons accept diff options and labels, and the exclude matcher follows
GNU `fnmatch` for escapes, classes and bracket ranges.

### Changed

- `DiffUtils.Core` and `DiffUtils.Hosting` target `net8.0` and `net10.0`
  instead of `net9.0`, which is out of support. The CLI and conformance
  harness target `net10.0`, the unit tests run on `net8.0` and `net10.0`, and
  CI and release builds use the .NET 10 SDK.
- The performance job finds the CLI executable by target framework instead of
  a hard-coded path.
- The conformance harness and fuzzers only run the `net10.0` CLI, so a stale
  build from another target framework is never tested.

### Added

- SourceLink and embedded untracked sources, so a package's symbols step into
  the commit it was built from.
- Package validation in both libraries.
- Unit tests for `cmp`, `diff3`, `sdiff`, the `DiffEngine` overloads, the
  hosting API, `LocaleSettings`, `SystemFileSystem` and exclude patterns.
  Line coverage rose from 40% to 50%, and CI enforces a 45% line / 40% branch
  floor with a formatting check.
- `StreamDiffOptions` and a `DiffEngine.Diff2Streams` overload that takes it, so
  stream comparisons can set the context length, text mode, labels and the
  `-i`, `-w`, `-b`, `-B`, `-I` and `--strip-trailing-cr` semantics. The
  existing overload keeps its behavior.
- `SECURITY.md`, `CONTRIBUTING.md`, issue templates and Dependabot updates.

### Fixed

- `-x`/`-X` patterns accept backslash escapes and POSIX class names such as
  `[[:digit:]]`, as GNU's `fnmatch` does.
- Bracket ranges in `-x`/`-X` patterns accept escaped endpoints, and a POSIX
  class name after a range hyphen is parsed the way `fnmatch` parses it.
- A `-x`/`-X` pattern stops at an unknown class name such as `[[:foo:]]`,
  as `fnmatch` does: an earlier match in the same bracket still counts, and a
  negated bracket matches nothing.

### Validation

- 176 unit tests on `net8.0` and on `net10.0`.
- 388 conformance cases against GNU diffutils 3.12 (14 skipped on Windows).
- Differential fuzzers for `diff`, `cmp`, `diff3`, `sdiff`, directories,
  pagination, UTF-8 and multibyte locales.
- 50.3% line and 45.8% branch coverage.

## 0.1.3.12 - 2026-12-07

First public release of DiffUtils.Net, a 100% managed C# port of GNU
diffutils 3.12. It supersedes the previously unlisted packages.

### Added

- `DiffUtils.Core`, the comparison engine behind `diff`, `cmp`, `diff3` and
  `sdiff`, with the output, diagnostics and exit codes of GNU diffutils 3.12.
- `DiffUtils.Hosting`, which builds host settings from the process, locale,
  clock, time zone and file system.
- `Host.Configure` for process-wide settings and `Host.Use` for scoped
  overrides.
- `IFileSystem`, including an in-memory implementation in the tests.
- `DiffUtils.Core` and `DiffUtils.Hosting` NuGet packages with symbols and
  XML documentation.
- Both libraries are marked `IsAotCompatible`, and CI publishes and smoke
  tests a Linux NativeAOT build.
- Linux, macOS and Windows CI, including the GNU oracle build, unit tests,
  conformance, differential fuzzers, a NativeAOT publish and a performance
  regression job.
- The tag workflow runs the full CI matrix first, then creates a GitHub
  release with the package artifacts before publishing to NuGet.

### Changed

- `DiffCommand`, `CmpCommand`, `Diff3Command` and `SdiffCommand` run from Core
  and use host settings.
- `Glibc` and `MSYS` behavior can be selected per host; the command-line tools
  select MSYS on Windows and glibc elsewhere.
- Locale, case, collation, time zone and error wording are taken from host
  settings rather than process globals.
- Releases publish with NuGet Trusted Publishing (OIDC); no long-lived API
  key is stored in the repository.
- `/dev/null` is mapped on Windows as MSYS does; `/dev/stdin` is not mapped
  there.

### Fixed

- POSIX `TZ` parsing, including daylight-saving rules.
- glibc character classes generated from the Unicode Character Database.
- Argument and file-name bytes under the glibc flavor.
- Directory comparisons stop cleanly when one directory cannot be read.
- Unhandled errors are reported with exit status 2 instead of crashing.
- `-I`/`-F` regex matching is linear-time for patterns without back
  references or word anchors; the rest use a 2-second backtracking limit.
- Recursive directory walks detect symbolic links from file attributes
  instead of opening each entry, restoring the walk speed.
- `--no-dereference` prints and compares the link text as stored, not the
  resolved path.
- `/dev/null` timestamps follow the configured host clock.
- Temporary files for `sdiff` are private on Unix, as `mkstemp` creates them.
- A missing or malformed editor is reported as exit status 127 by `sdiff`
  instead of escaping as an exception.
- Path entry points reject null paths with `ArgumentNullException`.
- Carriage return is a space and a control character in every probed
  single-byte locale.
- Header timestamps use invariant formatting, not the host culture.
- `CP932`, `CP936`, `CP949` and `CP950` resolve to their encodings instead of
  falling back to C behavior.
- `POSIXLY_CORRECT` stops option permutation at the first operand.
- `-x` and `-X` honor `--ignore-file-name-case` when the option was set.
- `-s` no longer calls two directories identical.

### Validation

- 388 conformance cases against GNU diffutils 3.12 (14 skipped on Windows).
- The Windows NativeAOT build passes the same conformance cases.
- 83 unit tests on the in-memory file system and host settings.
- Differential fuzzers for `diff`, `cmp`, `diff3`, `sdiff`, directories,
  pagination, UTF-8 and multibyte locales.
