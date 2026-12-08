# SubCraft

English | [简体中文](README.zh-CN.md)

[![Release](https://img.shields.io/github/v/release/ke1020/SubCraft?display_name=tag&sort=semver)](https://github.com/ke1020/SubCraft/releases)
[![License](https://img.shields.io/github/license/ke1020/SubCraft)](LICENSE)

SubCraft is a local subtitle editor: open an existing subtitle file, check it against video or audio playback, fine-tune the text and timing in the list and on the timeline, then export to SRT / WebVTT / ASS. It is built with Avalonia 12 + .NET 10 on MVVM and ships as two editions: China (Chinese UI by default) and International (English UI by default). Packages are available for Windows 10/11 x64 (zip) and Linux x64 (deb / rpm).

> Current version 0.1.3. SubCraft does **not** do speech recognition, subtitle generation or AI translation; it is here to make subtitles you already have accurate and pleasant to read.

Release history: [CHANGELOG.md](CHANGELOG.md).

![SubCraft UI](docs/end-user-docs/intl/ui-en.jpg)

Project home: <https://github.com/ke1020/SubCraft> (mirror: <https://gitee.com/xkpro/sub-craft>)

Web edition: <https://github.com/ke1020/sub-craft-web> (mirror: <https://gitee.com/xkpro/sub-craft-web>)

## Features

- **Drag and drop**: drop subtitle or media files straight from Explorer onto the window — subtitles go to the list and media to the player, and both can be dropped at once; the window highlights and blurs its background while dragging.
- **Subtitle editing**: the list shows index, start/end time and multi-line text; times can be typed directly (`hh:mm:ss.fff`), with search, insert, delete and 60-step undo/redo.
- **Media preview**: load video or audio and play it in sync with the subtitles; play/pause, scrubbing and 0.5×–2× speed. In the video area, subtitles are previewed live using the current ASS style.
- **Timeline editing**: click to seek, drag a cue to shift it, drag its edges to change start/end; snapping, zoom anchored at the mouse position, `Shift + wheel` panning and keyboard nudging are supported.
- **ASS styles**: 8 color schemes plus font (searchable dropdown), size, bold, outline, shadow, vertical margin and alignment — previewed immediately and written to exported ASS files.
- **Multi-format export**: save as SRT, WebVTT or ASS in UTF-8; save overwrites the current path, while Save As lets you pick the format.
- **Clear workspace**: after confirmation, removes subtitles, media and edit history and returns to the empty startup state; interface preferences are kept.
- **Interface preferences**: dark/light theme, Chinese/English language, keep original line breaks, snapping, playback speed, panel sizes and window position — all remembered and restorable to defaults.
- **Update check**: check for updates from the settings panel; the download link opens in the system browser.

## Quick start

1. **Open subtitles** (`Ctrl+O`): pick a `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt` file. You can open subtitles without loading any media. Dragging subtitle or media files from Explorer onto the window loads them as well, and both can be dropped together.
2. **Load media** (`Ctrl+M`, optional): pick a video or audio file to align timing against. Video playback relies on LibVLC — see below.
3. **Edit**: change text and times in the list on the right; drag cue bubbles on the timeline at the bottom, and the current subtitle is highlighted as the playhead moves.
4. **Export** (`Ctrl+S`): overwrites the existing file when a path is known; on first save, or via the arrow next to "Save", use Save As and choose the format.

## Subtitle formats

| Operation | Formats |
| --- | --- |
| Import | `.srt`, `.vtt`, `.ass`, `.ssa`, `.txt` |
| Export | `.srt`, `.vtt`, `.ass` |
| Encoding | UTF-8 (BOM stripped on read, no BOM on write) |

Importing ASS/SSA only takes the time and text of `Dialogue` lines; `{}` override tags are stripped. Exported ASS always uses a single `Default` style from the settings. `.txt` is parsed with SRT syntax. Accepted time forms: `hh:mm:ss.fff`, `h:mm:ss.fff`, `hh:mm:ss.ff`, `mm:ss.fff`; commas are converted to dots automatically.

## Keyboard shortcuts

Active while the window is focused (no global system hotkeys):

| Key | Action |
| --- | --- |
| `Ctrl+O` | Open subtitles |
| `Ctrl+M` | Load media |
| `Ctrl+S` | Save |
| `Ctrl+Enter` | Insert a subtitle at the playhead (2 s by default) |
| `Ctrl+P` / `Space` | Play / pause |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` / `Ctrl+Shift+Z` | Redo |
| `Ctrl++` / `Ctrl+-` | Zoom the timeline in / out |
| `Ctrl+0` | Fit all (reset zoom) |
| `Ctrl+F` | Show / hide search |
| `Ctrl+T` | Expand / collapse the timeline |
| `Delete` | Delete the selected subtitle (when the timeline has focus) |

Fine adjustments when the timeline has focus (step 40 ms, 400 ms with `Shift`):

| Key | Action |
| --- | --- |
| `Ctrl+←/→` | Shift the whole cue by ±0.04 s |
| `Shift+←/→` | Shift the whole cue by ±0.4 s |
| `Alt+←/→` | Change the start time only by ±0.04 s |
| `Ctrl+Alt+←/→` | Change the end time only by ±0.04 s |

Mouse: click the ruler to seek; drag the playhead to the left or right edge and the view scrolls along. Drag the middle of a bubble to shift the cue, its edges to change start/end. Wheel zooms, `Shift + wheel` pans. Drag the splitters to resize the subtitle list and timeline. Drag the title bar to move the window, double-click it to maximize. Dropping subtitle or media files onto the window loads them.

## Settings and configuration

Settings cover theme, UI language, keep original line breaks (when off, multi-line text is merged — only for subtitles opened afterwards), drag snapping, playback speed, ASS style (palette/font/size/bold/outline/shadow/margin/alignment), panel width, timeline height and collapsed state, search box state, and window size and position.

Settings are saved immediately under `%APPDATA%\SubCraft\`:

- China edition: `settings.json`
- International edition: `settings.intl.json` (the two editions are fully independent)

Edition information comes from `subcraft.json` next to the executable (copied from `subcraft.cn.json` or `subcraft.intl.json`): `defaultLanguage`, `officialWebsite`, `usageDocs`, `updateManifest` (a GitHub "release latest" endpoint, parsed for `tag_name` / `html_url` / `body` / `assets`), plus the edition id, app name, version and repository links. UI language packs live in `lang/zh-CN.json` and `lang/en-US.json`, falling back to Chinese when missing.

## Video playback and LibVLC

Video decoding uses the LibVLC native runtime (loaded dynamically, never statically linked). It is looked up in this order:

1. The directory from the `SUBCRAFT_LIBVLC_DIR` environment variable (or its `<rid>` / `lib` subdirectory)
2. `libvlc-runtime\lib` next to the executable (this is where the Linux packages ship their runtime), then `libvlc\<rid>`
3. `%LOCALAPPDATA%\SubCraft\runtime\libvlc\<rid>`
4. On Linux, the system `libvlc.so.5` / `libvlc.so`

The deb and rpm packages bundle a complete LibVLC runtime in `/opt/subcraft/libvlc-runtime/lib` — the libraries plus the plugin tree under `lib/vlc/plugins`, collected on Ubuntu 24.04, whose `libavcodec` ships the H.264/HEVC decoders that Fedora's `ffmpeg-free` lacks. Video preview therefore works out of the box on every distribution, with no VLC packages or RPM Fusion codecs to install. `packaging/linux/bundle-libvlc.sh` produces that runtime on the build machine.

Three details make the bundled copy win over any system VLC. Every bundled library carries an `$ORIGIN` rpath, so its dependencies resolve inside the bundle without `LD_LIBRARY_PATH`. `VLC_PLUGIN_PATH` is pointed at the bundled plugin tree before LibVLC initializes, because LibVLC only scans the plugin directory compiled into it. And the install script (`packaging/linux/link-libvlc.sh`, re-run by the launcher) creates `libvlc` / `libvlc.so` / `libvlc.so.5` symlinks in `/opt/subcraft` pointing at the bundled `libvlc.so.5`: LibVLCSharp refuses a custom library directory on Linux, and .NET resolves `DllImport("libvlc")` against the executable's directory, so the name has to resolve there. On the first call the app also loads the bundled `libvlc.so.5` by absolute path, which pins the copy the later name lookup reuses.

Without a bundled runtime (a source build, for instance) the same script falls back to the system library, and the symlinks point at `/usr/lib64` or `/usr/lib/x86_64-linux-gnu`.

To diagnose a machine where video still will not decode, run `subcraft --libvlc-probe [media]`: it prints the version, `LD_LIBRARY_PATH`, the loader's own error for each candidate library name, the located runtime, and whether LibVLC initializes. Given a media file it then decodes it through a `vmem` callback and reports how many frames arrived, the picture size and any LibVLC warnings. It exits non-zero when initialization or decoding fails, so CI runs it against the freshly built deb with a generated H.264 clip after purging the system VLC packages.

Official release packages bundle a trimmed LibVLC runtime and work out of the box. When building yourself, prepare the runtime with the installer CLI first:

```powershell
dotnet run --project src/SubCraft.Installer -- list
dotnet run --project src/SubCraft.Installer -- install win-x64
```

Video is played through the dynamically loaded LibVLC runtime (see `src/SubCraft.Installer`). Without an available backend, video cannot be decoded, but subtitle editing still works. Apart from "check for updates" and the installer downloading LibVLC, the app does not access the network.

## Building from source

The .NET 10 SDK is required (see `global.json`: `10.0.100` with `latestFeature` roll-forward):

```bash
dotnet build SubCraft.sln
dotnet run --project src/SubCraft.App
```

The solution contains three projects:

| Project | Description |
| --- | --- |
| `src/SubCraft.Core` | Subtitle models, SRT/VTT/ASS parsing and serialization, ASS styles |
| `src/SubCraft.App` | Avalonia desktop application |
| `src/SubCraft.Installer` | CLI that prepares the LibVLC runtime |

Main app build switches:

| Property | Values | Description |
| --- | --- | --- |
| `Edition` | `cn` (default) / `intl` | Edition; determines default language, website and update configuration |

Example: `dotnet build src/SubCraft.App -p:Edition=intl`.

## Publishing

`packaging/windows/publish.ps1` produces self-contained builds by default and creates two folders per target platform: `cn` and `intl`, written to `publish\<rid>\<edition>`. LibVLC plugins are copied into each package.

```powershell
./packaging/windows/publish.ps1                              # win-x64, both editions, self-contained
./packaging/windows/publish.ps1 -Rids win-x64 -Zip           # also produce portable zip packages
./packaging/windows/publish.ps1 -Edition intl                # international edition only
./packaging/windows/publish.ps1 -FrameworkDependent          # framework-dependent, smaller download
./packaging/windows/publish.ps1 -PublishTrimmed:$false -Zip  # disable trimming (enabled by default)
```

Available parameters: `-Rids`, `-Edition`, `-FrameworkDependent`, `-PublishTrimmed` (on by default; pass `-PublishTrimmed:$false` to disable), `-OutputRoot`, `-LibVlcRoot`, `-Zip`. Output is a portable "folder + optional zip"; unzip and run the executable inside.

Linux deb/rpm packages need NativeAOT linking on Linux, so they are built by CI. Locally on a Linux host:

```bash
dotnet publish src/SubCraft.App -c Release -r linux-x64 --self-contained true -p:Edition=cn -p:PublishAot=true -o out/cn
./packaging/linux/bundle-libvlc.sh dist/libvlc              # needs patchelf + libvlc5 + vlc-plugin-base
./packaging/linux/build-packages.sh out/cn 0.1.3 cn dist dist/libvlc
# writes subcraft-cn_0.1.3_amd64.deb and subcraft-cn-0.1.3-1.x86_64.rpm with the runtime inside
```

Pushing a `v*` tag triggers the GitHub Actions packaging workflow (`package.yml`): the `linux` job publishes both editions for linux-x64 and builds deb/rpm, the `windows` job prepares the LibVLC runtime and runs `./packaging/windows/publish.ps1 -Rids win-x64 -Zip`, and all assets (two Windows zips, two deb, two rpm) are attached to the same release. You can also run it manually from the Actions page, with trimming optionally disabled.

## Known limitations

- No speech recognition, subtitle generation or AI translation.
- ASS import drops the original styles and override tags; re-export always uses the single style from the current settings, and SSA export is not supported.
- Playback depends on LibVLC; when it is unavailable the app falls back to a silent preview and only subtitle editing remains.
- No global hotkeys, tray residency, autosave or batch processing; shortcuts only work inside the window, and the undo stack is not persisted.
- The timeline length is the longer of the loaded media duration and the last subtitle's end time; it is empty when neither is loaded.

## License

SubCraft itself is licensed under the [Apache License 2.0](LICENSE). Third-party components (including LibVLC, dynamically loaded under LGPL-2.1) are covered in [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES.md](src/SubCraft.App/THIRD-PARTY-NOTICES.md).
