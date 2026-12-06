#!/bin/sh
# Builds GNU diffutils 3.12 into PREFIX (default: ./gnu) for use as
# DIFFUTILS_ORACLE=PREFIX/bin.
set -eu

version=3.12
mkdir -p "${1:-gnu}"
prefix=$(cd "${1:-gnu}" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

curl -fsSL "https://ftp.gnu.org/gnu/diffutils/diffutils-$version.tar.xz" | tar -xJ -C "$work"
cd "$work/diffutils-$version"
./configure --prefix="$prefix" --quiet
make -j"$(getconf _NPROCESSORS_ONLN)" --silent
make install --silent
# The port has no translations, so compare against untranslated messages.
rm -rf "$prefix/share/locale"
"$prefix/bin/diff" --version | head -n 1
