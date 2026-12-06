import os, subprocess, tempfile, shutil, re, sys
import common
GNU = common.oracle("diff")
OURS = os.environ.get("DIFFUTILS_OURS", common.OURS)
env = dict(os.environ); env["LC_ALL"]="C"; env["LANG"]="C"; env["TZ"]="UTC"
t = os.path.join(tempfile.gettempdir(), "ltest")
shutil.rmtree(t, ignore_errors=True); os.makedirs(t)

def norm(x):
    x = x.replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff")
    # normalize the pr header timestamp (runs may straddle a minute)
    x = re.sub(rb"\d{4}-\d\d-\d\d \d\d:\d\d", b"<DATE>", x)
    return common.clean(x)

def run(exe, args, our, stdin=b"", cwd=None):
    p = subprocess.run([exe] + (["diff"] if our else []) + args, input=stdin,
                       stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, cwd=cwd)
    return p.returncode, norm(p.stdout), norm(p.stderr)

def w(name, data):
    open(os.path.join(t, name), "wb").write(data)

w("same1", b"one\ntwo\n")
w("same2", b"one\ntwo\n")
w("one_a", b"x\n")
w("one_b", b"y\n")
w("l1", b"".join(b"line%d\n" % i for i in range(1)))
w("long_a", b"a"*100 + b"\n")
w("long_b", b"b"*100 + b"\n")
w("tab_a", b"a\tb\n")
w("tab_b", b"a\tc\n")
w("cr_a", b"a\rb\n")
w("cr_b", b"a\rc\n")
w("ff_a", b"ab\x0ccd\n")
w("ff_b", b"xy\n")
w("nonl_a", b"one\ntwo")
w("nonl_b", b"one\nTWO")
w("big_a", b"".join(b"A%d\n" % i for i in range(130)))
w("big_b", b"".join(b"B%d\n" % i for i in range(130)))
w("blank_a", b"a\n\nb\n")
w("blank_b", b"a\n\nc\n")
for n in (54, 55, 56, 57):
    w("n%d_a" % n, b"".join(b"L%d\n" % i for i in range(n)))
    w("n%d_b" % n, b"".join(b"M%d\n" % i for i in range(n)))
w("ffend_a", b"".join(b"L%d\n" % i for i in range(56)) + b"\x0c")
w("ffnext_a", b"".join(b"L%d\n" % i for i in range(56)) + b"\x0cnext\n")
os.makedirs(os.path.join(t, "d1")); os.makedirs(os.path.join(t, "d2"))
w("d1/a", b"x\n"); w("d2/a", b"y\n")
w("d1/only1", b"z\n"); w("d2/only2", b"w\n")

pairs = [("same1","same2"),("one_a","one_b"),("long_a","long_b"),
         ("tab_a","tab_b"),("cr_a","cr_b"),("ff_a","ff_b"),
         ("nonl_a","nonl_b"),("big_a","big_b"),("blank_a","blank_b"),
         ("n54_a","n54_b"),("n55_a","n55_b"),("n56_a","n56_b"),
         ("n57_a","n57_b"),("ffend_a","ff_b"),("ffnext_a","ff_b")]
optsets = [[],["-u"],["-c"],["-e"],["-n"],["-y"],["-q"],["-s"],["-D","M"],
           ["-t"],["--color=always"],["-u","--color=always"]]
fails=0; cases=0
def check(tag,args,stdin=b"",cwd=None):
    global fails,cases
    g=run(GNU,args,False,stdin,cwd); o=run(OURS,args,True,stdin,cwd)
    cases+=1
    if g!=o:
        fails+=1
        print("DIFF",tag,args,"exit",g[0],o[0],flush=True)
        if g[1]!=o[1]:
            print("  GOUT",repr(g[1][:500]),flush=True)
            print("  OOUT",repr(o[1][:500]),flush=True)
            for i,(a,b) in enumerate(zip(g[1],o[1])):
                if a!=b:
                    print("  first diff at",i,repr(g[1][max(0,i-40):i+60]),repr(o[1][max(0,i-40):i+60]),flush=True)
                    break
        if g[2]!=o[2]:
            print("  GERR",repr(g[2][:300]),flush=True); print("  OERR",repr(o[2][:300]),flush=True)
        if fails>=15: sys.exit(1)

for a,b in pairs:
    pa=os.path.join(t,a); pb=os.path.join(t,b)
    for opts in optsets:
        check("%s-%s"%(a,b), ["-l"]+opts+[pa,pb])

check("dirs",["-r","-l",os.path.join(t,"d1"),os.path.join(t,"d2")],cwd=t)
check("dirs-N",["-r","-l","-N",os.path.join(t,"d1"),os.path.join(t,"d2")],cwd=t)
check("dirs-relative",["-r","-l","d1","d2"],cwd=t)
check("stdin",["-l","-",os.path.join(t,"one_b")],b"x\n")
check("stdin2",["-l",os.path.join(t,"one_a"),"-"],b"y\n")
check("longheader",["-l","--label="+("Z"*80),os.path.join(t,"one_a"),os.path.join(t,"one_b")])
check("shortheader",["-l","-u","-L","L","-L","R",os.path.join(t,"one_a"),os.path.join(t,"one_b")])
print("cases",cases,"failures",fails)
if fails:
    sys.exit(1)
