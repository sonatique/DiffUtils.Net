import os, subprocess, tempfile, shutil, sys
import common
GNU = common.oracle("cmp")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
base_env = dict(os.environ); base_env["TZ"] = "UTC"
t = os.path.join(tempfile.gettempdir(), "cmpsuffix")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t)
pa = os.path.join(t, "a"); pb = os.path.join(t, "b")
open(pa, "wb").write(b"0123456789abcdef"); open(pb, "wb").write(b"0123456789abXdef")

def norm(x):
    return common.clean(x.replace(b"/usr/bin/cmp", b"cmp").replace(b"cmp.exe", b"cmp"))

vals = [
 "0x1K","0x1KB","0x1KiB","0XfF:2","0x:2","0:","00:1","0K","0KB","00K","0x0K",
 "1K0","1K0:2","1KK:2","1kiB","1KI B","1kD","1KD","1YB","1Y","1ZiB","1Z","1E",
 "1EiB","1EB","1eB","1e","1G:2","1T:2","1P:2","1Q","1R","1m","1g","1t","1b","1c",
 "1w","1B","1D","1k","1K","1M","1G","1T","1P","1E","1Z","1Y","1KiB","1MiB","1GiB",
 "1TiB","1PiB","1EiB","1ZiB","1YiB","1kB","1MB","1GB","1TB","1PB","1EB","1ZB","1YB",
 "1kd","1Md","1Gd","1Td","1Pd","1Ed","1Zd","1Yd","1iB","1I","1IB","1iB:2",
 "+0x1K","-0x1K"," 0x1K","0x1K ","0x1K:2","0x1K:2K","0x1K: 2","0x1K:+2",
 "017K","017:2","0177K","08K","09:2",
 "1K:", "1K:2:", "1K::2", "K:2:3", ":K", "K:", "::", "K::2",
 "9223372036854775807:9223372036854775807",
 "9223372036854775808:9223372036854775808",
 "1KiB:1KiB", "1KB:1KB", "1kB:1KiB",
]
fails = 0; cases = 0
def check(args):
    global fails, cases
    env = dict(base_env); env["LC_ALL"] = "C"; env["LANG"] = "C"
    g = subprocess.run([GNU]+args, capture_output=True, env=env, cwd=t)
    r = subprocess.run([OURS,"cmp"]+args, capture_output=True, env=env, cwd=t)
    cases += 1
    if (g.returncode, norm(g.stdout), norm(g.stderr)) != (r.returncode, norm(r.stdout), norm(r.stderr)):
        fails += 1
        print("DIFF", [ascii(x) for x in args], flush=True)
        print("  G", g.returncode, repr(norm(g.stdout)[:120]), repr(norm(g.stderr)[:160]), flush=True)
        print("  O", r.returncode, repr(norm(r.stdout)[:120]), repr(norm(r.stderr)[:160]), flush=True)
for v in vals:
    check(["-i", v, pa, pb])
    check(["-n", v, pa, pb])
    check([pa, pb, v])
print("cases", cases, "fails", fails, flush=True)
if fails:
    sys.exit(1)
