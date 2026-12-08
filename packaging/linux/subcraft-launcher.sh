#!/bin/sh
# SubCraft 启动脚本（安装为 /usr/bin/subcraft）。
# 库定位靠安装脚本在 /opt/subcraft 下补出的软链；这里再跑一次，
# 以便在 VLC 装得比 SubCraft 晚的情况下也能自愈。
[ -x /opt/subcraft/tools/link-libvlc.sh ] && /opt/subcraft/tools/link-libvlc.sh 2>/dev/null

exec /opt/subcraft/SubCraft "$@"
