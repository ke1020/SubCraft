# SubCraft

[English](README.md) | 简体中文

[![Release](https://img.shields.io/github/v/release/ke1020/SubCraft?display_name=tag&sort=semver)](https://github.com/ke1020/SubCraft/releases)
[![License](https://img.shields.io/github/license/ke1020/SubCraft)](LICENSE)

SubCraft 是一个本地字幕编辑器：打开已有字幕，对照视频或音频预览，在列表与时间轴上精修文本和时轴，再导出为 SRT / WebVTT / ASS。基于 Avalonia 12 + .NET 10，采用 MVVM 架构；提供中国版（默认中文）和国际版（默认英文）两种版本档，安装包覆盖 Windows 10/11 x64（zip）与 Linux x64（deb / rpm）。

> 当前版本 0.1.3。SubCraft 本身**不提供语音识别、字幕生成或 AI 翻译**，它负责把已有字幕调准、调好、导出。

发布记录见 [CHANGELOG.md](CHANGELOG.md)。

![SubCraft 界面](docs/end-user-docs/cn/ui-cn.jpg)

项目主页：<https://gitee.com/xkpro/sub-craft>（镜像：<https://github.com/ke1020/SubCraft>）

Web 版：<https://gitee.com/xkpro/sub-craft-web>（镜像：<https://github.com/ke1020/sub-craft-web>）

## 主要功能

- **拖入载入**：从资源管理器直接拖动字幕或媒体文件到窗口即可载入——字幕进入列表、媒体进入播放器，两者可同时拖入；拖拽时整窗高亮并模糊背景。
- **字幕编辑**：列表显示序号、起止时间与多行文本；可直接输入时间（`hh:mm:ss.fff`），支持搜索、插入、删除、撤销/重做（60 步）。
- **媒体预览**：载入视频或音频，与字幕同步播放；支持播放/暂停、进度拖动、0.5×–2× 倍速。视频画面区会按当前 ASS 样式实时预览字幕。
- **时间轴编辑**：可点击定位、拖动整条字幕平移、拖动左右边缘改起止时间；支持吸附、以鼠标位置为锚点缩放、`Shift + 滚轮` 平移、键盘微调。
- **ASS 样式**：8 种配色方案，字体（可搜索的下拉选择）、字号、粗体、描边、阴影、垂直边距、对齐方式，设置后即在画面区预览并写入导出的 ASS。
- **多格式导出**：另存为 SRT、WebVTT 或 ASS，UTF-8 编码；保存时按原路径覆盖，另存为可自由选择格式。
- **清空工作区**：确认后清除字幕、媒体和编辑历史，回到刚启动时的空白状态；界面偏好保持不变。
- **界面偏好**：深色/浅色主题、中文/英文语言、保留原始换行、吸附开关、倍速、面板尺寸与窗口位置记忆，均可一键恢复默认。
- **版本更新**：设置面板内可检查更新，下载链接用系统默认浏览器打开。

## 快速上手

1. **打开字幕**（`Ctrl+O`）：选择 `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt` 文件。也可以只打开字幕、不载入媒体。直接把字幕或媒体文件从资源管理器拖入窗口即可载入，字幕与媒体可同时拖入。
2. **载入媒体**（`Ctrl+M`，可选）：选择视频或音频文件，用于对照画面调整时间轴。视频播放依赖 LibVLC，见下文。
3. **编辑**：在右侧列表修改文本与时间；在底部时间轴拖动气泡调整时间，播放头移动时会自动高亮当前字幕。
4. **导出**（`Ctrl+S`）：已有文件路径时直接覆盖保存；首次保存或点击「保存」右侧箭头可另存为指定格式。

## 字幕格式

| 操作 | 格式 |
| --- | --- |
| 导入 | `.srt`、`.vtt`、`.ass`、`.ssa`、`.txt` |
| 导出 | `.srt`、`.vtt`、`.ass` |
| 编码 | UTF-8（读取时自动去掉 BOM，写出无 BOM） |

导入 ASS/SSA 时只取 `Dialogue` 的时间与文本，`{}` 覆盖标签会被剥离；导出 ASS 统一使用设置中的一套 `Default` 样式。`.txt` 按 SRT 语法解析。时间写法支持 `hh:mm:ss.fff`、`h:mm:ss.fff`、`hh:mm:ss.ff`、`mm:ss.fff`，逗号会自动转成点。

## 快捷键

窗口内生效（没有全局系统热键）：

| 按键 | 动作 |
| --- | --- |
| `Ctrl+O` | 打开字幕 |
| `Ctrl+M` | 载入媒体 |
| `Ctrl+S` | 保存 |
| `Ctrl+Enter` | 在播放头处插入字幕（默认 2 秒） |
| `Ctrl+P` / `Space` | 播放 / 暂停 |
| `Ctrl+Z` | 撤销 |
| `Ctrl+Y` / `Ctrl+Shift+Z` | 重做 |
| `Ctrl++` / `Ctrl+-` | 时间轴放大 / 缩小 |
| `Ctrl+0` | 适配全部（缩放归位） |
| `Ctrl+F` | 显示 / 隐藏搜索 |
| `Ctrl+T` | 展开 / 收起时间轴 |
| `Delete` | 删除选中字幕（时间轴获得焦点时） |

时间轴获得焦点后的微调（步长 40 ms，`Shift` 为 400 ms）：

| 按键 | 动作 |
| --- | --- |
| `Ctrl+←/→` | 整条平移 ±0.04 秒 |
| `Shift+←/→` | 整条平移 ±0.4 秒 |
| `Alt+←/→` | 只改起点 ±0.04 秒 |
| `Ctrl+Alt+←/→` | 只改终点 ±0.04 秒 |

鼠标操作：点击刻度条定位播放头，把播放头拖到可见范围左右边缘时视图会自动滚动跟随；拖动气泡中部整体平移、拖两端改起止时间；滚轮缩放，`Shift + 滚轮` 平移；拖动左右分隔条可改字幕列表宽度与时间轴高度；拖动标题栏移动窗口，双击标题栏最大化；把字幕或媒体文件拖入窗口即可载入。

## 设置与配置文件

设置包括：主题、界面语言、保留原始换行（关闭后多行合并为一行，仅对之后打开的字幕生效）、拖拽吸附、播放倍速、ASS 样式（配色/字体/字号/粗体/描边/阴影/边距/对齐）、面板宽度、时间轴高度与折叠状态、搜索框展开状态、窗口大小与位置。

设置即时保存，位于 `%APPDATA%\SubCraft\`：

- 中国版：`settings.json`
- 国际版：`settings.intl.json`（两个版本档各自独立，互不干扰）

版本信息来自程序目录下的 `subcraft.json`（由 `subcraft.cn.json` 或 `subcraft.intl.json` 复制而来）：`defaultLanguage`（默认界面语言）、`officialWebsite`（官网）、`usageDocs`（使用文档）、`updateManifest`（版本检测地址，按 GitHub Release latest 格式解析 `tag_name` / `html_url` / `body` / `assets`），其余为版本档标识、应用名、版本号与仓库地址。界面语言包位于 `lang/zh-CN.json`、`lang/en-US.json`，缺失时回退中文。

## 视频播放与 LibVLC

视频解码使用 LibVLC 原生运行时（动态加载，不静态链接），查找顺序为：

1. 环境变量 `SUBCRAFT_LIBVLC_DIR` 指向的目录（或其 `<rid>` / `lib` 子目录）
2. 程序目录下的 `libvlc\<rid>`
3. `%LOCALAPPDATA%\SubCraft\runtime\libvlc\<rid>`
4. Linux 下尝试系统的 `libvlc.so.5` / `libvlc.so`

官方发布包已内置裁剪后的 LibVLC 运行时，开箱即用。若自行构建，可先用安装器 CLI 准备运行时：

```powershell
dotnet run --project src/SubCraft.Installer -- list
dotnet run --project src/SubCraft.Installer -- install win-x64
```

视频通过动态加载的 LibVLC 运行时播放（见 `src/SubCraft.Installer`）。没有可用后端时视频无法解码，但字幕编辑仍可正常进行。除「检查更新」和安装器下载 LibVLC 外，应用不会访问网络。

## 从源码构建

需要 .NET 10 SDK（见 `global.json`，要求 `10.0.100`，允许 `latestFeature`）：

```bash
dotnet build SubCraft.sln
dotnet run --project src/SubCraft.App
```

解决方案包含三个项目：

| 项目 | 说明 |
| --- | --- |
| `src/SubCraft.Core` | 字幕数据模型、SRT/VTT/ASS 解析与序列化、ASS 样式 |
| `src/SubCraft.App` | Avalonia 桌面主程序 |
| `src/SubCraft.Installer` | 准备 LibVLC 运行时的命令行工具 |

主程序构建开关：

| 属性 | 取值 | 说明 |
| --- | --- | --- |
| `Edition` | `cn`（默认）/ `intl` | 版本档，决定默认语言、官网与更新配置 |

例如：`dotnet build src/SubCraft.App -p:Edition=intl`。

## 发布

`packaging/windows/publish.ps1` 默认为自包含发布，每个目标平台生成 2 个文件夹：`cn`、`intl`，输出到 `publish\<rid>\<版本>`。两者都会自动复制 LibVLC 插件到包内。

```powershell
./packaging/windows/publish.ps1                              # win-x64，两个版本档，自包含
./packaging/windows/publish.ps1 -Rids win-x64 -Zip           # 额外生成 zip 便携包
./packaging/windows/publish.ps1 -Edition intl                # 只发国际版
./packaging/windows/publish.ps1 -FrameworkDependent          # 依赖 .NET 运行时，体积更小
./packaging/windows/publish.ps1 -PublishTrimmed:$false -Zip  # 关闭裁切（默认开启）
```

可用参数：`-Rids`、`-Edition`、`-FrameworkDependent`、`-PublishTrimmed`（默认开启，传 `-PublishTrimmed:$false` 关闭）、`-OutputRoot`、`-LibVlcRoot`、`-Zip`。发布产物是「文件夹 + 可选 zip」的便携形态，解压后运行其中的主程序即可。

Linux 的 deb/rpm 需要在 Linux 上完成 NativeAOT 链接，因此由 CI 构建。本地在 Linux 上可执行：

```bash
dotnet publish src/SubCraft.App -c Release -r linux-x64 --self-contained true -p:Edition=cn -p:PublishAot=true -o out/cn
./packaging/linux/bundle-libvlc.sh dist/libvlc              # 需要 patchelf + libvlc5 + vlc-plugin-base
./packaging/linux/build-packages.sh out/cn 0.1.3 cn dist dist/libvlc
# 产出 subcraft-cn_0.1.3_amd64.deb 与 subcraft-cn-0.1.3-1.x86_64.rpm，运行时已打进包内
```

推送到 `v*` 标签会触发 GitHub Actions 自动打包：`linux` 任务为两个版本档发布 linux-x64 并生成 deb/rpm，`windows` 任务用安装器准备 LibVLC 运行时后执行 `./packaging/windows/publish.ps1 -Rids win-x64 -Zip`，全部资产（两个 zip + 每种格式两个 Linux 包）附到同一个 Release；也可在 Actions 页面手动运行，并可在关闭裁切后重新打包。

## 已知限制

- 不支持语音识别/字幕生成/AI 翻译。
- ASS 导入会丢弃原有样式与覆盖标签，重新导出统一使用当前设置的一套样式；不支持导出 SSA。
- 播放依赖 LibVLC；不可用时会降级为静音预览，只保留字幕编辑能力。
- 没有全局热键、托盘常驻、自动保存或批量处理；快捷键仅在窗口内生效，撤销栈不持久化。
- 时间轴长度取已加载媒体时长与字幕末条结束时间中较长的一个；两者都未加载时为空。

## 许可证

SubCraft 本体采用 [Apache License 2.0](LICENSE)，第三方组件（含以 LGPL-2.1 动态加载的 LibVLC）见 [NOTICE](NOTICE) 与 [THIRD-PARTY-NOTICES.md](src/SubCraft.App/THIRD-PARTY-NOTICES.md)。
