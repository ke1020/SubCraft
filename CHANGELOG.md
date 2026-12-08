# Changelog

All notable changes to SubCraft are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.3] - 2026-12-08

### Changed

- The deb and rpm packages now ship a complete LibVLC runtime under `/opt/subcraft/libvlc-runtime/lib` (libraries plus the plugin tree, collected on Ubuntu 24.04, whose `libavcodec` includes the H.264/HEVC decoders): video preview works right after installation on Fedora, Debian and Ubuntu alike, with no VLC packages or RPM Fusion codecs to install. Every bundled library carries an `$ORIGIN` rpath and `VLC_PLUGIN_PATH` points at the bundled plugins, so no `LD_LIBRARY_PATH` is needed; the `libvlc` / `libvlc.so` / `libvlc.so.5` symlinks in `/opt/subcraft` now point at the bundled copy (LibVLCSharp rejects a custom directory on Linux), with the system library kept as a fallback. The rpm no longer recommends `libavcodec-freeworld`, and the deb no longer recommends `libvlc5` / `vlc-plugin-base`.

### Fixed

- `subcraft --libvlc-probe` accepts an optional media file: it decodes it through a `vmem` callback and reports the frame count, picture size and LibVLC warnings, exiting non-zero when nothing arrives. CI now purges the system VLC packages, installs the built deb and decodes a generated H.264 clip, so a missing decoder can no longer slip through.

## [0.1.2] - 2026-12-08

### Added

- Linux x64 packages in deb and rpm format (NativeAOT builds, launched from the application menu or the `subcraft` command); `package.yml` gains a `linux` job and attaches the Linux packages to the same release as the Windows zips.

### Removed

- Releases now ship one package per edition (China and International). The extra lightweight package is gone: under NativeAOT it could not decode MP3 or MP4 audio (NAudio needs COM and non-blittable struct marshalling, which AOT does not support), so it only worked for WAV/AIFF.

### Fixed

- The NAudio fallback used when LibVLC is unavailable no longer crashes under NativeAOT; it writes audio through a winmm output with hand-managed WAVEHDR buffers, and playback position now reaches the full duration at the end of a file.
- Opening a video in the Linux packages no longer fails: distribution VLC packages only ship `libvlc.so.5` while .NET resolves `DllImport("libvlc")` against the executable's directory, so the install script (`/opt/subcraft/tools/link-libvlc.sh`) creates unversioned symlinks next to the binary and the launcher re-runs it on every start, which also heals when VLC is installed later. The message shown when the backend is missing now points at installing the system VLC and carries the underlying reason. The rpm recommends RPM Fusion's `libavcodec-freeworld` so H.264/HEVC decoding works out of the box; if a conflict with an installed `libavcodec-free` makes dnf skip it, run `sudo dnf install libavcodec-freeworld --allowerasing`.
- New `subcraft --libvlc-probe` self-check: it prints the version, `LD_LIBRARY_PATH`, the loader's error for each candidate library name, the located runtime and whether LibVLC initializes; the in-app message for a missing backend now carries the underlying reason. CI installs the built deb and runs the probe.

## [0.1.1] - 2026-12-05

### Added

- Faster startup: the playback engine (LibVLC or WASAPI) is created when the first media file is loaded instead of at launch, and the system font list is enumerated only when the font dropdown is first opened.
- Edition comparison docs (`docs/editions.md`, `docs/editions.zh-CN.md`) and a Chinese changelog (`CHANGELOG.zh-CN.md`).
- Release notes are now generated from the changelogs, with bilingual guidance on which package to download.

### Changed

- The China edition checks for updates through a static manifest on Gitee (`update.json`) instead of the GitHub release API; manifests may carry `publishedAt`.
- Update downloads prefer the package matching the current edition.
- The documentation now says "China edition" instead of "domestic edition".

### Fixed

- The international edition's update link no longer points at another edition's package.

## [0.1.0] - 2026-12-04

First public release.

### Added

- Subtitle editing: import `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt`, edit index, start/end time (`hh:mm:ss.fff`) and multi-line text, search, insert and delete cues, with a 60-step undo/redo stack.
- Export to SRT, WebVTT and ASS in UTF-8, either overwriting the current file or using Save As with a chosen format.
- Media preview: load video or audio and play it in sync with the subtitles, with play/pause, scrubbing and 0.5×–2× speed.
- Video playback through the dynamically loaded LibVLC runtime.
- Timeline editor: click to seek, drag a cue to shift it, drag its edges to change start/end, snapping, mouse-anchored zoom, `Shift + wheel` panning, and keyboard nudging (40 ms / 400 ms steps).
- Edge auto-scroll: dragging the playhead or a cue to the left/right edge of the timeline scrolls the view continuously.
- ASS style settings: 8 color schemes plus font (searchable system font dropdown), size, bold, outline, shadow, vertical margin and alignment, previewed live in the video area.
- Drag and drop: dropping subtitle or media files onto the window loads them, with the window highlighted and its background blurred while dragging.
- Settings persistence: theme, UI language, keep-original-line-breaks, snapping, playback speed, ASS style, panel sizes, timeline height and collapsed state, search box state, window size and position — all restorable to defaults.
- Clear workspace command that removes subtitles, media and edit history while keeping interface preferences.
- Update check using a GitHub "release latest" manifest (`tag_name` / `html_url` / `body` / `assets`).
- Two editions — China (`cn`, Chinese UI by default) and International (`intl`, English UI by default) — with separate `subcraft.json` edition files and independent settings files.
- `SubCraft.Installer` CLI for preparing the LibVLC runtime (`list` / `install` / `clean`).
- `publish.ps1` producing self-contained, trimmed builds per edition, with optional zip packaging.
- GitHub Actions packaging workflow: pushing a `v*` tag builds all four zips and attaches them to the release; can also be run manually.
- End-user documentation in Chinese and English (`docs/end-user-docs/`).

### Changed

- Subtitle list updates are diff-based (incremental add/remove/move) instead of a full reset, so the scroll position survives searching, deleting and undoing.
- Dragging a cue past its neighbours re-sorts the list by start time immediately, without resetting the scroll position.
- Seeking while dragging the playhead no longer hits the playback engine on every pointer move: audio-only sessions defer the seek to release, video sessions refresh the preview at ~10 fps.
- Position and duration labels are only re-formatted when their displayed value changes.
- Publishing is trimmed by default (`-PublishTrimmed:$false` to disable), reducing the self-contained package by roughly 57%.
- Hover and pressed states across menus, window buttons and combo boxes use a unified translucent wash color.
- README is now English by default, with a Chinese translation in `README.zh-CN.md`.

### Fixed

- The international edition now uses its own settings file instead of sharing the China edition's settings.
- Seeking or resuming playback past the end of the media no longer misbehaves.
- Deleting a cue selects the adjacent cue instead of jumping back to the first row.
- Hover/pressed highlighting no longer overrides each other's colors on window buttons.

[0.1.3]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.3
[0.1.2]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.2
[0.1.1]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.1
[0.1.0]: https://github.com/ke1020/SubCraft/releases/tag/v0.1.0
