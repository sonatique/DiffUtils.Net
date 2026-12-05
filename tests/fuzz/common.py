import os
from pathlib import Path

ORACLE = os.environ.get("DIFFUTILS_ORACLE", r"C:\Program Files\Git\usr\bin")
_repo = Path(__file__).resolve().parents[2]
OURS = os.environ.get(
    "DIFFUTILS_OURS",
    str(_repo / "src" / "DiffUtils.Cli" / "bin" / "Debug" / "net9.0" / "diffutils.exe"))

def oracle(tool):
    suffix = ".exe" if os.name == "nt" else ""
    return os.path.join(ORACLE, tool + suffix)
