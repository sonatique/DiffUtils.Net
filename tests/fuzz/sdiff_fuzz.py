import os, random, subprocess, tempfile, shutil, sys
import common
GNU = common.oracle("sdiff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
base_env = dict(os.environ); base_env["TZ"] = "UTC"
base_env["PATH"] = str(common.ORACLE) + os.pathsep + base_env.get("PATH","")
t = os.path.join(tempfile.gettempdir(), "combosdiff")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t)
rand = random.Random(20261209)
words = ["a","b","c","x","y","alpha","beta","漢","é","😀","𐐀","Σ",""]
ws = [" ","\t","\u00a0","\u2003"]
def gen():
    n = rand.randint(0,12)
    lines = []
    for _ in range(n):
        r = rand.random()
        if r < 0.7: lines.append(rand.choice(words) + rand.choice(["","  ","\t"]))
        else: lines.append("".join(rand.choice(["a","b"," ", "\t","漢","é"]) for _ in range(rand.randint(0,15))))
    data = "\n".join(lines)
    if lines and rand.random() < 0.8: data += "\n"
    return data.encode("utf-8")
def norm(x): return common.clean(x.replace(b"/usr/bin/sdiff", b"sdiff").replace(b"sdiff.exe", b"sdiff"))
fails = 0; cases = 0
for i in range(180):
    A = gen(); B = gen() if rand.random() < 0.9 else A
    open(os.path.join(t,"a"),"wb").write(A); open(os.path.join(t,"b"),"wb").write(B)
    for _ in range(3):
        args = []
        if rand.random() < 0.3: args.append("-l")
        if rand.random() < 0.3: args.append("-s")
        if rand.random() < 0.35: args += ["-w", str(rand.choice([20,30,40,60,80,130]))]
        for _ in range(rand.randint(0,3)):
            args.append(rand.choice(["-i","-b","-B","-E","-Z","-W","-t","--strip-trailing-cr","-a"]))
        if rand.random() < 0.15: args += ["--tabsize="+str(rand.choice([2,3,4,8]))]
        if rand.random() < 0.1: args += ["-I","alpha"]
        lc = rand.choice(["C","C.UTF-8"])
        env = dict(base_env); env["LC_ALL"]=lc; env["LANG"]=lc
        use_o = rand.random() < 0.25
        if use_o:
            out = os.path.join(t,"out")
            if os.path.exists(out): os.remove(out)
            script = b"".join(rand.choice([b"l\n",b"r\n",b"1\n",b"2\n",b"s\n",b"q\n"]) for _ in range(rand.randint(1,3)))
            g = subprocess.run([GNU,"-o",out]+args+["a","b"], input=script, capture_output=True, env=env, cwd=t)
            gdata = open(out,"rb").read() if os.path.exists(out) else b""
            if os.path.exists(out): os.remove(out)
            r = subprocess.run([OURS,"sdiff","-o",out]+args+["a","b"], input=script, capture_output=True, env=env, cwd=t)
            rdata = open(out,"rb").read() if os.path.exists(out) else b""
        else:
            g = subprocess.run([GNU]+args+["a","b"], input=b"", capture_output=True, env=env, cwd=t)
            r = subprocess.run([OURS,"sdiff"]+args+["a","b"], input=b"", capture_output=True, env=env, cwd=t)
            gdata = rdata = b""
        cases += 1
        if (g.returncode,norm(g.stdout),norm(g.stderr),gdata) != (r.returncode,norm(r.stdout),norm(r.stderr),rdata):
            fails += 1
            print("DIFF", i, lc, [ascii(x) for x in args], "o" if use_o else "", flush=True)
            print(" A",repr(A[:100]),flush=True); print(" B",repr(B[:100]),flush=True)
            if norm(g.stdout)!=norm(r.stdout):
                go=norm(g.stdout); ro=norm(r.stdout); n=min(len(go),len(ro))
                k=next((j for j in range(n) if go[j]!=ro[j]),n)
                print("  G",repr(go[max(0,k-100):k+150]),flush=True)
                print("  O",repr(ro[max(0,k-100):k+150]),flush=True)
            if gdata!=rdata: print("  GFILE",repr(gdata[:200]),flush=True); print("  OFILE",repr(rdata[:200]),flush=True)
            if norm(g.stderr)!=norm(r.stderr): print("  GERR",repr(norm(g.stderr)[:200]),flush=True); print("  OERR",repr(norm(r.stderr)[:200]),flush=True)
            if fails>=10: sys.exit(1)
print("cases",cases,"fails",fails,flush=True)
if fails:
    sys.exit(1)
