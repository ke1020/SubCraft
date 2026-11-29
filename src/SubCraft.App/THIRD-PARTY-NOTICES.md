# 第三方开源许可 / Third-Party Notices

SubCraft 本体采用 **Apache License 2.0**（完整文本见仓库根目录 `LICENSE`）。

本软件使用或分发了以下第三方组件。各组件的许可证全文随发布包附带于 `LICENSES/` 目录。

## 组件清单 / Components

| 组件 | 版本 | 许可证 | 版权 / 项目 |
| --- | --- | --- | --- |
| Avalonia（Avalonia、Avalonia.Desktop、Avalonia.Themes.Fluent、Avalonia.Fonts.Inter 及 Avalonia.* 平台包） | 12.1.4 | MIT | Avalonia Team — https://avaloniaui.net |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Microsoft — https://github.com/CommunityToolkit/dotnet |
| Fluent System Icons 图标轮廓（取自 FluentIcons.Resources.Avalonia，仅图标路径内联在源码中，不再分发该组件） | 2.1.345 | MIT | davidxuang — https://github.com/davidxuang/FluentIcons |
| NAudio（NAudio、NAudio.Core、NAudio.Wasapi、NAudio.WinMM、NAudio.Asio、NAudio.Midi） | 2.2.1 | MIT | Mark Heath & Contributors — https://github.com/naudio/NAudio |
| Microsoft.Extensions.DependencyInjection（含 .Abstractions） | 10.0.0 | MIT | Microsoft — https://github.com/dotnet/dotnet |
| SkiaSharp（含各平台 NativeAssets） | 3.119.4 | MIT | Microsoft — https://github.com/mono/SkiaSharp |
| HarfBuzzSharp（含各平台 NativeAssets） | 8.3.1.3 | MIT | Microsoft — https://github.com/mono/SkiaSharp |
| MicroCom.Runtime | 0.11.6 | MIT | MicroCom.Runtime |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tom Deseyn — https://github.com/tmds/Tmds.DBus |
| ANGLE（Avalonia.Angle.Windows.Natives） | 2.1.27548.20260419 | BSD-3-Clause | The ANGLE Project Authors — https://github.com/google/angle |
| LibVLCSharp | 3.10.2 | LGPL-2.1-or-later | VideoLAN — https://code.videolan.org/videolan/LibVLCSharp |
| LibVLC（VideoLAN.LibVLC.Windows，原生运行时） | 3.0.24 | LGPL-2.1-or-later | VideoLAN — https://www.videolan.org |

## 许可证全文 / Full license texts

- `LICENSES/mit.txt` — MIT License
- `LICENSES/bsd-3-clause.txt` — BSD 3-Clause License（ANGLE）
- `LICENSES/lgpl-2.1.txt` — GNU Lesser General Public License v2.1（LibVLCSharp / LibVLC）
- `LICENSES/apache-2.0.txt` — Apache License 2.0

## LibVLC / LGPL 特别说明

SubCraft 通过 `SubCraft.Installer` 在用户计算机上单独下载并安装 LibVLC 原生运行时（`VideoLAN.LibVLC.Windows`），
运行时以下载得到的动态链接库方式加载，不静态链接进本程序，用户可自行替换为兼容版本的 LibVLC。

- LibVLC 源码：https://code.videolan.org/videolan/vlc
- LGPL-2.1 许可证全文：https://www.gnu.org/licenses/old-licenses/lgpl-2.1.txt
- 本程序对 LibVLC 的使用遵循 LGPL-2.1-or-later 第 6 条关于“动态链接”的规定。

如对上述许可见解有疑问，请联系项目维护者。