#!/bin/sh
# Generates the multibyte locales the fuzzers use, under the names they use.
# Needs root. SHIFT_JIS is not ASCII-compatible, so localedef warns and
# exits with 1 while still writing the locale.
set -u

gen() {
    localedef -i "$1" -f "$2" "$3" >/dev/null 2>&1
    locale -a | grep -qix "$3" || { echo "cannot generate $3" >&2; exit 1; }
}

gen ja_JP EUC-JP ja_JP
gen ja_JP SHIFT_JIS ja_JP.SJIS
gen zh_CN GB2312 zh_CN
gen zh_CN GBK zh_CN.GBK
gen zh_CN GB18030 zh_CN.GB18030
gen ko_KR EUC-KR ko_KR
gen zh_TW BIG5 zh_TW
