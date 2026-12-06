import os, subprocess, tempfile, random, shutil, re, sys
import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env=dict(os.environ); env["LC_ALL"]="C.UTF-8"; env["LANG"]="C.UTF-8"; env["TZ"]="UTC"
t=os.path.join(tempfile.gettempdir(),"utf8all"); shutil.rmtree(t,ignore_errors=True); os.makedirs(t)
pa=os.path.join(t,"a"); pb=os.path.join(t,"b")
rand=random.Random(4242)
words=["alpha","beta","漢字","café","naïve","Σίσυφος","Привет","😀😁","𐐀𐐨","foobar","x","y"]
ws=[" ","\t","\u00a0","\u2003","\u2028","\u3000","\u0085"]
comb=["\u0301","\u0308","\u200b","\u00ad"]
def gen():
    n=rand.randint(0,12)
    lines=[]
    for _ in range(n):
        r=rand.random()
        if r<0.4:
            s=rand.choice(words)
            if rand.random()<0.4: s=s+" "+rand.choice(words)
        elif r<0.5:
            s=rand.choice(ws)*rand.randint(0,4)
        else:
            s="".join(rand.choice(words)+rand.choice([""," ","\t","\u2003","\u0301","\u200b"]) for _ in range(rand.randint(0,3)))
        lines.append(s)
    data="\n".join(lines)
    if lines and rand.random()<0.8: data+="\n"
    out=data.encode("utf-8")
    if rand.random()<0.04:
        out=bytearray(out)
        for _ in range(rand.randint(1,3)):
            if out: out[rand.randrange(len(out))]=rand.randrange(128,256)
        out=bytes(out)
    return out
def norm(x):
    x=x.replace(b"/usr/bin/diff",b"diff").replace(b"diff.exe",b"diff")
    x=re.sub(rb"(?m)^\d{4}-\d\d-\d\d \d\d:\d\d",b"<DATE>",x)
    return common.clean(x)
optsets=[[],["-u"],["-c"],["-e"],["-n"],["-q"],["-s"],["-y"],["-y","-W","40"],
         ["-y","-W","60"],["-y","--left-column"],["-y","--suppress-common-lines"],
         ["-t","-u"],["-t","-c"],["-t"],["-i"],["-w"],["-b"],["-Z"],["-E"],
         ["-B"],["-i","-w"],["-I","alpha"],["-I","[[:alpha:]]"],["-I","."],
         ["-u","-p"],["-c","-p"],["-u","-F","^[[:alpha:]]"],["--color=always"],
         ["--color=always","-u"],["-D","M"],["--strip-trailing-cr"],["-l"],
         ["-l","-u"],["--suppress-blank-empty","-u"],["-T","-u"],["-l","-y"]]
fails=0;cases=0
for i in range(45):
    A=gen(); B=gen() if rand.random()<0.85 else A
    open(pa,"wb").write(A); open(pb,"wb").write(B)
    for o in optsets:
        args=o+[pa,pb]
        g=subprocess.run([GNU]+args,capture_output=True,env=env)
        r=subprocess.run([OURS,"diff"]+args,capture_output=True,env=env)
        cases+=1
        if (g.returncode,norm(g.stdout),norm(g.stderr))!=(r.returncode,norm(r.stdout),norm(r.stderr)):
            fails+=1
            print("DIFF",i,[ascii(x) for x in o],flush=True)
            print(" A",repr(A[:160]),flush=True); print(" B",repr(B[:160]),flush=True)
            if norm(g.stdout)!=norm(r.stdout):
                gg=norm(g.stdout); oo=norm(r.stdout)
                print(" GOUT",repr(gg[:400]),flush=True); print(" OOUT",repr(oo[:400]),flush=True)
            if norm(g.stderr)!=norm(r.stderr):
                print(" GERR",repr(norm(g.stderr)[:200]),flush=True); print(" OERR",repr(norm(r.stderr)[:200]),flush=True)
            if fails>=12: sys.exit(1)
print("cases",cases,"fails",fails,flush=True)
if fails:
    sys.exit(1)
