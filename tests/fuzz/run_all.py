import os
import subprocess
import sys

here = os.path.dirname(os.path.abspath(__file__))
scripts = sorted(
    name for name in os.listdir(here)
    if name.endswith(".py") and name not in ("common.py", "run_all.py"))

failed = []
for script in scripts:
    print(f"== {script}", flush=True)
    result = subprocess.run(
        [sys.executable, os.path.join(here, script)],
        stdin=subprocess.DEVNULL)
    if result.returncode != 0:
        failed.append(script)

print()
if failed:
    print("failed:", ", ".join(failed))
    sys.exit(1)
print(f"all {len(scripts)} fuzzers passed")
