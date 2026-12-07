# Contributing

Contributions are welcome. The project has one rule that shapes everything
else: behavior must match GNU diffutils 3.12, including stdout, stderr and exit
status.

## Requirements

- .NET 10 SDK
- GNU diffutils 3.12 for the conformance and fuzzer suites
  - On Windows, the tools under `C:\Program Files\Git\usr\bin` work.
  - On Linux, build the reference with `tools/build_oracle.sh`.

## Build and test

```powershell
dotnet build DiffUtils.slnx -c Release
dotnet test tests\DiffUtils.Tests -c Release --no-build
dotnet run --project tests\DiffUtils.Conformance -c Release
```

The conformance harness reads `DIFFUTILS_ORACLE` (a directory containing the
four GNU programs) and `DIFFUTILS_OURS` (our executable). The fuzzers use the
same variables:

```powershell
python tests\fuzz\run_all.py
```

Format before sending a change; CI runs the same check:

```powershell
dotnet format DiffUtils.slnx
```

## What a change needs

- A behavior change needs a conformance case in
  `tests/DiffUtils.Conformance/Program.cs` that fails before the change and
  passes after it. Cases compare stdout, stderr and exit status with the
  oracle.
- Library API changes need a unit test in `tests/DiffUtils.Tests` and an entry
  in the matching `PublicAPI.Unshipped.txt`. The build fails when the list and
  the code disagree.
- Keep the generated tables (`GlibcClasses.g.cs`) in sync with
  `tools/gen_glibc_classes.py`; Linux CI verifies them.
- Update `CHANGELOG.md` for a user-visible change.

## Style

The code follows the defaults of `dotnet format`. Prefer clear names and small
methods over comments that restate the code. Where a behavior comes from GNU,
a short comment naming the GNU function or file is useful.

## License

By contributing you agree that your contribution is licensed under
GPL-3.0-or-later, the license of the project. See `LICENSE` and `NOTICE`.
