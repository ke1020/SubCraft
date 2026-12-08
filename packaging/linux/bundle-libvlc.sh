#!/usr/bin/env bash
# 把构建机上的 LibVLC 运行时（库 + 插件）收集成可随包分发的副本。
# 用法：bundle-libvlc.sh <out-dir>
#
# 产物布局（与 Debian 的 /usr/lib/<triplet> 一致）：
#   <out>/lib/*.so*              库
#   <out>/lib/vlc/plugins/**     插件，H.264/HEVC 解码器就在这里
# 程序把这个目录交给 LibVLC，插件路径通过 VLC_PLUGIN_PATH 传入。
#
# 为什么要自带：Fedora / RPM Fusion 的 VLC 链接的是 ffmpeg-free，不含 H.264/HEVC
# 解码器，用户必须自己换 RPM Fusion 的 freeworld 包；Debian/Ubuntu 的 libavcodec
# 则带完整解码器。构建机固定 Ubuntu 24.04，所以包在任何发行版上都能直接播。
#
# 前提：构建机已装 libvlc5 + vlc-plugin-base（Ubuntu）或 vlc-libs + vlc-plugins-base
# （Fedora），以及 patchelf。
set -euo pipefail

out=${1:?缺少输出目录}

for tool in patchelf ldd ldconfig; do
    command -v "$tool" >/dev/null || { echo "缺少工具：$tool" >&2; exit 1; }
done

libvlc_path=$(ldconfig -p | awk '$1 == "libvlc.so.5" { print $NF; exit }')
[[ -n ${libvlc_path:-} ]] || { echo "未找到 libvlc.so.5（先安装 libvlc5 或 vlc-libs）" >&2; exit 1; }

sys_libdir=$(dirname "$libvlc_path")
plugins_dir=
for candidate in "$sys_libdir/vlc/plugins" /usr/lib64/vlc/plugins /usr/lib/vlc/plugins; do
    if [[ -d $candidate ]]; then
        plugins_dir=$candidate
        break
    fi
done
[[ -n $plugins_dir ]] || { echo "未找到 VLC 插件目录（先安装 vlc-plugin-base 或 vlc-plugins-base）" >&2; exit 1; }

echo "系统 LibVLC：$libvlc_path"
echo "系统插件目录：$plugins_dir"

rm -rf "$out"
mkdir -p "$out/lib"

# glibc 与编译器运行时由宿主提供：打进包会和发行版自带版本抢同名 soname。
is_host_library() {
    case $(basename "$1") in
        ld-linux* | linux-vdso*) return 0 ;;
        libc.so* | libm.so* | libmvec.so* | libdl.so* | libpthread.so*) return 0 ;;
        librt.so* | libresolv.so* | libutil.so* | libnss_*.so*) return 0 ;;
        libgcc_s.so* | libstdc++.so*) return 0 ;;
        *) return 1 ;;
    esac
}

declare -A queued=()
queue=()

enqueue() {
    [[ -n ${queued[$1]:-} ]] && return 0
    queued[$1]=1
    queue+=("$1")
}

# ldd 的两种行格式：
#   libfoo.so.1 => /path/libfoo.so.1 (0x...)
#   /lib64/ld-linux-x86-64.so.2 (0x...)
resolved_deps() {
    ldd "$1" 2>/dev/null | awk '$2 == "=>" && $3 ~ /^\// { print $3 } $1 ~ /^\// && $2 ~ /^\(0x/ { print $1 }'
}

enqueue "$libvlc_path"
while IFS= read -r -d '' plugin; do
    enqueue "$plugin"
done < <(find "$plugins_dir" -name '*.so*' \( -type f -o -type l \) -print0)

# 广度优先收集依赖：插件是运行时 dlopen 的，它们自己的依赖也得一起带上。
index=0
while ((index < ${#queue[@]})); do
    current=${queue[index]}
    index=$((index + 1))
    while IFS= read -r dep; do
        [[ -n $dep ]] || continue
        is_host_library "$dep" && continue
        enqueue "$dep"
    done < <(resolved_deps "$current")
done

copied=0
for path in "${queue[@]}"; do
    case $path in
        "$plugins_dir"/*) continue ;; # 插件按原目录结构单独复制
    esac
    cp -Lf "$path" "$out/lib/$(basename "$path")"
    copied=$((copied + 1))
done

mkdir -p "$out/lib/vlc"
cp -a "$plugins_dir" "$out/lib/vlc/"
# 系统自带的那份插件缓存按宿主路径生成，直接搬用会指错文件，先删掉。
rm -f "$out/lib/vlc/plugins/plugins.dat"

# 库与插件都写死 $ORIGIN 相对路径：运行时不再需要 LD_LIBRARY_PATH，
# 也不会去宿主 /usr/lib 里找同名库。插件在 <out>/lib/vlc/plugins/<类>/ 下，
# 上三级才是库目录（<out>/lib）。
for library in "$out/lib"/*.so*; do
    patchelf --set-rpath '$ORIGIN' "$library"
done
while IFS= read -r -d '' plugin; do
    patchelf --set-rpath '$ORIGIN/../../..' "$plugin"
done < <(find "$out/lib/vlc/plugins" -name '*.so*' \( -type f -o -type l \) -print0)

# 有 vlc-cache-gen 就顺手生成插件缓存：VLC 的缓存只存相对文件名，
# 整棵树可以搬位置，启动时省掉逐个 dlopen 的扫描（没有缓存也能跑）。
cache_gen=$(command -v vlc-cache-gen 2>/dev/null || true)
if [[ -z $cache_gen && -x $sys_libdir/vlc/vlc-cache-gen ]]; then
    cache_gen=$sys_libdir/vlc/vlc-cache-gen
fi
if [[ -n $cache_gen ]]; then
    "$cache_gen" "$out/lib/vlc/plugins" >/dev/null 2>&1 || rm -f "$out/lib/vlc/plugins/plugins.dat"
fi

# .NET 的 DllImport 探测会拼 libvlc.so / libvlc.so.5 两种名字，两个都补上。
ln -sfn libvlc.so.5 "$out/lib/libvlc.so"
ln -sfn libvlccore.so.9 "$out/lib/libvlccore.so"

plugin_count=$(find "$out/lib/vlc/plugins" -name '*.so*' | wc -l)
echo "已收集 $copied 个库与 $plugin_count 个插件，占用 $(du -sh "$out" | cut -f1)"
