import os
from pathlib import Path

ORACLE = os.environ.get("DIFFUTILS_ORACLE", r"C:\Program Files\Git\usr\bin")
_repo = Path(__file__).resolve().parents[2]
_suffix = ".exe" if os.name == "nt" else ""
OURS = os.environ.get(
    "DIFFUTILS_OURS",
    str(_repo / "src" / "DiffUtils.Cli" / "bin" / "Debug" / "net9.0" / ("diffutils" + _suffix)))

def oracle(tool):
    return os.path.join(ORACLE, tool + _suffix)
