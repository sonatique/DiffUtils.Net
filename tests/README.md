# Differential tests

These scripts compare `diffutils.net` against a GNU diffutils tree. They are
the same harnesses used while developing the port.

## Environment

- `DIFFUTILS_ORACLE`: directory containing `diff`, `cmp`, `diff3`, `sdiff`
  (the 3.12 reference). Defaults to `C:\Program Files\Git\usr\bin`.
- `DIFFUTILS_OURS`: our executable. Defaults to the Debug build under
  `src\DiffUtils.Cli\bin\Debug\net10.0\diffutils.exe`.

## Run everything

```powershell
$env:DIFFUTILS_ORACLE = 'C:\Program Files\Git\usr\bin'
$env:DIFFUTILS_OURS   = 'C:\...\DiffUtils\src\DiffUtils.Cli\bin\Release\net10.0\diffutils.exe'
python tests\fuzz\run_all.py
```

Individual scripts:

| Script | Area |
|---|---|
| `diff_fuzz.py` | random files and diff options |
| `dir_fuzz.py` | directory recursion, excludes, start files |
| `utf8_fuzz.py` | UTF-8 text, widths, quoting, classes |
| `multibyte_fuzz.py` | EUC-JP, CP932, GB2312, GBK, GB18030, EUC-KR, Big5 |
| `cmp_fuzz.py` | cmp content and exit codes |
| `cmp_numbers_fuzz.py` | cmp `-i`/`-n` number grammar |
| `diff3_fuzz.py` | diff3 formats and merges |
| `sdiff_fuzz.py` | sdiff output and interactive merge |
| `error_paths.py` | missing/extra operands, errors, directories |
| `pagination_test.py`, `pagination_fuzz.py` | `-l` / pr emulation |

On Windows some cases rely on the MSYS program-name normalization; the scripts
replace `/usr/bin/<tool>` and `<tool>.exe` in captured output.

## Conformance

```powershell
dotnet run --project tests\DiffUtils.Conformance -c Release
```

The harness needs the same two environment variables. It runs 388 cases with
per-case locales and reports stdout, stderr and exit-code differences. It
fails when no case runs, for example when the oracle directory is wrong.

On Linux, point `DIFFUTILS_ORACLE` at the `bin` directory of a GNU diffutils
3.12 build. Distribution packages are often an older release whose messages
differ. CI builds one with:

```sh
tools/build_oracle.sh gnu
export DIFFUTILS_ORACLE=$PWD/gnu/bin
```

The multibyte fuzzer also needs its locales, which most Linux systems do not
have. `sudo tools/gen_test_locales.sh` generates them.

## Performance

`tests/perf/bench.py` compares wall-clock time against the oracle. It creates
about 180 MB of temporary files and takes several minutes:

```powershell
$env:DIFFUTILS_ORACLE = 'C:\Program Files\Git\usr\bin'
$env:DIFFUTILS_OURS   = 'C:\...\src\DiffUtils.Cli\bin\Release\net10.0\diff.exe'
python tests\perf\bench.py
```

Use the Release build, or the ReadyToRun/NativeAOT publish output, for
meaningful numbers.

`tests/perf/regress.py BASE_EXE NEW_EXE` compares two builds of `diffutils`
on the same machine and fails when the new one is more than 15% slower in a
case. CI runs it against the base of a pull request, or the fork point from
`main`.
