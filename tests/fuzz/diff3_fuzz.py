import os, random, subprocess, tempfile, shutil, sys
import common
GNU = common.oracle("diff3")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
base_env = dict(os.environ); base_env["TZ"] = "UTC"
base_env["PATH"] = str(common.ORACLE) + os.pathsep + base_env.get("PATH","")
t = os.path.join(tempfile.gettempdir(), "combodiff3")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t)
rand = random.Random(20261208)
words = ["a","b","c","d","e","f","x","y","漢","é","😀","𐐀","α","line",""]
def gen():
    n = rand.randint(0,10)
    lines = [rand.choice(words) + rand.choice(["","  ","\t"]) for _ in range(n)]
    data = "\n".join(lines)
    if lines and rand.random() < 0.8: data += "\n"
    out = data.encode("utf-8")
    if rand.random() < 0.05:
        out = bytes(rand.randrange(256) for _ in range(rand.randint(0,30)))
    return out
def norm(x):
    return common.clean(x.replace(b"/usr/bin/diff3", b"diff3").replace(b"diff3.exe", b"diff3")
             .replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff"))
styles = [[],["-A"],["-E"],["-e"],["-x"],["-X"],["-3"],["-m"],["-A","-m"],["-E","-m"],
          ["-3","-m"],["-x","-m"],["-X","-m"],["-e","-i"],["-i","-m"],["-T"],["-a","-m"],["-a"]]
fails = 0; cases = 0
for i in range(180):
    files = {nm: gen() for nm in ("mine","base","yours")}
    for nm,d in files.items(): open(os.path.join(t,nm),"wb").write(d)
    for _ in range(3):
        args = list(rand.choice(styles))
        if rand.random() < 0.3:
            for lab in ("MINE","BASE","YOURS"):
                args += ["-L", rand.choice([lab, lab+" é", "a b", lab+" 漢"])]
        if rand.random() < 0.2: args += ["--strip-trailing-cr"]
        if rand.random() < 0.15: args += ["-T"]
        lc = rand.choice(["C","C.UTF-8"])
        env = dict(base_env); env["LC_ALL"]=lc; env["LANG"]=lc
        order = ["mine","base","yours"]
        if rand.random() < 0.1: order = ["yours","mine","base"]
        args += order
        g = subprocess.run([GNU]+args, capture_output=True, env=env, cwd=t)
        r = subprocess.run([OURS,"diff3"]+args, capture_output=True, env=env, cwd=t)
        cases += 1
        if (g.returncode,norm(g.stdout),norm(g.stderr)) != (r.returncode,norm(r.stdout),norm(r.stderr)):
            fails += 1
            print("DIFF", i, lc, [ascii(x) for x in args], flush=True)
            for nm in ("mine","base","yours"): print(" ",nm,repr(files[nm][:80]),flush=True)
            if norm(g.stdout)!=norm(r.stdout):
                go=norm(g.stdout); ro=norm(r.stdout); n=min(len(go),len(ro))
                k=next((j for j in range(n) if go[j]!=ro[j]),n)
                print("  G",repr(go[max(0,k-100):k+150]),flush=True)
                print("  O",repr(ro[max(0,k-100):k+150]),flush=True)
            if norm(g.stderr)!=norm(r.stderr):
                print("  GERR",repr(norm(g.stderr)[:250]),flush=True); print("  OERR",repr(norm(r.stderr)[:250]),flush=True)
            if fails>=10: sys.exit(1)
print("cases",cases,"fails",fails,flush=True)
if fails:
    sys.exit(1)
