#!/bin/sh
# SubCraft 启动脚本（安装为 /usr/bin/subcraft）。
# LibVLCSharp 按不带版本号的库名（libvlc / libvlc.so）加载原生库，而发行版的
# vlc-libs（Fedora）、libvlc5（Debian）只提供 libvlc.so.5，libvlc.so 属于 -devel 包，
# 直接启动会因找不到库而提示无法解码。这里把真实库软链进用户缓存目录，
# 再把该目录加入 LD_LIBRARY_PATH 后启动主程序；系统没有 libvlc 时照常启动。
set -u

case $(uname -m) in
    x86_64) lib_dirs='/usr/lib64 /usr/lib/x86_64-linux-gnu /usr/lib' ;;
    aarch64) lib_dirs='/usr/lib64 /usr/lib/aarch64-linux-gnu /usr/lib' ;;
    *) lib_dirs='/usr/lib64 /usr/lib' ;;
esac

find_library() {
    for dir in $lib_dirs; do
        for file in "$dir/$1".so.*; do
            if [ -e "$file" ]; then
                echo "$file"
                return 0
            fi
        done
    done
    return 1
}

runtime_dir="${XDG_CACHE_HOME:-$HOME/.cache}/subcraft/libvlc"
library=$(find_library libvlc)

if [ -n "$library" ] && mkdir -p "$runtime_dir" 2>/dev/null; then
    ln -sf "$library" "$runtime_dir/libvlc.so"
    ln -sf "$library" "$runtime_dir/libvlc"
    if core=$(find_library libvlccore); then
        ln -sf "$core" "$runtime_dir/libvlccore.so"
        ln -sf "$core" "$runtime_dir/libvlccore"
    fi
    LD_LIBRARY_PATH="$runtime_dir${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
    export LD_LIBRARY_PATH
fi

exec /opt/subcraft/SubCraft "$@"
