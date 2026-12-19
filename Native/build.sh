#!/bin/bash
set -eu
cd "$(dirname "$0")"
if [[ "${1:-}" == win ]];then
 cc=("${ZIG:-zig}" cc -target x86_64-windows-gnu)
 dir=win-x64; ext=dll
else
 cc=(gcc -fPIC); dir=linux-x64; ext=so
fi
mkdir -p "$dir"
flags=(-shared -fno-strict-aliasing -O1 -DNDEBUG -D_GNU_SOURCE)
if [[ "${2:-}" != css ]];then
 "${cc[@]}" "${flags[@]}" -DCONFIG_VERSION="\"$(cat quickjs/VERSION)\"" quickjs/*.c qbridge.c -o "$dir/kitqjs.$ext" -lm
fi
if [[ "${2:-}" != js ]];then
 "${cc[@]}" "${flags[@]}" -DWITHOUT_ICONV_FILTER -D_ALIGNED= -Ilibcss/include -Ilibcss/src -Ilibparserutils/include -Ilibparserutils/src -Ilibwapcaplet/include $(find libcss/src libparserutils/src libwapcaplet/src -name "*.c" ! -name css_property_parser_gen.c) cssbridge.c -o "$dir/kitcss.$ext" -lm
fi
