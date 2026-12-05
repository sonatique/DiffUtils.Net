import os, subprocess, time, tempfile, shutil, statistics, sys

import sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "fuzz"))
import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
BASE = os.path.join(tempfile.gettempdir(), "diffbench")
base_env = dict(os.environ); base_env["LC_ALL"] = "C"; base_env["TZ"] = "UTC"
DEVNULL = subprocess.DEVNULL

def build():
    shutil.rmtree(BASE, ignore_errors=True); os.makedirs(BASE)
    def lines(n, seed):
        out = []
        for i in range(n):
            out.append(b"line %d some content %d %s\n" % (i, i % 97, b"x" * (i % 7)))
        return out
    def write(name, arr):
        p = os.path.join(BASE, name)
        with open(p, "wb") as f:
            f.write(b"".join(arr))
        return p
    small = write("small.txt", lines(10, 0))
    small2 = write("small2.txt", lines(10, 1))
    med = lines(200_000, 0)
    write("med_a.txt", med)
    m2 = list(med)
    for i in range(0, 200_000, 10_000):
        m2[i] = b"line %d changed\n" % i
    write("med_b.txt", m2)
    big = lines(2_000_000, 0)
    write("big_a.txt", big)
    b2 = list(big)
    for i in range(0, 2_000_000, 20_000):
        b2[i] = b"line %d changed\n" % i
    write("big_b.txt", b2)
    b3 = [b"line %d totally different payload %d\n" % (i, i) for i in range(2_000_000)]
    write("big_c.txt", b3)
    ident = write("big_ident.txt", big)
    block = bytes((i * 31 + 7) & 0xff for i in range(1 << 20))
    data = block * 20
    open(os.path.join(BASE, "bin_a.bin"), "wb").write(data)
    open(os.path.join(BASE, "bin_b.bin"), "wb").write(data[:10_000_000] + b"\x00" + data[10_000_001:])
    for side in ("d1", "d2"):
        os.makedirs(os.path.join(BASE, side))
    for i in range(2000):
        body = b"%d\n" % i
        open(os.path.join(BASE, "d1", "f%04d.txt" % i), "wb").write(body)
        open(os.path.join(BASE, "d2", "f%04d.txt" % i), "wb").write(body if i % 10 else b"changed %d\n" % i)
    return {
        "small": (small, small2),
        "med": (os.path.join(BASE,"med_a.txt"), os.path.join(BASE,"med_b.txt")),
        "big_sparse": (os.path.join(BASE,"big_a.txt"), os.path.join(BASE,"big_b.txt")),
        "big_ident": (os.path.join(BASE,"big_a.txt"), ident),
        "big_dense": (os.path.join(BASE,"big_a.txt"), os.path.join(BASE,"big_c.txt")),
        "binary": (os.path.join(BASE,"bin_a.bin"), os.path.join(BASE,"bin_b.bin")),
        "dir": (os.path.join(BASE,"d1"), os.path.join(BASE,"d2")),
    }

def bench(cmd, reps, warm=1):
    for _ in range(warm):
        subprocess.run(cmd, stdout=DEVNULL, stderr=DEVNULL, env=base_env)
    ts = []
    for _ in range(reps):
        t0 = time.perf_counter()
        subprocess.run(cmd, stdout=DEVNULL, stderr=DEVNULL, env=base_env)
        ts.append(time.perf_counter() - t0)
    return statistics.median(ts), min(ts)

files = build()
cases = [
    ("version", ["--version"], 7, 1),
    ("small -u", ["-u", files["small"][0], files["small"][1]], 7, 1),
    ("med -u", ["-u", files["med"][0], files["med"][1]], 5, 1),
    ("big ident -s", ["-s", files["big_ident"][0], files["big_ident"][1]], 3, 1),
    ("big sparse", [files["big_sparse"][0], files["big_sparse"][1]], 3, 1),
    ("big sparse -u", ["-u", files["big_sparse"][0], files["big_sparse"][1]], 3, 1),
    ("big sparse -q", ["-q", files["big_sparse"][0], files["big_sparse"][1]], 3, 1),
    ("big dense -q", ["-q", files["big_dense"][0], files["big_dense"][1]], 3, 1),
    ("binary -q", ["-q", files["binary"][0], files["binary"][1]], 3, 1),
    ("dir -r -q", ["-r", "-q", files["dir"][0], files["dir"][1]], 3, 1),
    ("dir -r", ["-r", files["dir"][0], files["dir"][1]], 3, 1),
]
print(f"{'case':18} {'GNU ms':>9} {'OURS ms':>9} {'ratio':>7}  (min GNU/OURS)")
for name, args, reps, warm in cases:
    g, gmin = bench([GNU] + args, reps, warm)
    o, omin = bench([OURS] + args, reps, warm)
    print(f"{name:18} {g*1000:9.1f} {o*1000:9.1f} {o/g:7.2f}  ({gmin*1000:.1f}/{omin*1000:.1f})")
