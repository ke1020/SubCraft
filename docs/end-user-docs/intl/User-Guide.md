# SubCraft User Guide

SubCraft is a local subtitle editor: open an existing subtitle file, review it against a video or audio track, fine-tune text and timing in the list and on the timeline, then export as SRT / WebVTT / ASS.

> SubCraft does not provide speech recognition, subtitle generation, or AI translation — it focuses on making existing subtitles accurate and polished. Except for "Check for updates", the app runs fully offline and never uploads your data.

![SubCraft interface](ui-en.jpg)

---

## 1. Download & Install

### System requirements

- Windows 10 / Windows 11, x64 only.
- Other operating systems and architectures are out of scope.

### Download

The international build is distributed through GitHub Releases only.

1. Open <https://github.com/ke1020/SubCraft/releases/latest>.
2. Download the latest Windows x64 package: the Full build for video, or the Lite build for audio only.
3. Extract the archive to any folder — no installer is required.

### Full and Lite builds

| Package | Description |
| --- | --- |
| Full | Includes video playback, works out of the box. Recommended |
| Lite | Smaller download, audio playback only. Ideal for audio-only subtitles |

### Installation steps

1. Extract the archive to a normal folder, for example `D:\Apps\SubCraft`.
2. Run `SubCraft.exe` from the folder (`SubCraft.Audio.exe` for the Lite build).
3. If Windows warns about an unknown publisher, choose "More info" → "Run anyway".

### Uninstall and cleanup

- Delete the program folder to uninstall.
- To also remove settings, delete `%APPDATA%\SubCraft\`.

---

## 2. Quick Start

1. **Open subtitles** (`Ctrl+O`): pick a `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt` file. You can open subtitles without loading any media.
2. **Load media** (`Ctrl+M`, optional): pick a video or audio file to review timing against the picture or sound.
   - Faster way: **drag files from Explorer into the window** — subtitles and media can be dropped together.
3. **Edit**: change text and times in the list on the right; drag bubbles on the timeline at the bottom. The current subtitle is highlighted automatically as the playhead moves.
4. **Export** (`Ctrl+S`): saves over the original file once a path exists; use the arrow next to "Save" to save as a different format.

---

## 3. Interface Overview

- **Toolbar (top)**: open subtitles, load media, save / save as, and settings.
- **Preview area (left)**: the video picture or an audio placeholder, rendering subtitles live with the current ASS style.
- **Cue list (right)**: every subtitle with index, start/end time, and text — all editable in place.
- **Timeline (bottom)**: overview of all cues; drag to adjust timing. Use the splitters to resize the list and timeline, or collapse it (`Ctrl+T`).

---

## 4. Editing Subtitles

- **Text**: click an entry in the list and type; multi-line text is supported.
- **Times**: type `hh:mm:ss.fff` directly; `h:mm:ss.fff`, `hh:mm:ss.ff` and `mm:ss.fff` are also accepted, and commas are converted to dots automatically (e.g. `00:01:23,456`).
- **Insert**: `Ctrl+Enter` inserts a 2-second subtitle at the playhead.
- **Delete**: select and press `Delete` (while the timeline has focus).
- **Undo/Redo**: `Ctrl+Z` / `Ctrl+Y` (or `Ctrl+Shift+Z`), up to 60 steps.
- **Search**: `Ctrl+F` shows the search box; search by text or time.
- **Time range**: the end time must be later than the start time; invalid input is flagged.

---

## 5. Using the Timeline

**Mouse**:

- Click the ruler: move the playhead there.
- Drag the playhead to either edge of the timeline: the view scrolls automatically while the playhead keeps following the edge.
- Drag the middle of a bubble: move the whole subtitle.
- Drag the left/right edge of a bubble: change start/end time.
- Drag a subtitle beyond the end of the video: allowed — subtitles may exceed the media length (see FAQ #4).
- Mouse wheel: zoom around the cursor; `Shift + wheel`: pan the view.

**Keyboard nudging** (timeline focused; step is 40 ms, hold `Shift` for 400 ms):

| Keys | Action |
| --- | --- |
| `Ctrl+←/→` | Shift the whole subtitle |
| `Shift+←/→` | Shift the whole subtitle (large step) |
| `Alt+←/→` | Change start time only |
| `Ctrl+Alt+←/→` | Change end time only |

**Snapping**: when enabled, dragging snaps to nearby edges (toggle in settings or on the toolbar).

---

## 6. Playback & Preview

- **Play / pause**: `Ctrl+P` or `Space`.
- **Seeking**: drag the slider on the transport bar; playback is limited to the media's actual length.
- **Speed**: 0.5×–2×, selectable on the transport bar.
- **Live preview**: the video picture renders subtitles with the current ASS style — what you see is what you export.
- **Zoom**: `Ctrl++` / `Ctrl+-` zoom the timeline, `Ctrl+0` fits everything.

---

## 7. Exporting Subtitles

| Action | Formats |
| --- | --- |
| Import | `.srt`, `.vtt`, `.ass`, `.ssa`, `.txt` |
| Export | `.srt`, `.vtt`, `.ass` |
| Encoding | UTF-8 (BOM removed automatically) |

- `Ctrl+S`: overwrites the original file in its current format.
- Arrow next to "Save": save as — choose any supported format and location.

---

## 8. Settings

Click the gear icon on the toolbar to open the settings panel:

- **Dark theme**: switch between dark and light.
- **Language**: 中文 / English.
- **Keep original line breaks**: when off, multi-line subtitles are merged into one line (applies to files opened afterwards).
- **ASS style**: 8 color schemes; font (searchable dropdown), size, bold, outline, shadow, vertical margin, and alignment. Changes preview instantly and are written into the exported ASS.
- **Restore defaults**: reset every preference (including panel sizes and window position memory).

All settings are saved automatically and restored on the next launch, in `%APPDATA%\SubCraft\settings.intl.json`.

---

## 9. Keyboard Shortcuts

| Keys | Action |
| --- | --- |
| `Ctrl+O` | Open subtitles |
| `Ctrl+M` | Load media |
| `Ctrl+S` | Save |
| `Ctrl+Enter` | Insert a subtitle at the playhead |
| `Ctrl+P` / `Space` | Play / pause |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` / `Ctrl+Shift+Z` | Redo |
| `Ctrl++` / `Ctrl+-` | Zoom timeline in / out |
| `Ctrl+0` | Fit all |
| `Ctrl+F` | Show / hide search |
| `Ctrl+T` | Expand / collapse timeline |
| `Delete` | Delete the selected subtitle (timeline focused) |

---

## 10. FAQ

**1. The video picture won't play?**

Make sure you downloaded the Full package (it bundles the video decoding runtime). The Lite package supports audio only. If decoding is unavailable, the app falls back to a silent preview — subtitle editing keeps working.

**2. Picture but no sound, or sound but no picture?**

Video and audio decoding are independent: unsupported video falls back to audio preview; undecodable audio switches to silent preview. Try common formats such as MP4 / MKV / MP3 / WAV.

**3. Dragging files in does nothing?**

Check the formats: subtitles `.srt` / `.vtt` / `.ass` / `.ssa` / `.txt`; media `.mp4` / `.mkv` / `.mov` / `.avi` / `.webm` / `.mp3` / `.wav` / `.m4a` / `.aac` / `.flac` / `.ogg`. While dragging, the window highlights with "Drop to load file".

**4. The playhead can't go past the end of the video?**

That's by design: subtitles may extend beyond the media (the timeline shows everything), but playback always follows the media's actual length. The extra range is for editing only.

**5. Want to start over?**

Click "Restore defaults" at the bottom of the settings panel. It clears all remembered preferences (theme, panel sizes, window position) and cannot be undone.

**6. The timeline looks short without media?**

The timeline spans whichever is longer: the loaded media duration or the end time of the last subtitle. With neither loaded it is empty, and adapts automatically once content is loaded.

---

## 11. Known Limitations

- No speech recognition, subtitle generation, or AI translation.
- Importing ASS/SSA keeps only times and text; existing styles and override tags are dropped, and export always uses the single style from settings. Exporting SSA is not supported.
- Shortcuts work inside the window only (no global hotkeys); undo history is not kept across sessions; there is no autosave — remember to save manually.

---

## 12. Feedback & Updates

- **Check for updates**: click "Check for updates" in the settings panel; when a new version is available you can jump straight to the download page.
- **Website**: <https://www.xkapp.dev>
- **Issue tracker**: <https://github.com/ke1020/SubCraft/issues>
