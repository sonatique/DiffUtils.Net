import os, subprocess, tempfile, random, sys, shutil

import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env = dict(os.environ); env["LC_ALL"] = "C"; env["LANG"] = "C"; env["TZ"] = "UTC"
t = os.path.join(tempfile.gettempdir(), "fuzzdiff2")
shutil.rmtree(t, ignore_errors=True)
os.makedirs(t, exist_ok=True)

def norm(b):
    return common.clean(b.replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff"))

def run(exe, args, our, stdin=b""):
    p = subprocess.run([exe] + (["diff"] if our else []) + args,
                       input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env)
    return p.returncode, norm(p.stdout), norm(p.stderr)

random.seed(20261204)
alphabet = [b"a", b"b", b"c", b"x", b"y", b"Z", b" ", b"\t", b"\r", b"0", b"1", b"#", b"|", b"\\", b"'", b'"', b"\x07", b"\xff", b"\x00"]
words = [b"int", b"main", b"{", b"}", b"return", b"void", b"if", b"else", b"foo", b"bar", b"baz", b"qux"]

def gen():
    n = random.randint(0, 14)
    lines = []
    for _ in range(n):
        r = random.random()
        if r < 0.35:
            lines.append(random.choice(words) + (b" " + random.choice(words) if random.random() < 0.5 else b""))
        elif r < 0.45:
            lines.append(b"")
        else:
            m = random.randint(0, 12)
            lines.append(b"".join(random.choice(alphabet) for _ in range(m)))
    data = b"\n".join(lines)
    if lines and random.random() < 0.75:
        data += b"\n"
    if random.random() < 0.03:
        data = bytes(random.randrange(256) for _ in range(random.randint(0, 40)))
        if random.random() < 0.5:
            data += b"\n"
    return data

optsets = [
    [],
    ["-u"],
    ["-U", "0"], ["-U", "1"], ["-U", "5"],
    ["-c"],
    ["-C", "0"], ["-C", "1"], ["-C", "4"],
    ["-e"], ["-n"], ["-q"], ["-s"], ["--normal"],
    ["-y"], ["-y", "-W", "20"], ["-y", "-W", "41"], ["-y", "-W", "60"],
    ["-y", "-W", "30", "--left-column"], ["-y", "-W", "30", "--suppress-common-lines"],
    ["-y", "-W", "30", "-t"], ["-y", "-W", "30", "--tabsize=4"],
    ["-D", "MACRO"],
    ["-a"],
    ["-i"], ["-w"], ["-b"], ["-B"], ["-Z"], ["-E"],
    ["--strip-trailing-cr"],
    ["-I", "foo"],
    ["-i", "-w"],
    ["-u", "-p"], ["-c", "-p"], ["-u", "-F", "^int"],
    ["-u", "-L", "LEFT", "-L", "RIGHT"],
    ["-c", "-L", "L only"],
    ["--left-column"],
    ["-t", "-u"],
    ["-T", "-u"],
    ["-u", "-a"],
    ["-u", "--binary"],
    ["-y", "-i", "-E"], ["--color=always"], ["--color=always","-u"], ["--color=always","-y"], ["--suppress-blank-empty","-u"], ["--suppress-blank-empty","-c"], ["-t","-c"], ["-Z","-u"],
]

fail = 0
cases = 0
def check(tag, args, stdin=b""):
    global fail, cases
    gc, go, ge = run(GNU, args, False, stdin)
    oc, oo, oe = run(OURS, args, True, stdin)
    cases += 1
    if gc != oc or go != oo or ge != oe:
        fail += 1
        print("DIFF", tag, args, "gnu_exit", gc, "our_exit", oc, flush=True)
        for f in args:
            if os.path.isfile(f):
                print("  FILE", os.path.basename(f), repr(open(f, "rb").read()[:200]))
        if go != oo:
            print("  GOUT", repr(go[:500]), flush=True); print("  OOUT", repr(oo[:500]), flush=True)
        if ge != oe:
            print("  GERR", repr(ge[:500]), flush=True); print("  OERR", repr(oe[:500]), flush=True)
        if fail >= 15:
            print("too many, stopping", flush=True); sys.exit(1)

pa = os.path.join(t, "a.txt"); pb = os.path.join(t, "b.txt")
for i in range(20):
    a = gen(); b = gen() if random.random() < 0.85 else a
    open(pa, "wb").write(a); open(pb, "wb").write(b)
    for opts in optsets:
        check("rand%d" % i, opts + [pa, pb])




print('cases', cases, 'failures', fail, flush=True)

if fail:
    sys.exit(1)
