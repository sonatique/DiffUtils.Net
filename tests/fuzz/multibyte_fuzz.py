import os
import random
import shutil
import subprocess
import tempfile

import common

ORACLE = common.oracle("diff")
OURS = common.OURS

t = os.path.join(tempfile.gettempdir(), "mbfuzz")
shutil.rmtree(t, ignore_errors=True)
os.makedirs(t)
rand = random.Random(20261205)

locales = [
    ("ja_JP", "euc_jp", "日本語こんにちはカタカナあいうえお漢字テスト"),
    ("ja_JP.SJIS", "cp932", "日本語こんにちはカタカナあいうえお漢字テスト"),
    ("zh_CN", "gb2312", "中文汉字北京上海简体测试"),
    ("zh_CN.GBK", "gbk", "中文汉字北京上海简体测试"),
    ("zh_CN.GB18030", "gb18030", "中文汉字北京上海简体测试"),
    ("ko_KR", "euc_kr", "한국서울부산한글테스트"),
    ("zh_TW", "big5", "中文漢字臺北繁體測試"),
]
ascii_pool = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"


def norm(x):
    return common.clean(x.replace(b"/usr/bin/diff", b"diff").replace(b"diff.exe", b"diff"))


def gen(pool):
    lines = []
    for _ in range(rand.randint(0, 8)):
        n = rand.randint(0, 10)
        chars = []
        for _ in range(n):
            r = rand.random()
            if r < 0.55:
                chars.append(rand.choice(pool))
            elif r < 0.85:
                chars.append(rand.choice(ascii_pool))
            else:
                chars.append(rand.choice([" ", "\t", "\u3000"]))
        lines.append("".join(chars))
    s = "\n".join(lines)
    return s + ("\n" if lines and rand.random() < 0.8 else "")


fails = 0
cases = 0
for lc, codec, pool in locales:
    env = dict(os.environ)
    env["LC_ALL"] = lc
    env["LANG"] = lc
    env["TZ"] = "UTC"
    left = os.path.join(t, "left.txt")
    right = os.path.join(t, "right.txt")
    for _ in range(6):
        a = gen(pool)
        b = gen(pool) if rand.random() < 0.8 else a
        open(left, "wb").write(a.encode(codec))
        open(right, "wb").write(b.encode(codec))
        opts = []
        for opt in (["-u"], ["-c"], ["-i"], ["-w"], ["-b"], ["-E"], ["-Z"],
                    ["-B"], ["-q"], ["-s"], ["-t", "-u"], ["-a"]):
            if rand.random() < 0.3:
                opts += opt
        if rand.random() < 0.3:
            opts += ["-y", "-W", str(rand.choice([40, 60, 80, 130]))]
        if rand.random() < 0.2:
            pattern = rand.choice(["日", "中", "한", ".", "[[:alpha:]]", "[^a]"])
            opts += ["-I", pattern]
        cases += 1
        g = subprocess.run([ORACLE] + opts + ["left.txt", "right.txt"],
                           capture_output=True, env=env, cwd=t)
        o = subprocess.run([OURS, "diff"] + opts + ["left.txt", "right.txt"],
                           capture_output=True, env=env, cwd=t)
        if (g.returncode, norm(g.stdout), norm(g.stderr)) != \
           (o.returncode, norm(o.stdout), norm(o.stderr)):
            fails += 1
            print("DIFF", lc, [ascii(x) for x in opts])
            print("  G", g.returncode, ascii(norm(g.stdout)[:180]),
                  ascii(norm(g.stderr)[:120]))
            print("  O", o.returncode, ascii(norm(o.stdout)[:180]),
                  ascii(norm(o.stderr)[:120]))
            if fails >= 10:
                raise SystemExit(1)

    name = pool[0] + " 語.txt"
    try:
        open(os.path.join(t, name), "wb").write((pool[0] + "\n").encode(codec))
    except UnicodeEncodeError:
        continue
    open(os.path.join(t, "plain.txt"), "wb").write((pool[0] + "\n").encode(codec))
    for opts in (["-s", name, "plain.txt"], [name, "nope.txt"]):
        cases += 1
        g = subprocess.run([ORACLE] + opts, capture_output=True, env=env, cwd=t)
        o = subprocess.run([OURS, "diff"] + opts, capture_output=True, env=env, cwd=t)
        if (g.returncode, norm(g.stdout), norm(g.stderr)) != \
           (o.returncode, norm(o.stdout), norm(o.stderr)):
            fails += 1
            print("DIFF quote", lc, [ascii(x) for x in opts])
            print("  G", g.returncode, ascii(norm(g.stdout)[:180]),
                  ascii(norm(g.stderr)[:180]))
            print("  O", o.returncode, ascii(norm(o.stdout)[:180]),
                  ascii(norm(o.stderr)[:180]))

print("cases", cases, "fails", fails)
if fails:
    raise SystemExit(1)
