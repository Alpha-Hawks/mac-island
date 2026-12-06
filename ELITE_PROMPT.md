# NotchPixel — Elite Recreation Master Prompt

> **How to use this prompt:** Paste the entire prompt below into your coding agent (or ask me to start executing **Phase 1** directly in `c:\PROJECTSS\notchpixel`). Everything below is grounded directly in the analyzed screenshots and settings recording, engineered for native Windows 11 performance and polish.

---

## MASTER PROMPT (COPY FROM HERE)

```markdown
You are a Principal Windows Systems Engineer, Graphics Architect, and Motion-Design UI Specialist.
Build a production-grade, native Windows 11 Dynamic Island / MacBook-style Notch desktop utility ("NotchIsland" / "NotchPixel") from scratch.

This is NOT a toy prototype. It must feel indistinguishable from a flagship native macOS/Apple-grade desktop utility: razor-sharp at every DPI, 120–240 Hz spring-physics motion, 0% GPU/CPU usage when idle, zero focus-stealing when clicking media/toggles, zero black-box/flicker transparency artifacts, and deep native Windows 11 system integration.

---

## 1. RECOMMENDED ARCHITECTURE & TECH STACK

Use **C# / .NET 8 (or .NET 9) + WPF + SkiaSharp (GPU Direct3D/OpenGL with CPU software fallback)** + **Windows App SDK / WinRT (`Microsoft.Windows.SDK.NET`)** + **WebView2** + **NAudio** + **QRCoder**:

- **Overlay Rendering (`IslandWindow`)**:
  - Borderless, per-pixel alpha transparent, `PerMonitorV2` DPI-aware topmost window (`WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`).
  - Render the Notch/Island shape, ambient album-art color mesh, sine-wave scrubber, pixel/bar visualizer, and morph animations on a **SkiaSharp GPU surface** (`SKGLControl` / Direct3D), with a persisted **"Draw with the processor"** toggle that switches cleanly to `SKElement` / CPU rasterization to eliminate black boxes or flicker on buggy GPU drivers.
  - **Dirty-driven VSync loop**: Drive animations with critically damped / underdamped spring physics (`stiffness`, `damping`, `mass`). Support 3 motion profiles:
    - `Fluid`: Native display refresh rate (up to 240 Hz) while animating.
    - `Balanced`: Full refresh rate on AC power, capped under 60 FPS on battery.
    - `Battery saver`: Capped under 60 FPS always.
    - **Idle invariant**: When no animation, marquee, visualizer, or live meter is active, render **0 frames/sec** (zero polling overhead).
- **Settings Window (`SettingsWindow`)**:
  - Native Windows 11 dark Acrylic / Mica backdrop (`DwmSetWindowAttribute` -> `DWMWA_SYSTEMBACKDROP_TYPE`), custom chrome (`WindowChrome`), instant real-time settings persistence to `%LocalAppData%\NotchIsland\settings.json`.
- **Clean Modular Solution Layout**:
  ```text
  NotchIsland.sln
  ├── src/
  │   ├── NotchIsland.Core/          # Models, Settings schema, Spring physics, Color extractor, Localization
  │   ├── NotchIsland.Platform/      # Win32/WinRT services (SMTC, Audio/WASAPI, Notifications, Clipboard,
  │   │                              # Radios, Brightness, Power, Sensors, Capture, DragDrop, LAN Phone Transfer, Hotkeys)
  │   ├── NotchIsland.Rendering/     # SkiaSharp Notch/Island geometry, Concave Bezier ears, Ambient glow,
  │   │                              # Pixel/Bar visualizer, Wavy progress scrubber, Pet sprite engine
  │   └── NotchIsland.App/           # WPF IslandWindow, Expanded Tab Views (10 tabs), SettingsWindow + Live Preview, Tray Icon
  └── tests/
      └── NotchIsland.Tests/         # Spring physics, settings serialization, layout math, color extraction tests
  ```

---

## 2. VISUAL DESIGN SYSTEM & GEOMETRY

### 2.1 Color Palette & Materiality
- **Island / Notch Surface**: Deep obsidian (`#08080A` to `#0E0E11`, ~96% opacity) with a hairline `1px` specular outline (`rgba(255, 255, 255, 0.10)`–`0.16`).
- **Dynamic Ambient Media Glow (Music Resting & Open)**: Extract primary + secondary vibrant colors from the active album art (k-means / quantized dominant color avoiding muddy greys), blur into a soft multi-stop radial/mesh wash across the dark obsidian card while preserving ≥ 7:1 contrast for white text.
- **Settings Window**: Dark translucent Acrylic (`~#2B2B2B`–`#333333` at ~85% opacity), rounded window corners (`~10px`), `1px` light rim (`rgba(255,255,255,0.09)`), sidebar divider `#3F3F3F`, row dividers `#3E3E3E`, control borders `#4A4A4A`–`#4E4E4E`.
- **Monochrome White Accent Rule (Settings & Island Chrome)**:
  - Selected controls (active segmented pill, ON toggle track, active slider fill, active clipboard filter pill, selected power mode) use **pure/warm white (`#F2F2F2` / `#EFECE6`) with near-black text/knobs (`#111111`)**.
  - Color is reserved ONLY for semantic/live elements: album-art ambient glow & visualizer, active Wi-Fi/Bluetooth blue (`#0A84FF`), battery/clipboard image green (`#22C55E` / `#34D399`), record red (`#EF4444`), GPU sparkline purple (`#C084FC`), RAM sparkline amber (`#F59E0B`), and live audio level cyan (`#4CC3E0`).
- **Typography**:
  - User-selectable UI font (applies across Island, Taskbar, Settings): **`Geist` (default), `Inter`, `Roboto`, `Noto Sans`, `Manrope`, `Nunito`** — bundled locally so they work offline.
  - **Tabular Monospace (`Geist Mono`)** ALWAYS used for numeric readouts (timestamps `5:36` / `-0:49`, `25:00`, slider values `6 px` / `100%`, CPU/GPU/RAM %, KB/s network rates, image resolutions `580 × 227`, version strings, and uppercase tracked section headers).

### 2.2 Two Core Silhouettes (`Shape`)
1. **`Notch` (MacBook-style)**:
   - Flush against the top screen edge (`y = 0`).
   - Top-left and top-right shoulders feature **smooth concave inverse-fillet cubic Bezier curves ("ears")** that flare seamlessly into the monitor's top bezel, curving vertically down into convex bottom corners (`radius` scaled by `Corners` slider `0%–100%`, max `~14px` resting / `~26px` open).
   - Hairline specular border follows the full concave-ear + rounded-bottom path (excluding the top screen-edge segment).
2. **`Island` (Floating Pill)**:
   - Floats below the top edge (or inset from left/right edge when side-docked) by `Distance from top` (`0–32 px`, default `6 px`).
   - Fully rounded on all four corners (pill-shaped when resting, `~28px` corner radius when open at `100%` Corners).

### 2.3 Island Lifecycle State Machine
1. **Slim Strip (Maximized Window Mode)**: When `Slim strip under maximized windows` is ON and the foreground window on that monitor is maximized (monitored via `SetWinEventHook`), collapse smoothly to a subtle ~3–4px luminous/dark line at `y = 0` so browser tabs are never obstructed. Hovering over the strip expands it smoothly.
2. **Resting Pill / Notch (~266×44 px default, scaled by `Size`)**:
   - **Media Playing**: Left `28×28 px` rounded-square album art (`r=7px`) + ambient color glow wash across pill + right-side live audio visualizer (**`Pixels`**: 4-column × 5-row square LED dot matrix; or **`Bars`**: 4–5 smooth rounded vertical equalizer bars) tinted in the album art's dominant accent color.
   - **Idle (`When resting, show`)**: Either `Nothing, just the island` (minimal sleek black notch/pill), or compact status (clock, weather, system stat), or an **Interactive Pixel Pet (`Cat` / `Dog` / `Bunny`)** that walks, sits, blinks, and naps along the resting pill and gracefully yields whenever media/calls/timers take over.
   - **Transient Live Activities / Notices**: Smoothly widens briefly for incoming notifications, timer countdown pill, active call mic status, volume/brightness HUD, download progress, or AI agent completion notices (honoring `Keep notices longer` = 2× duration).
   - **Drag-Hover Trigger**: Dragging any file over the resting island automatically springs open directly to the **Shelf** tab for effortless drop-and-hold.
3. **Expanded Interactive Card (~500–560 × 210–300 px adaptive per tab, scaled by `Size` × `Open size`)**:
   - Opens on hover/click/hotkey with smooth spring morph (or zero-bounce fade/slide when `Reduce motion` is active).
   - Remembers `Last tab` (persisted across restarts) or always opens `Music` (falling back to `Widgets` when nothing is playing), automatically skipping disabled tabs.

---

## 3. EXPANDED ISLAND — ALL 10 TABS SPECIFICATION

### Shared Top Navigation Strip (Inside Expanded Card)
Centered row of thin crisp monochrome line icons (`~18px`), active icon `#FFFFFF` with a tiny `3×3 px` solid white square dot underneath, inactive icons `#727278` (hover `#B8B8BE`):
1. `🎵` **Music** | 2. `🌐` **Web** | 3. `🔔` **Notifications** | 4. `📁` **Shelf** | 5. `📋` **Clipboard** | 6. `⊞` **Widgets** | 7. `🎛️` **Controls** | 8. `⠿` **Tools** | 9. `📱` **Phone** | 10. `🎧` **Calls** | `|` *(subtle vertical divider)* | `⚙️` **Settings** (opens SettingsWindow).

---

### Tab 1: Music (`🎵`)
- **Backdrop**: Blurred, darkened dynamic color wash extracted from current album art.
- **Top-right floating button**: Circular translucent `34×34 px` button with **Palette (`🎨`)** icon — toggles/cycles card art backdrop style (Dynamic Glow / Full Blurred Art / Minimal Obsidian).
- **Main Row**:
  - **Left**: `88×88 px` rounded-square album art (`r=14px`) with a `26×26 px` dark rounded-square **source app badge** overlapping its bottom-right corner (Chrome, Spotify, Edge, Music icon, etc., resolved from SMTC `SourceAppUserModelId`).
  - **Center**: Bold white Track Title (`18px`) with smooth horizontal marquee scroll & edge-fade mask if overflowing; Artist / Channel name below (`14px`, `75%` white).
  - **Right**: Crisp white transport icons: Previous (`⏮`), large Play/Pause (`⏸`/`▶`), Next (`⏭`).
- **Squiggly Wave Scrubber**:
  - Full-width horizontal timeline. Played portion renders as a smooth, subtly animated **sine-wave squiggle** tinted in the album's pastel accent color; playhead is a white vertical pill bar (`4×16 px`); unplayed portion is a straight muted line. Click/drag seeks live via SMTC `TryChangePlaybackPositionAsync`.
- **Bottom Row**:
  - Left: Elapsed time (`5:36`, tabular monospace).
  - Center: Speaker icon + compact white horizontal **Volume Slider** (`~110 px` wide, drag or mouse-wheel).
  - Right: Remaining time with leading minus (`-0:49`, tabular monospace).

### Tab 2: Web / Quick Sites (`🌐`)
- **Layout**: 3-column grid of rounded site cards (`~150×58 px`, `r=16px`), each with a subtle **brand-color gradient tint** extracted from the site's favicon/brand (e.g., dark red for YT Music & YouTube, dark green for Spotify), `36×36 px` icon box on left, bold white title + truncated domain subtitle (`music.you...`, `youtube.c...`, `open.spoti...`).
- **Default Presets**: `YT Music`, `YouTube`, `Spotify`, plus a dashed-border **`+ Add a site`** card (opens inline URL/name form, auto-fetches favicon).
- **Footer caption**: `"Add a site: any page, signed in, one click away."`
- **Behavior**: Clicking any site expands an embedded **WebView2** mini-browser panel sharing a persistent profile directory so logins stay signed in (with back/reload/pop-out/close mini-toolbar).

### Tab 3: Notifications (`🔔`)
- **Data Source**: Windows `UserNotificationListener` (with graceful permission guidance + fallback toast mirror if unpackaged).
- **Layout**: Scrollable vertical stack of dark rounded notification cards (`#18181A`, `r=14px`):
  - Left: `36×36 px` app icon or colored monogram fallback badge (e.g., yellow `S`).
  - Middle: Bold white single-line truncated title + 1-line muted grey body text.
  - Right: Relative timestamp (`now`, `5m`, `10m`) stacked above a bold white **grouped count badge** (`+3`, `+1`) with a subtle layered-card edge underneath when notifications from the same app are stacked. Clicking expands the group; swipe/click dismisses.
- **Footer**: Centered count (`7 notices`) + clickable **`Clear all`** action.

### Tab 4: Shelf / File Drop (`📁`)
- **Header**: Left bold **`Shelf`**; right solid white pill button **`📱 Send to phone`** (black icon & text) + adjacent export/save-all icon button (`⬇`).
- **Empty Dropzone**: Full-width dashed rounded box (`r=16px`, `1.5px dashed rgba(255,255,255,0.22)`) showing overlapping photo/doc/folder line-art on the left and drop-arrow + **`Drop files here`** / **`They wait here until you need them`** on the right.
- **Populated State**: Grid/strip of held files with native Windows thumbnails/icons, filename, file size, drag-out support (`DoDragDrop` to drop files into any external app/browser), individual remove (`×`), open, copy path, and AirDrop-style **`Send to phone`** (spins up a temporary local Wi-Fi HTTP/WebSocket endpoint + displays a scannable QR code so any phone on the same LAN can download the staged files or upload files back to the Shelf!).

### Tab 5: Clipboard History (`📋`)
- **Data Source**: Win32 `AddClipboardFormatListener` storing recent items (Text/Snippets, Images as compressed PNG cache with width×height metadata, File drop lists) in local SQLite/JSON history with configurable retention & secret-manager exclusion.
- **Top Bar**:
  - Left filter pills: **`All`** (selected: solid white pill, black text), **`Images`**, **`Files`**, **`Snippets`** (unselected: dark pills `#1A1A1D`).
  - Right: **`Clear`** text button + **Grid/Carousel layout toggle** (`⊞`).
- **Carousel / Grid Cards (`~135×155 px`, `r=14px`)**:
  - Active/hovered card gets a `1.5px` white focus ring.
  - **Color-coded top header bar**: Type icon + type label + relative timestamp (`• Now` / `now`) — green tint (`#173B24` / `#34D399`) for `Image`, blue for `Files`, amber/neutral for `Snippet`.
  - **Preview body**: Cropped live thumbnail for images, syntax-clean preview for snippets, file list icons for files.
  - **Footer strip**: Monospace metadata (e.g., `580 × 227` for images, character count for snippets, item count for files).
  - Floating circular `>` / `<` horizontal scroll chevrons. Single click copies/pastes into previous foreground app; right-click pins or deletes.

### Tab 6: Widgets Dashboard (`⊞`)
- **Layout**: 2×2 Bento grid of rounded dark cards (`#151517`, `r=16px`) with a **floating circular center button (`44×44 px`)** overlapping the 4-way intersection displaying a **Bell (`🔔`)** icon (quick toggle for timer chime / reminders / quick notice center).
- **Widget 1 — Calendar (Top-Left)**: Big bold day numeral (`5`), stacked `SAT` / `DEC`, top-right `Week 49`, 7-column mini week strip (`S M T W T F S` + dates) with today highlighted in a vertical rounded grey pill.
- **Widget 2 — Focus Timer (Top-Right)**: Circular SVG/Skia progress ring with monospace `25:00` centered inside; right side shows `Focus timer`, `25 + 5 min` (work + break), solid white circular **Play/Pause** button, and dark **`−` / `+`** 5-minute stepper buttons. Active timer persists in the resting pill!
- **Widget 3 — Weather (Bottom-Left)**: Large bold temperature (`22°`), crisp line weather icon (sun/moon/cloud/rain) on right, thin divider, condition (`Clear`) on left and `H 27°  L 17°` on right (powered by Open-Meteo API with IP/manual location & configurable °C/°F).
- **Widget 4 — System Monitor (Bottom-Right)**: Live scrolling **sparkline graphs** with bright tip dot + right-aligned tabular monospace readouts:
  - `CPU` (white sparkline) — `%`
  - `GPU` (purple `#C084FC` sparkline) — `%` + temp `39°`
  - `RAM` (amber `#F59E0B` sparkline) — `%`
  - Bottom row: Live download/upload rates `↓ 13 KB/s   ↑ 9 KB/s`.
- **Slot Architecture**: Configurable in Settings -> Widgets with a max active slot cap (displaying native tooltip `"Remove one to add another"` when slots are full).

### Tab 7: Control Center (`🎛️`)
- **Left Column**: Two tall iOS-style vertical pill sliders (`~72×145 px`, `r=20px`, warm-white `#EFECE6` fill on dark `#1A1A1C` track):
  - **Brightness**: Top percentage (`100%`), bottom sun icon (`☀`) — controls laptop display via WMI `WmiMonitorBrightnessMethods` and external monitors via DDC/CI (`Dxva2`).
  - **Volume**: Top percentage (`42%`), bottom speaker icon (`🔊`) — controls default render endpoint via Core Audio `IAudioEndpointVolume`.
- **Right 3×2 Quick Toggle Grid** (`r=16px` tiles):
  1. **Wi-Fi** (`On`/`Off` — blue tint `#13263E` + `#0A84FF` circle icon when ON; WinRT `Radio`).
  2. **Bluetooth** (`On`/`Off` — blue tint + `#0A84FF` circle icon when ON; WinRT `Radio`).
  3. **Night light** (`On`/`Off` — moon icon; toggles Windows Night Light).
  4. **Focus** (`On`/`Off` — slashed-bell icon; toggles Windows Focus Assist / DND).
  5. **Mute** (`Sound on` / `Muted` — speaker icon; toggles system audio mute).
  6. **Battery / Power** (`100%` / `Plugged in` or remaining time — green `#22C55E` charging circle icon; `GetSystemPowerStatus`).
- **Bottom Segmented Bar**: Full-width pill selector switching Windows Power Mode: **`Battery`** | **`Balanced`** (white pill when active) | **`Performance`**.

### Tab 8: Tools & Quick Launcher (`⠿`)
- **Top Row**: 3 equal-width dark pill buttons (`r=16px`, `#18181B`):
  - `📷` **`Screenshot`** — captures full screen, saves to Screenshots folder, copies to clipboard, triggers island toast.
  - `✂️` **`Snip`** — opens crisp dim-screen crosshair region selector, copies + saves selection.
  - `🔴` **`Record`** (red circle `#EF4444`) — starts/stops MP4 screen recording via `Windows.Graphics.Capture` + MediaFoundation (shows red pulsing recording timer in resting pill while recording!).
- **Bottom Row**: **6 Pinned Quick-Launch Slots** (`~56×56 px` rounded dashed squares with `+` and `Add` caption when empty). Clicking an empty slot lets the user pin any `.exe`, UWP app, folder, URL, or script; populated slots show crisp app icons for 1-click launch (right-click to edit/remove).

### Tab 9: Phone (`📱`)
- Dedicated **Phone Companion / Transfer Hub**:
  - Instant QR pairing over local Wi-Fi (no cloud account required, zero external servers) for two-way **PC ↔ Phone** file transfer, clipboard text/link push, and shared Shelf queue.
  - Shows connected phone status, active transfer progress bar (which also surfaces as a resting pill live activity), and quick `Send file` / `Receive from phone` actions.

### Tab 10: Calls / Pre-Call Readiness (`🎧`)
- **Left Column**: Large circular mic mute toggle (`92×92 px`, `#222225` unmuted / `#DC2626` muted) with microphone glyph, bold white **`Mic on`** (or `Mic muted`), and muted hint **`Click to mute`** (toggles system default capture endpoint mute via Core Audio + optional global shortcut!).
- **Right Column**:
  - Header: **`Ready for calls`** + subtitle **`Test your mic and speaker before you join.`**
  - **Speaker Row** (rounded pill `#18181B`): Headphones icon + output device dropdown (`Headphones (JBL VIBE... ⌄`) + live **cyan audio output level meter fill** behind the row + right-aligned **`Test`** pill button (plays gentle stereo test chime on selected device).
  - **Microphone Row** (rounded pill `#18181B`): Mic icon + input device dropdown (`Microphone Array ⌄`) + live **WASAPI real-time mic RMS level fill** + right-aligned **`Test`** pill button (short loopback / voice monitor test).
  - **Camera Button**: Full-width rounded pill **`📷 Check camera`** — expands live mirrored webcam preview (`MediaCapture`) directly inside the island so you can check framing and lighting before joining Zoom/Teams/Meet!

---

## 4. SETTINGS WINDOW SPECIFICATION

### Window Chrome & Layout
- **Size**: ~1000×920 px resizable, dark Acrylic translucent backdrop, rounded corners (`10px`).
- **Top Header**: Small dark rounded-square logo with serif **`N`**, bold **`NotchPixel`** title, muted monospace version (`1.0.0.0`), right-aligned thin `✕` close button.
- **Left Sidebar (~250px wide)**:
  - Pill **`Search settings`** box with magnifier icon (live-filters every setting label & description across all pages).
  - **15 Navigation Items** in exact order (selected row gets `#3C3C3C` `r=8px` fill, bold white label, and a `6×6 px` solid white square at far right):
    1. `General` | 2. `Accessibility` | 3. `Appearance` | 4. `Island` | 5. `Taskbar` | 6. `Panels` | 7. `Widgets` | 8. `Wallpaper` | 9. `Calls` | 10. `Streaming` | 11. `Gaming` | 12. `AI agents` | 13. `Tools` | 14. `Keys` | 15. `About`
- **Sticky Live Preview Card (on `Accessibility`, `Appearance`, `Island`)**:
  - Pinned at top of right content pane (~640×260 px, `r=12px`), settings scroll underneath.
  - Mini desktop backdrop: blue-to-purple gradient (`#2C3E8C` -> `#7A2A8C`) with subtle stylized desktop-icon placeholders on the left.
  - Renders an actual interactive live-rendered instance of the island playing mock track **`Neon Harbor — Kavi Rao`** (synthwave sunset artwork + pink music badge + live ticking time & animated sine-wave scrubber & visualizer).
  - Bottom-left caption: **`Live preview. Point at the island, play, skip, scrub.`**
  - Bottom-right segmented toggle: **`Resting` | `Open`**.

### Exact Settings Pages & Controls

#### 1. General
- **LANGUAGE**
  - `Language` — *"The island, its notices and this window. Changes apply straight away."* — Dropdown (`Same as Windows`, English, etc.)
- **GENERAL**
  - `Run at startup` — *"Start NotchPixel when you sign in to Windows."* — Toggle (default ON)
  - `Slim strip under maximized windows` — *"Collapse to a thin line so the island never covers browser tabs. Rest the cursor on it to open."* — Toggle (default ON)
  - `When the island opens` — *"Last tab opens the card on the tab you were on when it closed, even after a restart. Music always opens on the music card, or on the widgets while nothing is playing. A tab you have turned off is skipped."* — Segmented (`Last tab` | `Music`, default `Last tab`)
  - `Draw with the processor` — *"If a black box shows around the island, or it flickers, your graphics card's driver is the likely cause: the processor draws NotchPixel instead. It uses a little more of the processor. Takes effect the next time NotchPixel starts (quit it from the tray and open it again)."* — Toggle (default OFF)

#### 2. Accessibility *(includes sticky Live Preview)*
- **READING**
  - `Text size` — *"Text in Settings and NotchPixel's other windows. Same as Windows follows Text size in Windows' Accessibility settings."* — Dropdown (`Same as Windows`, 90%–150%)
  - `Higher contrast text` — *"Descriptions and other secondary text are drawn brighter, in these windows and on the island. Same as Windows turns it on with a Windows contrast theme."* — Dropdown (`Same as Windows`, On, Off)
- **MOTION AND TIMING**
  - `Reduce motion` — *"The island opens and closes without bouncing, and does not pulse when something changes. Same as Windows follows Animation effects in Windows settings."* — Dropdown (`Same as Windows`, On, Off)
  - `Keep notices longer` — *"Notices, reminders and other messages stay on the island twice as long, so there is time to read them."* — Toggle (default OFF)
- **Footer helper links**:
  - *"To make the island and its text bigger, use Size under Appearance."*
  - *"Everything the island does also has a keyboard shortcut. See and change them under Keys."*

#### 3. Appearance *(includes sticky Live Preview)*
- **APPEARANCE**
  - `Shape` — *"Island floats just below the top edge, round all over. Notch hangs from the edge and curves into it, like a MacBook's."* — Segmented (`Island` | `Notch`)
  - `Distance from top` — *"Space between the top of the screen and the island, or the side of the screen when it sits on a side. The Notch shape always hangs from the edge."* — Slider (`0–32 px`, default `6 px`; disabled/dimmed when `Shape == Notch`)
  - `When resting, show` — *"What the island shows while nothing plays and nothing is going on. Music, calls, downloads and timers still take it over."* — Dropdown (`Nothing, just the island`, `Pet`, `Clock`, `Weather`, `System stats`)
  - `Pet` — *"Who lives on the resting island. It walks about, sits, blinks and naps; music, calls and timers take the pill over as usual."* — Segmented (`Cat` | `Dog` | `Bunny`; enabled when resting mode is `Pet`)
  - `Size` — *"The pill, the card and its text scale together."* — Slider (`75%–150%`, default `100%`)
  - `Open size` — *"How big the island grows when it opens. The resting pill stays the same; the open card, its text and controls scale with this."* — Slider (`75%–150%`, default `100%`)
  - `Motion` — *"Fluid moves at your screen's full refresh rate. Battery saver keeps it under 60 frames a second, and Balanced does that only on battery. The island draws nothing while it is still, whichever you pick."* — Segmented (`Fluid` | `Balanced` | `Battery saver`, default `Fluid`)
  - `Visualizer` — *"What plays beside the artwork on the pill while music plays: bars of square pixels, or smooth rounded bars."* — Segmented (`Pixels` | `Bars`, default `Pixels`)
  - `Font` — *"The letters the island, the taskbar and this window write in. Every one writes all of NotchPixel's languages; numbers keep their own even-width font."* — Wrapping chip selector (`Geist` | `Inter` | `Roboto` | `Noto Sans` / `Manrope` | `Nunito`, default `Geist`)
  - `Corners` — *"How round the corners are, from square to fully round. The pill, the card and the drawers follow it."* — Slider (`0%–100%`, default `100%`)

#### 4–15. Remaining Settings Sections (Complete Cohesive Specs)
4. **Island**: Monitor selection (`Primary` / `Follow cursor` / specific display), screen edge (`Top center`, `Top left`, `Top right`, `Left`, `Right`), open trigger (`Hover` / `Click`), hover open & close delay sliders (`ms`), hide in fullscreen apps toggle, scroll-on-pill gesture (volume / brightness / track skip).
5. **Taskbar**: Optional floating/glass taskbar enhancement or companion auto-hide rules, taskbar clock/media coordination, font sync toggle.
6. **Panels**: Toggle switches + drag-to-reorder list for all 10 island tabs (`Music`, `Web`, `Notifications`, `Shelf`, `Clipboard`, `Widgets`, `Controls`, `Tools`, `Phone`, `Calls`) and max clipboard history count / shelf auto-clear timer.
7. **Widgets**: Choose up to 4 active widgets for the 2×2 Bento grid (with disabled Add state + tooltip `"Remove one to add another"` when 4 slots are full), Weather location & `°C / °F`, Focus Timer default work/break minutes & sound chime toggle, System Monitor refresh interval & GPU temp toggle.
8. **Wallpaper**: Dynamic wallpaper accent sync (tint idle island from desktop wallpaper), optional live/ambient wallpaper integration or quick wallpaper switcher.
9. **Calls**: Auto-show island when mic or camera becomes active in a call (Zoom/Teams/Meet/Discord detection via WASAPI capture sessions), push-to-mute / global mute hotkey sync, camera mirror toggle, default preferred headset & mic.
10. **Streaming**: **`Hide from screen capture & streaming`** toggle (`SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` — hides island & settings from OBS/Discord/Teams/Snipping Tool while remaining visible to the user), Privacy blur for notifications/clipboard while sharing screen.
11. **Gaming**: Auto-hide island or collapse to minimal non-interactive HUD when a DirectX/Vulkan fullscreen game is detected, optional minimal FPS/GPU temp resting pill, silence notifications during gameplay.
12. **AI agents**: Live activity monitor & completion notices for local AI coding agents (Antigravity, Claude Code, Codex, Cursor, Windsurf — via local webhook/file-watcher/toast parser) showing running status pulse in the resting pill and `"Agent finished: ..."` notice banner on completion.
13. **Tools**: Default save directory for Screenshots/Snips/Recordings, auto-copy screenshot to clipboard toggle, recording FPS (`30`/`60`) & system/mic audio capture toggle, manage the 6 pinned Quick Launch slots.
14. **Keys**: Customizable global keyboard shortcuts for every action (Toggle Island, Open each Tab 1–10, Play/Pause, Next/Prev Track, Mute Mic, Screenshot, Snip, Record, Clear Shelf, Toggle Streaming Hide) with conflict detection and Reset to Defaults.
15. **About**: App logo, version, build info, hardware/software renderer status, `Export settings` / `Import settings` / `Reset all settings`, open logs folder, licenses.

---

## 5. PHASED DELIVERY PLAN (EXECUTE INCREMENTALLY, VERIFY EVERY PHASE)

Build and verify (`dotnet build` + automated unit tests + live visual launch check) in clean milestones:
- **Phase 1 — Core Shell, SkiaSharp Notch/Island Engine & Settings Foundation**:
  Solution scaffolding, `PerMonitorV2` non-activating transparent overlay window, GPU+CPU SkiaSharp renderer, exact `Notch` concave-ear Bezier silhouette & `Island` pill silhouette, spring-physics morph engine, `Slim strip under maximized windows`, System Tray icon, Acrylic Settings window with Search + General/Accessibility/Appearance + interactive sticky **Live Preview** (`Neon Harbor — Kavi Rao`).
- **Phase 2 — Music Engine & Resting Live Activities**:
  Windows SMTC integration (album art, source app icon, title marquee, transport, scrubbing), dominant color extractor + ambient glow shader, animated squiggly sine-wave scrubber, live WASAPI `Pixels` & `Bars` visualizers, volume slider, plus Idle `Pet` sprite animations (`Cat`/`Dog`/`Bunny`).
- **Phase 3 — Productivity Tabs (Shelf, Clipboard, Notifications, Web)**:
  Drag-and-drop `Shelf` with `DoDragDrop` + LAN QR `Send to phone` server (`Phone` tab), `Clipboard` history listener with `All/Images/Files/Snippets` filters & preview cards, `Notifications` via `UserNotificationListener` with grouping, and `Web` tab with persistent signed-in WebView2 site cards.
- **Phase 4 — System Power Tabs (Widgets, Control Center, Tools, Calls)**:
  2×2 `Widgets` Bento grid (Calendar, Focus Timer, Weather, CPU/GPU/RAM/Net sparklines + center bell), `Control Center` (Brightness/Volume vertical sliders, Wi-Fi/BT/Night Light/Focus/Mute/Battery tiles, Battery/Balanced/Performance power bar), `Tools` (Screenshot/Snip/Record + 6 quick-launch slots), and `Calls` (Big Mic Mute, Speaker/Mic dropdowns + live meters + Test buttons, `Check camera` webcam preview).
- **Phase 5 — Remaining Settings, Capture Protection, Gaming/AI Agents, Hotkeys & Polish**:
  Implement `Island`, `Taskbar`, `Panels`, `Widgets`, `Wallpaper`, `Calls`, `Streaming` (`WDA_EXCLUDEFROMCAPTURE`), `Gaming`, `AI agents`, `Tools`, `Keys` (global hotkeys), and `About`; tune spring physics, zero-idle CPU verification, multi-monitor DPI transitions, and high-contrast/reduce-motion accessibility compliance.

## 6. NON-NEGOTIABLE QUALITY GUARDRAILS
- Never steal focus from the user's active window when clicking transport buttons, quick toggles, or sliders (`WS_EX_NOACTIVATE` + `WM_MOUSEACTIVATE -> MA_NOACTIVATE`), EXCEPT explicitly activating when the user clicks into an interactive WebView2 or text input.
- Never leak GDI/Win32 handles, COM objects, Skia `SKSurface`/`SKPaint`/`SKBitmap` objects, or WASAPI streams — wrap everything deterministically in `IDisposable`.
- Handle missing hardware gracefully (e.g., desktop PC with no battery or no DDC/CI brightness monitor or no webcam) without crashing or throwing unhandled exceptions.
- Zero idle CPU/GPU draw when resting still.
```
