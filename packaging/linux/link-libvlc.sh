#!/bin/sh
# 在程序目录补出系统 libvlc 的软链。
# .NET 的 DllImport 解析会先按可执行文件所在目录拼绝对路径去找库
# （/opt/subcraft/libvlc.so、/opt/subcraft/libvlc.so.5、/opt/subcraft/libvlc），
# 而 Fedora 的 vlc-libs、Debian 的 libvlc5 只提供 libvlc.so.5，
# 无版本号的名字属于 -devel 包，所以要在这里补出链接。
# 由 deb postinst / rpm %post 调用；系统没装 VLC 时静默返回。
set -u

app_dir=/opt/subcraft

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
