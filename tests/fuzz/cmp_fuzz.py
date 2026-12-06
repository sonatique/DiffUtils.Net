import os, random, subprocess, tempfile, sys, shutil
import common
GNU = common.oracle("cmp")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env = dict(os.environ); env["LC_ALL"]="C"; env["LANG"]="C"; env["TZ"]="UTC"
t = os.path.join(tempfile.gettempdir(), "fuzzcmp")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t, exist_ok=True)
a = os.path.join(t,"a"); b = os.path.join(t,"b")

def norm(x):
    return common.clean(x.replace(b"/usr/bin/cmp", b"cmp").replace(b"cmp.exe", b"cmp"))

def run(exe, args, our, stdin=b""):
    p = subprocess.run([exe]+(["cmp"] if our else [])+args, input=stdin,
                       stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env)
    return p.returncode, norm(p.stdout), norm(p.stderr)

random.seed(777)
optsets = [[], ["-l"], ["-s"], ["-b"], ["-c"], ["--print-bytes"], ["--verbose"],
           ["-i","1"], ["-i","3:2"], ["-i","2:5"], ["--ignore-initial=4"],
           ["-n","1"], ["-n","5"], ["--bytes=3"], ["-l","-n","4"], ["-b","-l"],
           ["-s","-n","2"], ["-l","-i","2"]]
fails=0; cases=0
def check(tag,args,stdin=b""):
    global fails,cases
    gc,go,ge=run(GNU,args,False,stdin)
    oc,oo,oe=run(OURS,args,True,stdin)
    cases+=1
    if (gc,go,ge)!=(oc,oo,oe):
        fails+=1
        print("DIFF",tag,args,gc,oc)
        if go!=oo: print("  GOUT",repr(go[:300]),flush=True); print("  OOUT",repr(oo[:300]),flush=True)
        if ge!=oe: print("  GERR",repr(ge[:300]),flush=True); print("  OERR",repr(oe[:300]),flush=True)
        if fails>=20: sys.exit(1)

for i in range(60):
    la=random.randint(0,20); lb=random.randint(0,20)
    shared=bytes(random.randrange(256) for _ in range(random.randint(0,min(la,lb))))
    da=shared+bytes(random.randrange(256) for _ in range(la-len(shared)))
    db=shared+bytes(random.randrange(256) for _ in range(lb-len(shared)))
    if random.random()<0.5:
        db=da
    open(a,"wb").write(da); open(b,"wb").write(db)
    for opts in optsets:
        check("rand%d"%i, opts+[a,b])
    check("skip", [a,b,"1","2"])
    check("skip1", [a,b,"1"])
    check("stdin", [a], da)

open(a,"wb").write(b"abc"); open(b,"wb").write(b"abd")
check("missing1",[os.path.join(t,"nope"),b])
check("missing2",[a,os.path.join(t,"nope")])
check("dir",[t,b])
check("extra",[a,b,"1","2","3"])
check("badskip",[a,b,"x"])
check("badskip2",[a,b,"1x"])
check("badn",["-n","x",a,b])
check("badi",["-i","x",a,b])
check("badi2",["-i","1:x",a,b])
check("conflict",["-s","-l",a,b])
print("cases",cases,"failures",fails,flush=True)

if fails:
    sys.exit(1)
