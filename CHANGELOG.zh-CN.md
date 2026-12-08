# 变更记录

SubCraft 的重要变更都记录在此文件。

格式参考 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)，版本号遵循 [语义化版本](https://semver.org/spec/v2.0.0.html)。

## [0.1.3] - 2026-12-08

### 变更

- deb 与 rpm 包内置完整的 LibVLC 运行时（`/opt/subcraft/libvlc-runtime/lib`，库加插件目录，取自 Ubuntu 24.04，其 `libavcodec` 含 H.264/HEVC 解码器）：Fedora、Debian、Ubuntu 装好即可预览视频，不用再装 VLC 或 RPM Fusion 的 freeworld 解码器。包内每个库都写了 `$ORIGIN` 相对搜索路径，`VLC_PLUGIN_PATH` 指向包内插件目录，因此不依赖 `LD_LIBRARY_PATH`；`/opt/subcraft` 下的 `libvlc` / `libvlc.so` / `libvlc.so.5` 软链改为指向包内副本（LibVLCSharp 在 Linux 上不接受自定义运行时目录），系统库仍作为回退。rpm 不再弱依赖 `libavcodec-freeworld`，deb 不再建议装 `libvlc5` / `vlc-plugin-base`。

### 修复

- `subcraft --libvlc-probe` 支持可选的媒体文件：用 `vmem` 回调实际解一遍，报告帧数、画面尺寸与 LibVLC 警告，一帧都没拿到就返回非 0。CI 现在会先卸载系统 VLC 包，再装打好的 deb 并解一段生成的 H.264 片段，解码器缺失不会再被漏过。

## [0.1.2] - 2026-12-08

### 新增

- 提供 Linux x64 的 deb 与 rpm 安装包（NativeAOT 构建，安装后可用 `subcraft` 命令或应用菜单启动）；`package.yml` 新增 `linux` 任务，Linux 包与 Windows 包附到同一个 Release。

### 移除

- 发布产物精简为中国版与国际版两个包。此前额外的轻量包在 NativeAOT 下无法解码 mp3 与 mp4 等格式（NAudio 依赖 AOT 不支持的 COM 与非 blittable 结构体编组），实际只能打开 wav/aiff，因此不再发布。

### 修复

- LibVLC 不可用时的 NAudio 回退路径在 NativeAOT 下不再崩溃：改用自维护 WAVEHDR 的 winmm 输出；播放到结尾时位置能到总时长。
- Linux 安装包装好后打开视频提示「无法解码」：发行版的 VLC 包只提供 `libvlc.so.5`，而 .NET 解析 `DllImport("libvlc")` 时按可执行文件目录找库，现在由安装脚本（`/opt/subcraft/tools/link-libvlc.sh`）在 `/opt/subcraft` 补出无版本号的软链，入口脚本每次启动再跑一次以便 VLC 晚装也能自愈；视频组件不可用时的提示改为指向安装系统 VLC 并带上具体原因。Fedora 上的 H.264/HEVC 解码由 rpm 的弱依赖 `libavcodec-freeworld` 自动装上（被冲突跳过时用 `sudo dnf install libavcodec-freeworld --allowerasing`）。
- 新增 `subcraft --libvlc-probe` 自检命令：打印版本、`LD_LIBRARY_PATH`、各候选库名的加载器报错、运行时定位与 LibVLC 初始化结果；后端不可用时的界面提示会带上具体原因。CI 装包后用它验证 Linux 包能加载系统 LibVLC。

## [0.1.1] - 2026-12-05

### 新增

- 启动更快：播放引擎（LibVLC 或 WASAPI）改为首次载入媒体时创建，系统字体列表延迟到第一次打开字体下拉时才枚举。
- 版本档对比文档（`docs/editions.md`、`docs/editions.zh-CN.md`）与中文变更记录（`CHANGELOG.zh-CN.md`）。
- 发布说明改为从变更记录自动生成，并附带中英文的安装包选择指引。

### 变更

- 中国版改为读取 Gitee 上的静态清单（`update.json`）检查更新，不再走 GitHub Release 接口；清单支持 `publishedAt`。
- 更新下载优先选择与当前版本档匹配的安装包。
- 文档中的「国内版」统一改为「中国版」。

### 修复

- 国际版的更新下载链接不再指向中国版音频包。

## [0.1.0] - 2026-12-04

首个公开版本。

### 新增

- 字幕编辑：导入 `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt`，编辑序号、起止时间（`hh:mm:ss.fff`）与多行文本，支持搜索、插入、删除，60 步撤销/重做。
- 导出 SRT、WebVTT、ASS（UTF-8），可覆盖当前文件，也可选择格式另存。
- 媒体预览：载入视频或音频并与字幕同步播放，支持播放/暂停、拖动定位和 0.5×–2× 倍速。
- 视频通过动态加载的 LibVLC 运行时播放。
- 时间轴编辑：点击定位，拖动字幕块平移时间，拖动两侧改起止点，支持吸附、以鼠标为锚点缩放、`Shift + 滚轮` 平移、键盘微调（40 ms / 400 ms 步进）。
- 边缘自动滚动：把播放头或字幕块拖到时间轴左右边缘时，视图持续滚动。
- ASS 样式设置：8 套配色，以及字体（可搜索的系统字体下拉）、字号、粗体、描边、阴影、垂直边距与对齐方式，并在视频区实时预览。
- 拖放：把字幕或媒体文件拖入窗口即可载入，拖拽期间窗口高亮并模糊背景。
- 设置持久化：主题、界面语言、保留原换行、吸附、播放倍速、ASS 样式、面板尺寸、时间轴高度与折叠状态、搜索框状态、窗口大小与位置，全部可恢复默认。
- 清空工作区：清除字幕、媒体与编辑历史，保留界面偏好。
- 检查更新：读取 GitHub Release latest 清单（`tag_name` / `html_url` / `body` / `assets`）。
- 两个版本档——中国版（`cn`，默认中文）与国际版（`intl`，默认英文），各有独立配置文件与设置文件。
- `SubCraft.Installer` 命令行，用于准备 LibVLC 运行时（`list` / `install` / `clean`）。
- `publish.ps1` 生成各版本档的自包含裁剪包，可选压缩。
- GitHub Actions 打包工作流：推送 `v*` 标签即构建四个 zip 并附加到 Release，也可手动运行。
- 中英文终端用户文档（`docs/end-user-docs/`）。

### 变更

- 字幕列表改为差异增删（增量添加/删除/移动）而非整表重置，搜索、删除、撤销后滚动位置保持不变。
- 字幕块拖到其它条目之前时，列表立即按开始时间重排，且不会把列表拉回顶部。
- 拖动播放头时不再每次指针移动都 seek 播放引擎：纯音频会话松手时才定位，视频会话约 10 fps 刷新预览。
- 位置与时长文本只在显示值变化时才重新格式化。
- 发布默认启用裁剪（`-PublishTrimmed:$false` 可关闭），自包含包体积约减少 57%。
- 菜单、窗口按钮、下拉框的悬停与按下状态统一使用半透明遮罩色。
- README 默认英文，中文版为 `README.zh-CN.md`。

### 修复

- 国际版使用独立的设置文件，不再与中国版混用。
- 定位或恢复播放超过媒体末尾时不再出现异常行为。
- 删除字幕后选中相邻条目，而不是跳回第一条。
- 窗口按钮的悬停与按下高亮不再互相覆盖颜色。

[0.1.3]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.3
[0.1.2]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.2
[0.1.1]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.1
[0.1.0]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.0
