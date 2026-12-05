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

每次发布提供四个 Windows 10/11 x64 便携包：

| 安装包 | 版本档 | 视频播放 |
| --- | --- | --- |
| `subcraft-cn-video-win-x64-<version>.zip` | 中国版 | 支持，内置 LibVLC |
| `subcraft-cn-audio-win-x64-<version>.zip` | 中国版 | 不支持，仅音频 |
| `subcraft-intl-video-win-x64-<version>.zip` | 国际版 | 支持，内置 LibVLC |
| `subcraft-intl-audio-win-x64-<version>.zip` | 国际版 | 不支持，仅音频 |

只要不是纯音频场景，就选 `video` 包；它体积更大是因为带了 LibVLC 运行时。所有包都是便携版：解压后直接运行 `SubCraft.exe`。
