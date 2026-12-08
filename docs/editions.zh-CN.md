# 版本档说明

SubCraft 分为中国版与国际版两个版本档，功能完全一致，区别在于默认界面语言、分发渠道和更新检查方式。

| | 中国版（`cn`） | 国际版（`intl`） |
| --- | --- | --- |
| 默认界面语言 | 中文 | 英文 |
| 下载渠道 | 官网 <https://www.xkapps.cn> | GitHub Releases <https://github.com/ke1020/SubCraft/releases> |
| 更新检查 | Gitee 上的静态清单，指向官网下载页 | GitHub「最新 Release」接口 |
| 使用文档 | [使用说明](end-user-docs/cn/使用说明.md) | [User Guide](end-user-docs/intl/User-Guide.md) |

界面语言随时可以在设置里切换，两个版本档都自带中文和英文。

## 安装包

### Windows 10/11 x64

每次发布提供两个便携包，解压后直接运行 `SubCraft.exe`：

| 安装包 | 版本档 |
| --- | --- |
| `subcraft-cn-win-x64-<version>.zip` | 中国版 |
| `subcraft-intl-win-x64-<version>.zip` | 国际版 |

两个包都内置 LibVLC，视频与音频开箱即播。

### Linux x64

提供 deb 与 rpm 两种格式，安装后用 `subcraft` 命令或应用菜单启动：

| 安装包 | 版本档 |
| --- | --- |
| `subcraft-cn_<version>_amd64.deb` / `subcraft-cn-<version>-1.x86_64.rpm` | 中国版 |
| `subcraft-intl_<version>_amd64.deb` / `subcraft-intl-<version>-1.x86_64.rpm` | 国际版 |

Linux 包不内置 LibVLC，视频预览依赖系统运行时（Debian/Ubuntu 装 `libvlc5`，Fedora 从 RPM Fusion 装 `vlc`）；未安装时应用仍可正常编辑字幕，只是没有画面与声音。
