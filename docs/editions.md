# Editions

SubCraft ships in two editions with identical features. They differ in default UI language, distribution channel and update check.

| | China edition (`cn`) | International edition (`intl`) |
| --- | --- | --- |
| Default UI language | Chinese | English |
| Download | Official site <https://www.xkapps.cn> | GitHub Releases <https://github.com/ke1020/SubCraft/releases> |
| Update check | Static manifest on Gitee, links to the official download page | GitHub "latest release" API |
| User guide | [使用说明](end-user-docs/cn/使用说明.md) | [User Guide](end-user-docs/intl/User-Guide.md) |

The UI language can be switched in Settings at any time, and both editions include Chinese and English.

## Packages

Every release ships four portable Windows 10/11 x64 packages:

| Package | Edition | Video playback |
| --- | --- | --- |
| `subcraft-cn-video-win-x64-<version>.zip` | China | Yes, bundles LibVLC |
| `subcraft-cn-audio-win-x64-<version>.zip` | China | No, audio only |
| `subcraft-intl-video-win-x64-<version>.zip` | International | Yes, bundles LibVLC |
| `subcraft-intl-audio-win-x64-<version>.zip` | International | No, audio only |

Pick a `video` package unless you only work with audio; it is larger because it includes the LibVLC runtime. All packages are portable: extract the zip and run `SubCraft.exe`.
