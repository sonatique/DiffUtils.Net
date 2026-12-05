import os, subprocess, tempfile, shutil, sys
import common
GNU_DIR = common.ORACLE
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
base_env = dict(os.environ); base_env["TZ"] = "UTC"
base_env["PATH"] = str(common.ORACLE) + os.pathsep + base_env.get("PATH","")
t = os.path.join(tempfile.gettempdir(), "errpaths")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t)
a = os.path.join(t,"a"); b = os.path.join(t,"b"); c = os.path.join(t,"c")
open(a,"wb").write(b"a\nb\nc\n"); open(b,"wb").write(b"a\nX\nc\n"); open(c,"wb").write(b"a\nb\nY\n")
d = os.path.join(t,"d"); os.makedirs(d, exist_ok=True)
miss = os.path.join(t,"nope")
out = os.path.join(t,"out")

def norm(x):
    return (x.replace(b"/usr/bin/diff3", b"diff3").replace(b"diff3.exe", b"diff3")
             .replace(b"/usr/bin/sdiff", b"sdiff").replace(b"sdiff.exe", b"sdiff")
             .replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff")
             .replace(b"/usr/bin/cmp", b"cmp").replace(b"cmp.exe", b"cmp"))

fails = 0; cases = 0
def check(tool, args, stdin_data=b"", use_o=False):
    global fails, cases
    env = dict(base_env); env["LC_ALL"] = "C"; env["LANG"] = "C"
    if use_o and os.path.exists(out): os.remove(out)
    g = subprocess.run([os.path.join(GNU_DIR, tool+".exe")]+args, input=stdin_data,
                       capture_output=True, env=env, cwd=t, timeout=20)
    gfile = open(out,"rb").read() if (use_o and os.path.exists(out)) else b""
    if use_o and os.path.exists(out): os.remove(out)
    r = subprocess.run([OURS, tool]+args, input=stdin_data, capture_output=True,
                       env=env, cwd=t, timeout=20)
    rfile = open(out,"rb").read() if (use_o and os.path.exists(out)) else b""
    cases += 1
    if (g.returncode, norm(g.stdout), norm(g.stderr), gfile) != \
       (r.returncode, norm(r.stdout), norm(r.stderr), rfile):
        fails += 1
        print("DIFF", tool, [ascii(x) for x in args], flush=True)
        print("  G", g.returncode, repr(norm(g.stdout)[:160]), repr(norm(g.stderr)[:200]),
              repr(gfile[:80]), flush=True)
        print("  O", r.returncode, repr(norm(r.stdout)[:160]), repr(norm(r.stderr)[:200]),
              repr(rfile[:80]), flush=True)
        if fails >= 20: sys.exit(1)

diff3_cases = [
    [], ["a"], ["a","b"], ["a","b","c","a"],
    ["-m"], ["-m","a"], ["-m","a","b"],
    ["-e","a","b","c"], ["-E","a","b","c"], ["-x","a","b","c"], ["-X","a","b","c"],
    ["-3","a","b","c"], ["-3","-m","a","b","c"], ["-A","a","b","c"], ["-A","-m","a","b","c"],
    ["-i","a","b","c"], ["-i","-m","a","b","c"], ["-m","-i","a","b","c"],
    ["-T","a","b","c"], ["-a","a","b","c"], ["-a","-m","a","b","c"],
    ["-L","MINE","a","b","c"], ["-L","M","-L","B","-L","Y","a","b","c"],
    ["-L","1","-L","2","-L","3","-L","4","a","b","c"],
    ["-L","only","-m","a","b","c"],
    ["-e","-m","a","b","c"], ["-E","-m","a","b","c"], ["-x","-m","a","b","c"],
    ["--strip-trailing-cr","a","b","c"],
    [miss,"b","c"], ["a",miss,"c"], [d,b,c], [a,d,c],
    ["-m",miss,"b","c"],
    ["-","b","c"], ["a","-","c"], ["a","b","-"],
    ["--foo","a","b","c"], ["-Z","a","b","c"],
]
for args in diff3_cases:
    check("diff3", args, stdin_data=open(a,"rb").read())

sdiff_cases = [
    [], ["a"], ["a","b","c"],
    ["-o",out,"a"], ["-o",out,"a","b","c"],
    ["-o",out,"a","b"], ["-o",os.path.join(t,"nodir","x"),"a","b"],
    ["-o",out,d,b], ["-o",out,a,d],
    ["-l","a","b"], ["-s","a","b"], ["-l","-s","a","b"],
    ["-w","0","a","b"], ["-w","-1","a","b"], ["-w","1","a","b"],
    ["--tabsize=0","a","b"],
    [miss,"b"], ["a",miss], [d,b],
    ["--foo","a","b"], ["-Z","a","b"],
    ["-i","a","b"], ["-W","a","b"],
]
for args in sdiff_cases:
    check("sdiff", args, stdin_data=b"q\n", use_o=("-o" in args))

cmp_cases = [
    [], ["a"], ["a","b","c","d","e"],
    ["-l","-s","a","b"], ["-s","-l","a","b"],
    [miss,"b"], ["a",miss], [d,b], [a,d],
    ["-i","1:2:3","a","b"], ["-i",":","a","b"], ["-n","-1","a","b"],
    ["-i","9223372036854775808",d,b],
    ["--foo","a","b"], ["-Z","a","b"],
]
for args in cmp_cases:
    check("cmp", args)

diff_cases = [
    [], ["a"], ["a","b","c"],
    [miss,"b"], [d,b], ["a",d],
    ["-U","-1","a","b"], ["-C","-1","a","b"], ["-W","0","a","b"],
    ["--tabsize=0","a","b"], ["--horizon-lines=-1","a","b"],
    ["--foo","a","b"], ["-Z","a","b"],
]
for args in diff_cases:
    check("diff", args)

print("cases", cases, "fails", fails, flush=True)
