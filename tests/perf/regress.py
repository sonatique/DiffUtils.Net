"""Compares the speed of two builds of diffutils on the same machine.

Usage: regress.py BASE_EXE NEW_EXE [THRESHOLD]

Runs each case alternately with both executables and compares the fastest
run of each. Fails when NEW is slower than BASE by more than THRESHOLD
(default 0.15, that is 15%) in a case, after one retry of that case.
Dynamic PGO is off: it makes timings of one build vary by about 20%.
The cases are large enough that startup time matters little.
"""

import os
import shutil
import subprocess
import sys
import tempfile
import time

ROOT = os.path.join(tempfile.gettempdir(), "diffregress")
ENV = dict(os.environ, LC_ALL="C", TZ="UTC", DOTNET_TieredPGO="0")
UTF8_ENV = dict(ENV, LC_ALL="C.UTF-8")


def write(name, lines):
    path = os.path.join(ROOT, name)
    with open(path, "wb") as f:
        f.writelines(lines)
    return path


def build():
    shutil.rmtree(ROOT, ignore_errors=True)
    os.makedirs(ROOT)
    n = 1_000_000
    base = [b"line %d some content %d %s\n" % (i, i % 97, b"x" * (i % 7)) for i in range(n)]
    sparse = list(base)
    for i in range(0, n, 10_000):
        sparse[i] = b"line %d changed\n" % i
    spaced = [line.replace(b" ", b"  ").upper() if i % 3 == 0 else line for i, line in enumerate(base)]
    a = write("a.txt", base)
    b = write("b.txt", sparse)
    c = write("c.txt", spaced)
    for side in ("d1", "d2"):
        os.makedirs(os.path.join(ROOT, side))
    for i in range(8000):
        body = b"%d\n" % i
        with open(os.path.join(ROOT, "d1", "f%05d.txt" % i), "wb") as f:
            f.write(body)
        with open(os.path.join(ROOT, "d2", "f%05d.txt" % i), "wb") as f:
            f.write(body if i % 10 else b"changed %d\n" % i)
    d1 = os.path.join(ROOT, "d1")
    d2 = os.path.join(ROOT, "d2")
    return [
        ("sparse -u", ["diff", "-u", a, b], ENV),
        ("ignore -i -w", ["diff", "-i", "-w", a, c], ENV),
        ("ignore -i -w UTF-8", ["diff", "-i", "-w", a, c], UTF8_ENV),
        ("side by side", ["diff", "-y", a, b], UTF8_ENV),
        ("dir -r", ["diff", "-r", d1, d2], ENV),
        ("cmp", ["cmp", "-l", a, b], ENV),
    ]


def run(exe, args, env):
    start = time.perf_counter()
    result = subprocess.run([exe] + args, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, env=env)
    elapsed = time.perf_counter() - start
    if result.returncode not in (0, 1):
        sys.exit(f"{exe} {' '.join(args)}: exit status {result.returncode}\n{result.stderr.decode(errors='replace')}")
    return elapsed


def measure(base_exe, new_exe, args, env, reps):
    run(base_exe, args, env)
    run(new_exe, args, env)
    base, new = [], []
    for _ in range(reps):
        base.append(run(base_exe, args, env))
        new.append(run(new_exe, args, env))
    return min(base), min(new)


def main():
    if len(sys.argv) not in (3, 4):
        sys.exit(__doc__.strip())
    base_exe, new_exe = sys.argv[1], sys.argv[2]
    threshold = float(sys.argv[3]) if len(sys.argv) == 4 else 0.15

    failed = []
    print(f"{'case':20} {'base ms':>9} {'new ms':>9} {'ratio':>7}")
    for name, args, env in build():
        for attempt in range(2):
            base, new = measure(base_exe, new_exe, args, env, 5 if attempt == 0 else 9)
            ratio = new / base
            print(f"{name:20} {base * 1000:9.1f} {new * 1000:9.1f} {ratio:7.2f}", flush=True)
            if ratio <= 1 + threshold:
                break
        else:
            failed.append(name)

    shutil.rmtree(ROOT, ignore_errors=True)
    if failed:
        print(f"slower by more than {threshold:.0%}: {', '.join(failed)}")
        sys.exit(1)


main()
