import os, random, subprocess, tempfile, shutil, re, sys
import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env=dict(os.environ); env["LC_ALL"]="C"; env["LANG"]="C"; env["TZ"]="UTC"
t=os.path.join(tempfile.gettempdir(),"lfuzz"); shutil.rmtree(t,ignore_errors=True); os.makedirs(t)
pa=os.path.join(t,"a"); pb=os.path.join(t,"b")
def norm(x):
    x=x.replace(b"/usr/bin/diff",b"diff").replace(b"diff.exe",b"diff")
    x=re.sub(rb"(?m)^\d{4}-\d\d-\d\d \d\d:\d\d",b"<DATE>",x)
    return common.clean(x)
random.seed(20261204)
alphabet=[b"a",b"b",b"x",b"Z",b" ",b"\t",b"\r",b"\x0c",b"\x07",b"\xff",b"#",b"|",b"\\"]
words=[b"int",b"main",b"{",b"}",b"return",b"void",b"foo",b"bar"]
def gen():
    n=random.randint(0,70)
    lines=[]
    for _ in range(n):
        r=random.random()
        if r<0.4: lines.append(random.choice(words))
        elif r<0.5: lines.append(b"")
        else: lines.append(b"".join(random.choice(alphabet) for _ in range(random.randint(0,20))))
    data=b"\n".join(lines)
    if lines and random.random()<0.8: data+=b"\n"
    if random.random()<0.05:
        data=bytes(random.randrange(256) for _ in range(random.randint(0,50)))
    return data
optsets=[[],["-u"],["-c"],["-e"],["-n"],["-y"],["-q"],["-s"],["-D","M"],["-t"],
         ["-i"],["-w"],["-b"],["-B"],["-Z"],["-E"],["-I","foo"],["--strip-trailing-cr"],
         ["-u","-p"],["-y","-W","40"],["--color=always"],["--color=always","-u"],
         ["-U","0"],["-C","1"]]
fails=0;cases=0
for i in range(22):
    a=gen(); b=gen() if random.random()<0.9 else a
    open(pa,"wb").write(a); open(pb,"wb").write(b)
    for opts in optsets:
        args=["-l"]+opts+[pa,pb]
        g=subprocess.run([GNU]+args,capture_output=True,env=env)
        o=subprocess.run([OURS,"diff"]+args,capture_output=True,env=env)
        cases+=1
        if (g.returncode,norm(g.stdout),norm(g.stderr))!=(o.returncode,norm(o.stdout),norm(o.stderr)):
            fails+=1
            print("DIFF",i,opts,"exit",g.returncode,o.returncode,flush=True)
            print("  FILE a",repr(a[:120]),flush=True); print("  FILE b",repr(b[:120]),flush=True)
            if norm(g.stdout)!=norm(o.stdout):
                print("  GOUT",repr(norm(g.stdout)[:400]),flush=True)
                print("  OOUT",repr(norm(o.stdout)[:400]),flush=True)
            if norm(g.stderr)!=norm(o.stderr):
                print("  GERR",repr(norm(g.stderr)[:200]),flush=True); print("  OERR",repr(norm(o.stderr)[:200]),flush=True)
            if fails>=10: sys.exit(1)
print("cases",cases,"failures",fails)
if fails:
    sys.exit(1)
