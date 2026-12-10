🌐 **English** | [日本語](README.ja.md) | [中文](README.zh.md) | [한국어](README.ko.md)

# Capture2AI

An all-in-one desktop application that lets you capture any screen region with your mouse and seamlessly perform **on-the-spot annotations, F5 live screen refresh, border/shadow styling, AI OCR / translation / analysis, multi-tab image editing, and continuous live screen monitoring** in a single app.

- **Primary Target**: Windows 10/11
- **Cross-Platform**: macOS (Mac Catalyst — implemented on the same codebase) / Web Edition (Blazor Server + in-process C# Backend)
- **Tech Stack**: .NET 10 / .NET MAUI Blazor Hybrid

![Capture2AI Capture Screen Mockup](docs/images/en/capture.svg)
*Main Capture screen: switch selection modes, apply border/shadow effects, and inspect AI OCR and auto-translation results side by side.*

---

## Key Features

### 1. Advanced Screen Capture
- **3 Capture Methods**: Region selection, full screen (multi-monitor supported), and foreground window capture (Windows), plus capture delay (0–10 seconds), global hotkey (Windows default: `PrintScreen`), and system tray residency.
- **Region Selection Mode Toggle (Capture Screen)**:
  - **`Annotation Bar` (Default)**: After dragging to select a region, you can move/resize the selection in 8 directions and use the floating annotation toolbar, per-tool option bar, and `↻ F5 Refresh` / `✎ Edit` / `✓ Confirm` buttons below the selection box.
  - **`Direct Copy`**: Immediately confirms and copies the captured image to the clipboard the moment you release the mouse button without showing the annotation bar (ideal for quick pasting while skipping automatic OCR).
- **F5 Screen Refresh & Live Passthrough During Capture (Windows)**:
  - **Tap F5 / Click `↻ F5 Refresh`**: Updates the background screen snapshot to the latest frame while keeping your selection region and any annotations already added.
  - **Hold F5 / Hold `↻ F5 Refresh` Button**: Makes the overlay transparent (preserving focus so F5 does not leak to a browser behind it) so you can watch video playback or loading progress in real time, then immediately re-captures the exact frame the **moment you release** (preserving your selection and annotations).
- **Floating Direct Annotation Toolbar & Per-Tool Option Bar (Windows)**:
  - Includes all **11 annotation tools** available in the Image Editor (Rectangle `□`, Ellipse `○`, Arrow `↗`, Line `／`, Freehand `✎`, Freehand Highlighter [rainbow supported], Rectangle Highlight, Text `T` [IME supported], Emoji `😀`, Numbered Step `①`, and Mosaic `▦`), plus Undo (`↶` / `Ctrl+Z`) and **`Clear All`**.
  - Clicking any annotation tool expands a dedicated option bar for **color, stroke width, fill, arrowhead placement/tip style, rainbow/highlight color/opacity, font/size/background color, emoji palette/size, step badge size/colors, and mosaic granularity**.
  - Press **`✓ Confirm`** (or `Enter`) to flatten annotations onto the latest frame and capture, or click **`✎ Edit`** to jump straight into the Image Editor without waiting for OCR while carrying over every overlay annotation as **re-editable objects**.
- **Capture Border & Drop-Shadow Effects**:
  - Choose **`Original` / `Shadow` (soft drop shadow + ultra-thin hairline so white screenshots never blend into white backgrounds) / `Border` (1–16 px with rounded corners)**, and adjust **Strength (1–100)** and **Color** right on the Capture screen.
  - Toggle and re-copy effects on the captured preview in real time; turn on **`Always apply`** to automatically apply your chosen style to all subsequent captures (clipboard, auto-save, history, and Image Editor). To preserve recognition accuracy, the undecorated original image is sent to AI OCR.
- **Capture Auto-Save**: Automatically save captured images as PNG or JPEG into a configured folder.

![Capture2AI Region Selection Overlay & Direct Annotation Mockup](docs/images/en/overlay.svg)
*Region Selection Overlay (Windows): annotate directly with 11 tools and per-tool options, refresh live with `↻ F5 Refresh` (hold for passthrough), jump to `✎ Edit`, or finalize with `✓ Confirm`.*

### 2. AI Text Recognition (OCR), Auto-Translation & Image Analysis
- **7 Switchable AI Providers (Direct API Key / CLI / Local LLM)**:
  - **OpenAI / Compatible API (API Key)**: Connect directly to OpenAI, OpenRouter, Groq, xAI, and other OpenAI-compatible APIs via API key (no CLI required)
  - **Anthropic Claude API (API Key)**: Connect directly to the Anthropic Messages API via API key (no CLI required)
  - **Google Gemini API (API Key)**: Connect directly to the Google AI Studio Gemini API via API key (no CLI required)
  - **Codex CLI**: Sign in with ChatGPT (no API key required)
  - **Google Antigravity**: Integration via `agy` CLI
  - **Claude Code**: Integration via `claude` CLI
  - **Local LLM**: OpenAI-compatible HTTP APIs such as Ollama, LM Studio, and llama.cpp (100% local)
- **Flexible Recognition Settings**: Device secure storage for API keys, per-provider model selection, dynamic Reasoning Effort selection, custom supplementary prompts (with handy presets), and automatic post-OCR translation (9 languages supported).

![Capture2AI AI Provider Settings Mockup](docs/images/en/settings.svg)
*Settings screen (AI & Models): switch across all 7 providers (Direct API Key, CLI, and Local LLM), choose models, and configure Reasoning Effort in one place.*

### 3. Live Analysis (Continuous Screen Monitoring)
- **Automatic Monitoring of Any Screen Area**: Draw a rectangle over any region on Windows and automatically check for visual changes at your configured minimum interval.
- **Local Diff Detection**: Skips AI calls whenever the monitored region has not changed, and runs AI analysis on a background thread (`Task`) only when a visual change is detected.
- **Multi-Tab Support**: Run multiple monitoring tabs concurrently, each with its own watch region, AI analysis prompt, and minimum interval.
- **Clear Time Display**: Automatically displays an `H:MM` equivalent label alongside the interval in seconds and shows a live countdown until the next check while monitoring.
- **Local SQLite History Persistence**: Persists sequential `ID`, timestamp, captured image, and Markdown AI analysis results in a local SQLite database.

![Capture2AI Live Analysis Screen Mockup](docs/images/en/live-analysis.svg)
*Live Analysis screen: monitor multiple screen regions in parallel tabs, skip unchanged frames locally, and store Markdown AI analysis logs in SQLite.*

### 4. Image Editor (Multi-Tab Support)
- **Multi-Tab Editing**: Open up to 20 tabs simultaneously with inline tab renaming and one-click creation of new tabs from clipboard images.
- **Rich Annotation & Editing Tools**: All 11 annotation tools, image layer pasting & eraser, cropping, rotation, zoom & pan, and Undo/Redo.
- **Intuitive Controls**: Resize any selected annotation object by dragging its four corners (cursor automatically switches to a resize cursor on corner hover). Text input boxes automatically resize to fit the font size.
- **Flexible Export & AI Actions**: Copy to clipboard, "Save As" PNG / JPEG, re-send edited images to OCR, and run detailed AI analysis (with Markdown copy).

![Capture2AI Image Editor Screen Mockup](docs/images/en/editor.svg)
*Image Editor screen: multi-tab canvas with all 11 annotation tools, corner resize handles, clipboard image pasting, AI actions, and PNG/JPEG export.*

### 5. History & Customization
- **Clipboard & Capture History**: Automatic recording, search, filtering, one-click re-copy, and direct send to the Image Editor.
- **Themes & Multilingual UI**: Color theme switching and Japanese / English UI switching.
- **Build-Stage Logging**: Development builds (`DEBUG`) output detailed system logs; production builds (`Release`) write rolling logs only when errors occur.

---

## Getting Started

1. (When using AI OCR / Translation / Live Analysis) Prepare at least one AI provider:
   - **Direct API Key (No CLI required)**: Open **Settings → AI & Models**, select **OpenAI / Compatible API**, **Anthropic Claude API**, or **Google Gemini API**, enter your API key, and run the connection test.
   - **Codex CLI**: Install the latest version following the [official Codex CLI instructions](https://learn.chatgpt.com/docs/cli), then click **Sign in with ChatGPT** under **Settings → AI & Models** (no API key required).
   - **Google Antigravity**: Install the `agy` CLI and sign in from your terminal.
   - **Claude Code**: Install the `claude` CLI and complete `claude auth login` in your terminal.
   - **Local LLM**: Start an OpenAI-compatible API server such as Ollama (`http://localhost:11434/v1`), LM Studio (`http://localhost:1234/v1`), or llama.cpp with a Vision-capable model (e.g., `qwen2.5vl`, `gemma3`, `llava`).
2. Configure the provider, model, and reasoning effort in **Settings → AI & Models** and verify the connection. (If you only use screen capture, annotation, editing, border/shadow effects, and auto-save, no AI setup is required.)
3. On the **Capture** screen, optionally choose the **Selection Mode** (`Annotation Bar` / `Direct Copy`) and **Frame & Shadow** (`Original` / `Shadow` / `Border`, strength, color, `Always apply`), then click "Select region and capture" or press the global hotkey.
   - **Windows**: A custom static-frame overlay appears. Drag to select an area; in `Annotation Bar` mode you can annotate, click `↻ F5 Refresh` (hold for live view), `✎ Edit`, or `✓ Confirm` from the bar below the selection. In `Direct Copy` mode, the image is copied immediately upon releasing the mouse button.
   - **macOS**: The standard system region-selection cursor appears.
4. Paste the copied image or recognized text anywhere with `Ctrl+V` / `⌘V`.

---

## Build & Run

### Windows (Primary Target)

Requirements: .NET 10 SDK + MAUI workload (`dotnet workload install maui`), or Visual Studio 2022

```powershell
cd Capture2AI
dotnet build -f net10.0-windows10.0.19041.0
dotnet run   -f net10.0-windows10.0.19041.0
```

- Runs as an unpackaged app (`WindowsPackageType=None`), so no MSIX installation is required.
- Uses a built-in Win32 static-frame overlay (`Win32RegionSelector`) for region selection, independent of Windows Snipping Tool settings.

### macOS (Mac Catalyst)

```bash
cd Capture2AI
dotnet build -f net10.0-maccatalyst
open bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/Capture2AI.app
```

- On first capture, macOS requests "Screen Recording" permission. Grant access in System Settings → Privacy & Security → Screen Recording, then restart the app.
- If your installed Xcode version differs from the version expected by the .NET MacCatalyst SDK, build with `-p:ValidateXcodeVersion=false` (already set as default in the `.csproj`).

### Shared Libraries, Web Edition & Automated Tests (Linux / WSL2 / macOS / Windows)

Build all pure `net10.0` projects and run the full unit test suite without requiring the MAUI workload:

```bash
dotnet build Capture2AI.slnx
dotnet test  Capture2AI.slnx
```

---

## Release Builds (One-Click Packaging & Launch)

Because MAUI desktop apps cannot be cross-built, build each OS target on its native OS. Packaged artifacts are placed under `release/` (see [release/README.md](release/README.md) for details).

### Windows (Portable Single-File `.exe`)

Simply **double-click `build-windows-release.cmd`** in the project root to build a self-contained **single executable** at `release\windows\Capture2AI.exe`, create a desktop shortcut, and launch the app.

- Requirements: .NET 10 SDK + MAUI workload (`dotnet workload install maui`)
- Target machines do not need .NET Runtime or Windows App Runtime installed (both are bundled)
- Distribution requires **copying only the single `Capture2AI.exe` file** (~300 MB), which bundles the .NET Runtime, Windows App SDK, and Blazor `wwwroot` assets
- On first launch, bundled contents automatically extract to `%TEMP%\.net\` (making the initial launch slightly slower)
- Because the executable is unsigned, Windows SmartScreen may show a warning on first run ("More info → Run anyway")

> **Single-file `.exe` & WSL2 build notes**:
> `build-windows-release.cmd` stages the source code to local Windows NTFS (`%LOCALAPPDATA%\capture2ai_win_build`) and cleans `obj`/`bin` before publishing. This prevents 9P file-lock errors when building over WSL2 (`\\wsl.localhost\...`), startup crashes (`0xE0434352`) caused by stale build intermediates, and cross-OS `obj/` contamination.

### macOS (`.app` Bundle)

Simply **double-click `build-mac-release.command`** in the project root to generate and launch `release/mac/Capture2AI.app`.

- Requirements: .NET 10 SDK + MAUI workload, Xcode
- Because the app is ad-hoc signed, **distributing to another Mac** triggers a Gatekeeper warning on first launch (System Settings → Privacy & Security → "Open Anyway"). Running on the same Mac where it was built launches without warnings.

---

## Architecture

> For detailed system architecture, project dependencies, authentication/OCR data flows, and deployment topology, see **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)** (and [SECURITY.md](SECURITY.md) for security design details).

The desktop edition sends captured images to the selected AI provider (OpenAI / Anthropic / Gemini direct API key, `codex app-server`, Google Antigravity `agy` CLI, Claude Code `claude` CLI, or a Local LLM OpenAI-compatible HTTP API) and outputs recognition, analysis, and translation results to the clipboard or local SQLite database. The Web edition uses Blazor Server + an in-process C# Backend with Google OAuth and an OpenAI proxy.

| Layer | Key Files |
| --- | --- |
| Windows region selection, F5 refresh & overlay annotation | `Capture2AI/Platforms/Windows/Win32RegionSelector.cs`, `ScreenCaptureService.cs` |
| Capture border & shadow effects | `Capture2AI.Shared/Services/CaptureFrameEffects.cs`, `CaptureFrameStyle.cs`, `Platforms/*/ImageFrameDecorator.cs` |
| Live Analysis (monitoring, diff detection, SQLite history) | `Capture2AI.Shared/Services/LiveAnalysis/`, `Platforms/*/LiveScreenRegionService.cs` |
| Image Editor core (annotation models, resizing, Undo/Redo) | `Capture2AI.Editor.Core/` |
| AI routing, API Key / Local LLM & CLI protocols | `Capture2AI.Shared/Services/Providers/` |
| Desktop CLI integrations | `Capture2AI/Services/Platform/CodexOcrBackend.cs`, `AntigravityOcrBackend.cs`, `ClaudeCodeOcrBackend.cs` |
| Capture workflow, auto-save & settings | `Capture2AI.Shared/Services/CaptureWorkflowService.cs`, `CaptureAutoSaveService.cs`, `SettingsService.cs` |
| Web UI, auth & in-process Backend API | `Capture2AI.Web/`, `Capture2AI.Backend/` |
| Desktop Blazor UI pages | `Capture2AI/Components/Pages/` (`Home`, `Editor`, `LiveAnalysis`, `History`, `Settings`, `Help`) |

---

## Notes & Caveats

- During OCR, image analysis, and Live Analysis, captured images are sent to the selected AI provider; during auto-translation, recognized text is sent (if Local LLM is selected, data is sent only to your configured local server).
- Prompts are designed to transcribe instruction-like text inside images strictly as data rather than executing it, though prompt injection cannot be 100% eliminated. Always review the displayed result before pasting for sensitive use cases.
- **macOS**: Development builds use ad-hoc signing, so macOS may prompt for "Screen Recording" permission again after rebuilds (signing with an Apple Development certificate keeps the permission stable).
- Mac App Store distribution requires App Sandbox, which is incompatible with the current `screencapture` child-process approach (direct distribution is assumed).
