# CryoUtils CLI & Windows Context Menu Reference

CryoUtils can be automated directly from the command line, scripts, or Windows Explorer right-click menus without opening the full dashboard.

Default installed path:
```powershell
$cryo = "$env:LOCALAPPDATA\Programs\CryoUtils\CryoUtils.exe"
```

---

## 1. Startup & Utility Flags

| Flag | Behavior |
| :--- | :--- |
| *(no args)* | Launches CryoUtils (or activates the running tray instance to show the dashboard). |
| `--background` / `--minimized` / `--tray` | Starts directly in the system tray without opening the dashboard window. |
| `--capture` | Opens the screen capture overlay immediately and exits after the shot completes. |
| `--safe-mode` | Resets pinned-window click-through, opacity (`100%`), border, and pin restore, then launches normally. |
| `--register-startup-admin ["<exe>"]` | Registers the elevated Windows Task Scheduler logon task (`\CryoUtils`, `HighestAvailable`). |
| `--unregister-startup-admin` | Removes the `\CryoUtils` scheduled task and Registry `Run` entry. |
| `--uninstall-cleanup` | Unregisters Windows Explorer context menus and removes all startup entries. |

---

## 2. File & Folder CLI Actions (`--action`)

Syntax:
```powershell
CryoUtils.exe --action <action_id> "<file_or_folder_path>"
```

- Output files are created alongside the input file (collision-safe `_2`, `_3` suffixes if needed).
- Exit code is `0` on success and `1` on error (errors are logged to `cli.log` beside `CryoUtils.exe`).

### Images & OCR
| Action ID | Output / Behavior |
| :--- | :--- |
| `quick-compress` | Balanced compression → `<name>_min.<ext>` |
| `convert-to-png` | Converts image → `<name>.png` |
| `convert-to-jpg` | Converts image → `<name>.jpg` |
| `convert-to-webp` | Converts image → `<name>.webp` |
| `convert-to-ico` | Converts image → `<name>.ico` |
| `resize-50` | Scales to 50% → `<name>_50pct.<ext>` |
| `resize-1920` | Fits width to 1920px → `<name>_1920w.<ext>` |
| `resize-512` | Fits max side to 512px → `<name>_512px.<ext>` |
| `remove-bg` | Removes solid/edge background → `<name>_nobg.png` |
| `trim-alpha` | Crops transparent margins → `<name>_trimmed.png` |
| `flatten-white` | Flattens transparency onto white → `<name>_flat.jpg` |
| `strip-exif` | Removes EXIF/metadata → `<name>_clean.<ext>` |
| `gif-frames` | Extracts all GIF frames → `<name>_frames\` |
| `img-to-pdf` | Wraps image into PDF → `<name>.pdf` |
| `ocr-text` | Extracts text (local Windows OCR), copies to clipboard, and opens editor window |
| `scan-qr` | Decodes QR code from image and opens result window |
| `pin-image` | Pins image as an always-on-top floating window |
| `copy-pixels` | Copies decoded image bitmap to clipboard |
| `copy-base64` | Copies Base64 `data:image/...` URI to clipboard |

### PDF Tools
| Action ID | Output / Behavior |
| :--- | :--- |
| `pdf-to-png` | Renders every PDF page as PNG → `<name>_pages\` |
| `pdf-to-jpg` | Renders every PDF page as JPG → `<name>_pages\` |
| `compress-pdf` | Compresses embedded page images → `<name>_compressed.pdf` |
| `pdf-grayscale` | Converts PDF pages to grayscale → `<name>_grayscale.pdf` |
| `pdf-rotate-90` | Rotates all pages 90° clockwise → `<name>_rot90.pdf` |
| `pdf-rotate-180` | Rotates all pages 180° → `<name>_rot180.pdf` |

### Video & Audio
| Action ID | Output / Behavior |
| :--- | :--- |
| `video-compress` | Re-encodes video for Discord/sharing → `<name>_compressed.mp4` |
| `video-mute` | Strips audio track → `<name>_muted.mp4` |
| `video-thumbnail` | Extracts preview frame → `<name>_thumb.jpg` |
| `video-to-gif` | Converts video to animated GIF → `<name>.gif` |
| `video-to-mp3` | Extracts audio as MP3 → `<name>.mp3` |
| `audio-to-mp3` | Converts audio → `<name>.mp3` |
| `audio-to-wav` | Converts audio → `<name>.wav` |
| `audio-to-m4a` | Converts audio → `<name>.m4a` |

### Developer, Text & Checksums
| Action ID | Output / Behavior |
| :--- | :--- |
| `text-to-qr` | Generates QR code from `.txt` / `.md` / `.csv` content |
| `json-pretty` | Pretty-prints JSON → `<name>.pretty.json` |
| `json-minify` | Minifies JSON → `<name>.min.json` |
| `xml-pretty` | Pretty-prints XML → `<name>.pretty.xml` |
| `hash-sha256` | Computes SHA-256 and copies hex digest to clipboard |
| `hash-md5` | Computes MD5 and copies hex digest to clipboard |

### Folder Batch Actions & Sharing
| Action ID | Output / Behavior |
| :--- | :--- |
| `dir-imgs-pdf` | Merges sorted folder images into `<folder>_merged.pdf` |
| `dir-imgs-gif` | Builds animated GIF from folder images → `<folder>.gif` |
| `dir-compress-imgs` | Batch-compresses all images in folder → `_compressed\` |
| `upload-file` | Uploads file using configured provider (requires explicit upload consent) |

---

## 3. PowerShell Examples

```powershell
$cryo = "$env:LOCALAPPDATA\Programs\CryoUtils\CryoUtils.exe"

# Convert an image to WebP
& $cryo --action convert-to-webp "C:\Pictures\banner.png"

# Compress a PDF
& $cryo --action compress-pdf "C:\Docs\report.pdf"

# Merge all images in a folder into one PDF
& $cryo --action dir-imgs-pdf "C:\Scans\Chapter1"

# Extract OCR text from a screenshot
& $cryo --action ocr-text "C:\Pictures\CryoUtils\shot.png"

# Copy SHA-256 hash of an installer
& $cryo --action hash-sha256 "C:\Downloads\setup.exe"
```

---

## 4. Windows Explorer Context Menu

Enable **Settings → General → Windows Explorer context menu** to add per-user (`HKCU\Software\Classes`) right-click menus without requiring administrator rights:

| File / Target | `CryoUtils` Menu Actions | `CryoUtils Convert` Submenu |
| :--- | :--- | :--- |
| **Images** (`.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp`, `.ico`, `.jfif`) | Pin on screen, Compress, OCR, Scan QR, Remove BG, Trim alpha, Flatten white, Strip EXIF, Resize (`50%`, `1920px`, `512px`), Copy Pixels / Base64, Upload | Convert to `PNG`, `JPG`, `WebP`, `ICO`, `PDF` |
| **GIF** (`.gif`) | Pin, Compress, Extract frames, Copy Base64, Upload | Convert to `PNG`, `JPG`, `WebP`, `PDF` |
| **PDF** (`.pdf`) | PDF → PNG, PDF → JPG, Compress PDF, Grayscale, Rotate 90°/180°, Upload | — |
| **Video** (`.mp4`, `.mkv`, `.avi`, `.mov`, `.webm`) | Compress for Discord, Mute audio, Save thumbnail, Upload | Video → `GIF`, `MP3` |
| **Audio** (`.mp3`, `.wav`, `.m4a`, `.flac`, `.ogg`, `.aac`) | Upload | Convert to `MP3`, `WAV`, `M4A` |
| **JSON / XML** (`.json`, `.xml`) | Pretty-print, Minify (JSON), SHA-256, MD5, Upload | — |
| **Text / Markdown** (`.txt`, `.md`, `.csv`) | Text → QR, SHA-256, MD5, Upload | — |
| **Any File** (`*`) | Copy SHA-256, Copy MD5, Upload | — |
| **Folders** | Merge images → PDF, Images → GIF, Batch-compress images | — |
