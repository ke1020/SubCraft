#!/bin/sh
# 让程序目录里的 libvlc 名字可用。由 deb postinst / rpm %post 调用，启动脚本每次再跑一次。
#
# 包内自带运行时（/opt/subcraft/libvlc-runtime/lib）：
#   这里补出的 libvlc / libvlc.so / libvlc.so.5 都指向包内副本——.NET 的 DllImport
#   只按名字解析，指向包内才能保证用的是自带的解码器，而不是系统的 libvlc。
# 没有自带运行时：Fedora 的 vlc-libs、Debian 的 libvlc5 只提供 libvlc.so.5，
#   无版本号的名字属于 -devel 包，同样在这里补软链。系统没装 VLC 时静默返回。
set -u

app_dir=/opt/subcraft
bundled_dir=$app_dir/libvlc-runtime/lib

link_to() {
    ln -sf "$1" "$app_dir/$2" 2>/dev/null || true
}

if [ -e "$bundled_dir/libvlc.so.5" ]; then
    for name in libvlc libvlc.so libvlc.so.5; do
        link_to "$bundled_dir/libvlc.so.5" "$name"
    done
    for name in libvlccore libvlccore.so libvlccore.so.9; do
        link_to "$bundled_dir/libvlccore.so.9" "$name"
    done
    exit 0
fi

case $(uname -m) in
    x86_64) lib_dirs='/usr/lib64 /usr/lib/x86_64-linux-gnu /usr/lib' ;;
    aarch64) lib_dirs='/usr/lib64 /usr/lib/aarch64-linux-gnu /usr/lib' ;;
    *) lib_dirs='/usr/lib64 /usr/lib' ;;
esac

find_library() {
    for dir in $lib_dirs; do
        if [ -e "$dir/$1" ]; then
            echo "$dir/$1"
            return 0
        fi
    done
    return 1
}

link_names() {
    source=$(find_library "$1") || return 0
    for name in $2; do
        ln -sf "$source" "$app_dir/$name" 2>/dev/null || true
    done
}

link_names libvlc.so.5 'libvlc libvlc.so libvlc.so.5'
link_names libvlccore.so.9 'libvlccore libvlccore.so libvlccore.so.9'
