import os
import re
from pathlib import Path

ORACLE = os.environ.get("DIFFUTILS_ORACLE", r"C:\Program Files\Git\usr\bin")
_repo = Path(__file__).resolve().parents[2]
_suffix = ".exe" if os.name == "nt" else ""
_exe = "diffutils" + _suffix
OURS = os.environ.get("DIFFUTILS_OURS")
if OURS is None:
    for _tfm in ("net10.0", "net9.0", "net8.0"):
        for _config in ("Release", "Debug"):
            _candidate = _repo / "src" / "DiffUtils.Cli" / "bin" / _config / _tfm / _exe
            if _candidate.exists():
                OURS = str(_candidate)
                break
        if OURS is not None:
            break
    else:
        OURS = str(_repo / "src" / "DiffUtils.Cli" / "bin" / "Debug" / "net10.0" / _exe)

def oracle(tool):
    return os.path.join(ORACLE, tool + _suffix)

_oracle_dir = os.path.join(ORACLE, "").encode()
_nanoseconds = re.compile(rb"(\.\d{7})\d\d(?= [+-]\d{4})")


def clean(x):
    """Removes what differs only in how the oracle runs: its directory in
    program names, and the last two digits of nanosecond file times, which
    .NET cannot read."""
    return _nanoseconds.sub(rb"\g<1>00", x.replace(_oracle_dir, b""))
