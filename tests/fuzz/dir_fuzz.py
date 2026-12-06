import os, random, subprocess, tempfile, sys, shutil
import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env = dict(os.environ); env["LC_ALL"]="C"; env["LANG"]="C"; env["TZ"]="UTC"
root = os.path.join(tempfile.gettempdir(), "fuzzdir")
shutil.rmtree(root, ignore_errors=True); os.makedirs(root)
L = os.path.join(root,"L"); R = os.path.join(root,"R")

def norm(x):
    return common.clean(x.replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff"))

def run(exe,args,our):
    p=subprocess.run([exe]+(["diff"] if our else [])+args,stdout=subprocess.PIPE,
                     stderr=subprocess.PIPE,env=env,cwd=root)
    return p.returncode,norm(p.stdout),norm(p.stderr)

words=[b"alpha\n",b"beta\n",b"gamma\n",b"alpha\nbeta\n",b"",b"x\ny\nz\n",b"alpha\nBETA\n"]
names=["a.txt","b.txt","c","sub","sub2","dir.csv"]
def build(base,other):
    os.makedirs(base,exist_ok=True)
    pick=random.sample(names,random.randint(1,len(names)))
    for nm in pick:
        p=os.path.join(base,nm)
        if nm in ("sub","sub2") and random.random()<0.8:
            if os.path.exists(p) and not os.path.isdir(p):
                continue
            os.makedirs(p,exist_ok=True)
            for nm2 in random.sample(names,random.randint(0,3)):
                if nm2 in ("sub","sub2"): continue
                open(os.path.join(p,nm2),"wb").write(random.choice(words))
        else:
            open(p,"wb").write(random.choice(words))
    if other is not None and random.random()<0.6:
        for nm in pick:
            if random.random()<0.5:
                sp=os.path.join(base,nm); dp=os.path.join(other,nm)
                if os.path.isdir(sp):
                    if os.path.exists(dp) and not os.path.isdir(dp): continue
                    shutil.copytree(sp,dp,dirs_exist_ok=True)
                else:
                    os.makedirs(other,exist_ok=True)
                    if os.path.isdir(dp): continue
                    open(dp,"wb").write(random.choice(words))

optsets=[[],["-r"],["-r","-N"],["-r","--unidirectional-new-file"],["-q"],["-s"],
         ["-r","-q"],["-r","-s"],["-r","-x","*.txt"],["-r","--exclude=sub"],
         ["-r","-x","c"],["-r","-S","b.txt"],["-r","--ignore-file-name-case"],
         ["-r","-u"],["-r","-c"],["-r","-y"],["-r","-e"],["-r","-D","M"],
         ["-r","--brief"],["-N"],["--unidirectional-new-file"]]
fails=0; cases=0
def check(tag,args):
    global fails,cases
    gc,go,ge=run(GNU,args,False); oc,oo,oe=run(OURS,args,True)
    cases+=1
    if (gc,go,ge)!=(oc,oo,oe):
        fails+=1
        print("DIFF",tag,args,gc,oc)
        if go!=oo: print("  GOUT",repr(go[:600])); print("  OOUT",repr(oo[:600]))
        if ge!=oe: print("  GERR",repr(ge[:600])); print("  OERR",repr(oe[:600]))
        if fails>=12: sys.exit(1)

random.seed(4242)
for i in range(15):
    shutil.rmtree(root, ignore_errors=True); os.makedirs(root)
    build(L,R)
    if random.random()<0.3:
        build(R,L)
    for opts in optsets:
        check("dir%d"%i,opts+["L","R"])
    check("dir-one",["L"])
    check("dir-missing",["L","missingdir"])
    check("dir-file",["L","L/a.txt"])
print("cases",cases,"failures",fails)

if fails:
    sys.exit(1)
