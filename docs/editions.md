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

### Windows 10/11 x64

Every release ships two portable packages; extract the zip and run `SubCraft.exe`:

| Package | Edition |
| --- | --- |
| `subcraft-cn-win-x64-<version>.zip` | China |
| `subcraft-intl-win-x64-<version>.zip` | International |

Both bundle LibVLC, so video and audio play out of the box.

### Linux x64

Available as deb and rpm, started from the application menu or the `subcraft` command:

| Package | Edition |
| --- | --- |
| `subcraft-cn_<version>_amd64.deb` / `subcraft-cn-<version>-1.x86_64.rpm` | China |
| `subcraft-intl_<version>_amd64.deb` / `subcraft-intl-<version>-1.x86_64.rpm` | International |

The Linux packages do not bundle LibVLC: video preview needs the system runtime (`libvlc5` on Debian/Ubuntu, `vlc` from RPM Fusion on Fedora). Without it the app still edits subtitles, just without picture or sound.
