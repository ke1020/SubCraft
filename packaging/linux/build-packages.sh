#!/usr/bin/env bash
# 把 dotnet publish 的 linux-x64 产物打成 deb 与 rpm。
# 用法：build-packages.sh <publish-dir> <version> <edition: cn|intl> <out-dir> [libvlc-bundle]
# <libvlc-bundle> 是 bundle-libvlc.sh 的产物目录，给了就装进 /opt/subcraft/libvlc。
# 依赖：dpkg-deb（dpkg）、rpmbuild（rpm），都在构建机上，产物不带第三方打包工具。
set -euo pipefail

publish_dir=${1:?缺少 publish 目录}
version=${2:?缺少版本号}
edition=${3:?缺少版本档（cn / intl）}
out_dir=${4:?缺少输出目录}
bundle_dir=${5:-}

case "$edition" in
  cn)
    summary='SubCraft subtitle editor (China edition)'
    conflict='subcraft-intl'
    ;;
  intl)
    summary='SubCraft subtitle editor (International edition)'
    conflict='subcraft-cn'
    ;;
  *)
    echo "未知版本档：$edition" >&2
    exit 1
    ;;
esac

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repo=$(cd "$here/../.." && pwd)
icon="$repo/src/SubCraft.App/Assets/icons/logo3.png"
pkg="subcraft-$edition"

[[ -x "$publish_dir/SubCraft" ]] || { echo "找不到可执行文件：$publish_dir/SubCraft" >&2; exit 1; }
[[ -f "$icon" ]] || { echo "找不到图标：$icon" >&2; exit 1; }

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# 统一布局：/opt/subcraft 放程序，/usr/bin/subcraft 为入口脚本，
# .desktop 与图标进 share，安装后可直接从应用菜单启动。
stage="$work/stage"
mkdir -p "$stage/opt/subcraft" "$stage/usr/bin" "$stage/usr/share/applications" \
         "$stage/usr/share/pixmaps" "$stage/DEBIAN"
cp -a "$publish_dir"/. "$stage/opt/subcraft/"
chmod 755 "$stage/opt/subcraft/SubCraft"

# 自带 LibVLC 运行时（库 + 插件）：用户不用再从 RPM Fusion 装 freeworld 解码器。
# 布局与发行版一致（lib/ 下放库，lib/vlc/plugins 放插件），程序按目录加载。
# 目录名不能叫 libvlc：/opt/subcraft/libvlc 会被 .NET 当成裸库名的候选去 dlopen。
if [[ -n "$bundle_dir" ]]; then
    [[ -d "$bundle_dir/lib" ]] || { echo "LibVLC 运行时目录不完整：$bundle_dir/lib" >&2; exit 1; }
    mkdir -p "$stage/opt/subcraft/libvlc-runtime"
    cp -a "$bundle_dir/lib" "$stage/opt/subcraft/libvlc-runtime/lib"
fi

# 没有自带运行时（或自带运行时加载失败）时，安装脚本在 /opt/subcraft 补出系统 libvlc 的软链：
# .NET 按可执行文件目录找库，而发行版的 vlc 包只提供 libvlc.so.5。
mkdir -p "$stage/opt/subcraft/tools"
install -m 755 "$here/link-libvlc.sh" "$stage/opt/subcraft/tools/link-libvlc.sh"
install -m 755 "$here/subcraft-launcher.sh" "$stage/usr/bin/subcraft"
install -m 644 "$here/subcraft.desktop" "$stage/usr/share/applications/subcraft.desktop"
install -m 644 "$icon" "$stage/usr/share/pixmaps/subcraft.png"

# 安装脚本与卸载时的清理（卸载阶段文件已删除，所以清理写死路径，不依赖随包脚本）。
cat > "$stage/DEBIAN/postinst" <<'POSTINST'
#!/bin/sh
set -e
if [ "$1" = configure ] && [ -x /opt/subcraft/tools/link-libvlc.sh ]; then
    /opt/subcraft/tools/link-libvlc.sh || true
fi
exit 0
POSTINST
cat > "$stage/DEBIAN/postrm" <<'POSTRM'
#!/bin/sh
set -e
if [ "$1" = remove ] || [ "$1" = purge ]; then
    rm -f /opt/subcraft/libvlc /opt/subcraft/libvlc.so /opt/subcraft/libvlc.so.5 \
          /opt/subcraft/libvlccore /opt/subcraft/libvlccore.so /opt/subcraft/libvlccore.so.9
    rm -rf /opt/subcraft/libvlc-runtime
fi
exit 0
POSTRM
chmod 755 "$stage/DEBIAN/postinst" "$stage/DEBIAN/postrm"

mkdir -p "$out_dir"

# ---------- deb ----------
installed_kb=$(du -sk "$stage/opt" | cut -f1)
sed -e "s|@PACKAGE@|$pkg|g" \
    -e "s|@VERSION@|$version|g" \
    -e "s|@ARCH@|amd64|g" \
    -e "s|@SIZE@|$installed_kb|g" \
    -e "s|@SUMMARY@|$summary|g" \
    -e "s|@CONFLICT@|$conflict|g" \
    "$here/control.in" > "$stage/DEBIAN/control"

dpkg-deb --root-owner-group --build "$stage" "$out_dir/${pkg}_${version}_amd64.deb"

# ---------- rpm ----------
# rpm 用 %install 把内容复制进 buildroot，这里只准备与 deb 相同的文件树（不含 DEBIAN）。
rpm_sources="$work/sources"
mkdir -p "$rpm_sources"
cp -a "$stage/opt" "$stage/usr" "$rpm_sources/"

topdir="$work/topdir"
mkdir -p "$topdir"/{BUILD,BUILDROOT,RPMS,SOURCES,SPECS,SRPMS}
sed -e "s|@PACKAGE@|$pkg|g" \
    -e "s|@VERSION@|$version|g" \
    -e "s|@SUMMARY@|$summary|g" \
    -e "s|@CONFLICT@|$conflict|g" \
    -e "s|@DATE@|$(LC_ALL=C date '+%a %b %d %Y')|g" \
    "$here/subcraft.spec.in" > "$topdir/SPECS/${pkg}.spec"

rpmbuild -bb --define "_topdir $topdir" --define "_sourcedir $rpm_sources" \
         "$topdir/SPECS/${pkg}.spec" >/dev/null

find "$topdir/RPMS" -name '*.rpm' -exec cp {} "$out_dir/" \;

echo "已生成："
ls -1 "$out_dir"
