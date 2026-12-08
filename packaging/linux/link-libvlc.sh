#!/bin/sh
# 让程序目录里的 libvlc 名字可用。由 deb postinst / rpm %post 调用，启动脚本每次再跑一次。
#
# 1) 包内自带运行时（/opt/subcraft/libvlc/lib）：程序自己按目录加载，插件路径也由
#    程序传给 LibVLC；这里只清掉旧版本留下的系统软链，避免先用上系统的 libvlc。
# 2) 没有自带运行时：Fedora 的 vlc-libs、Debian 的 libvlc5 只提供 libvlc.so.5，
#    无版本号的名字属于 -devel 包，而 .NET 的 DllImport 解析会按可执行文件所在目录
#    拼绝对路径找库（/opt/subcraft/libvlc.so、.../libvlc.so.5、.../libvlc），
#    所以要在这里补出软链。系统没装 VLC 时静默返回。
set -u

app_dir=/opt/subcraft
bundled_dir=$app_dir/libvlc/lib

# 只删软链或普通文件：/opt/subcraft/libvlc 在自带运行时下是个目录，绝不能删。
clean_link() {
    target=$app_dir/$1
    if [ -L "$target" ] || [ -f "$target" ]; then
        rm -f "$target" 2>/dev/null || true
    fi
}

if [ -e "$bundled_dir/libvlc.so.5" ]; then
    for name in libvlc libvlc.so libvlc.so.5 libvlccore libvlccore.so libvlccore.so.9; do
        clean_link "$name"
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
