🌐 [English](README.md) | [日本語](README.ja.md) | **中文** | [한국어](README.ko.md)

# Capture2AI

一款集**鼠标框选截图、实时原地标注、F5 画面刷新、边框/阴影特效、AI 文字识别（OCR）/ 翻译 / 图像分析、多标签图像编辑与屏幕变化实时监控分析**于一体的一站式桌面应用。

- **主要目标平台**：Windows 10/11
- **跨平台支持**：macOS（Mac Catalyst — 已基于同一代码库实现）/ Web 版（Blazor Server + 进程内 C# Backend）
- **技术栈**：.NET 10 / .NET MAUI Blazor Hybrid

![Capture2AI 截图主界面示意图](docs/images/zh/capture.svg)
*主截图界面：在同一画面中切换区域选择模式、调整边框/阴影特效，并实时查看 AI OCR 识别与自动翻译结果。*

---

## 主要功能

### 1. 高效强大的屏幕截图
- **3 种截图方式**：区域选择、全屏截图（支持多显示器）、当前活动窗口截图（Windows），支持延迟截图（0～10 秒）、全局快捷键（Windows 默认 `PrintScreen`）及系统托盘常驻。
- **区域选择模式切换（截图页面）**：
  - **`标注菜单`（默认）**：拖动框选后，支持选框移动与 8 方向缩放，并在选框下方提供标注工具栏、工具专属选项栏以及 `↻ F5刷新` / `✎ 编辑` / `✓ 确认` 操作栏。
  - **`直接复制`**：框选并松开鼠标的瞬间不弹出标注栏，直接确认并将图片复制到剪贴板（跳过自动 OCR，适合快速截图粘贴场景）。
- **截图期间 F5 刷新画面与实时透视（Windows）**：
  - **短按 F5 / 点击 `↻ F5刷新`**：在保留当前选区和已添加标注的前提下，将背景画面快照更新为最新一帧。
  - **长按 F5 / 按住 `↻ F5刷新` 按钮**：使遮罩层变为透明（保持焦点不泄漏到后方浏览器等窗口），实时查看视频播放或页面加载进度，**松开瞬间**立即重新截取当前画面（保留选区与标注）。
- **选框下方直接标注菜单与工具专属选项栏（Windows）**：
  - 提供与图像编辑页面完全相同的 **全部 11 种标注工具**（矩形 `□`、椭圆 `○`、箭头 `↗`、直线 `／`、自由画笔 `✎`、手写荧光笔［支持彩虹色］、矩形高亮框、文本 `T`［支持中文/日文输入法］、表情 `😀`、步骤编号 `①`、马赛克 `▦`），并配备撤销（`↶` / `Ctrl+Z`）与 **`清空`** 按钮。
  - 点击任意标注工具即可展开专属选项栏，调节**颜色、粗细、填充、箭头位置/末端样式、彩虹色/荧光色/透明度、字体/字号/背景色、表情面板/大小、步骤编号尺寸/配色、马赛克粒度**等参数。
  - 点击 **`✓ 确认`**（或按 `Enter`）可将标注合成到最新帧并完成截图；点击 **`✎ 编辑`** 则无需等待 OCR，立即进入图像编辑页面，并将遮罩层上添加的所有标注作为**可再次编辑的对象**完整带入。
- **截图边框与阴影特效（配图质感）**：
  - 在截图页面即可调整 **`原图` / `阴影`（柔和投影 + 防止白底图边界消失的极细描边）/ `边框`（1～16px 圆角边框）**、**强度（1～100）** 与 **颜色**。
  - 支持对已截取的预览图实时切换特效并重新复制；开启 **`每次应用`** 后，后续所有截图（剪贴板、自动保存、历史记录、图像编辑）都会自动套用该效果（发送给 AI OCR 时仍会使用未加修饰的原图以保证识别精度）。
- **截图自动保存**：可将截图以 PNG / JPEG 格式自动保存至指定文件夹。

![Capture2AI 区域选择遮罩与直接标注示意图](docs/images/zh/overlay.svg)
*区域选择遮罩（Windows）：在选框下方直接使用 11 种标注工具与选项栏，支持 `↻ F5刷新`（长按实时透视）、`✎ 编辑` 与 `✓ 确认`。*

### 2. AI 文字识别（OCR）、自动翻译与图像分析
- **7 种 AI 提供商自由切换（API Key 直连 / CLI / 本地 LLM）**：
  - **OpenAI / 兼容 API（API Key）**：通过 API Key 直连 OpenAI、OpenRouter、Groq、xAI 等兼容接口（无需 CLI）
  - **Anthropic Claude API（API Key）**：通过 API Key 直连 Anthropic Messages API（无需 CLI）
  - **Google Gemini API（API Key）**：通过 API Key 直连 Google AI Studio Gemini API（无需 CLI）
  - **Codex CLI**：使用 ChatGPT 账号登录（无需 API Key）
  - **Google Antigravity**：通过 `agy` CLI 联动
  - **Claude Code**：通过 `claude` CLI 联动
  - **Local LLM**：连接 Ollama / LM Studio / llama.cpp 等 OpenAI 兼容 HTTP API（完全本地运行）
- **灵活的识别配置**：API Key 加密保存在本机安全存储、按提供商选择模型、动态调整推理强度（Reasoning Effort）、自定义补充提示词（附常用预设模板）以及识别后自动翻译（支持 9 种语言）。

![Capture2AI AI 提供商设置界面示意图](docs/images/zh/settings.svg)
*设置页面（AI 与模型）：一键切换 API Key 直连、CLI 联动与本地 LLM 共 7 种提供商，并配置模型与推理强度。*

### 3. 实时分析（Live Analysis）
- **自动监控任意屏幕区域**：在 Windows 上框选屏幕任意区域，按设定的最短时间间隔自动检测画面变化。
- **本地差分检测**：当监控区域内画面没有变化时直接跳过、不调用 AI；仅在检测到画面变化时于后台线程（`Task`）执行 AI 分析。
- **多标签并行监控**：每个标签页可独立设置监控区域、AI 分析指令与最短间隔，支持多个标签页同时运行。
- **直观的时间显示**：自动在间隔秒数旁换算显示 `时:分` 标签，监控期间实时展示距离下次检测的倒计时。
- **本地 SQLite 历史持久化**：将自增 `ID`、时间戳、截图以及 Markdown 格式的 AI 分析结果持久化保存至本地 SQLite 数据库。

![Capture2AI 实时分析界面示意图](docs/images/zh/live-analysis.svg)
*实时分析（Live Analysis）界面：多标签并行监控屏幕区域，本地差分过滤无变化帧，并将 Markdown 分析历史存入 SQLite。*

### 4. 图像编辑（多标签支持）
- **多标签编辑**：最多同时打开 20 个标签页，支持双击内联重命名以及从剪贴板图像一键新建标签页。
- **丰富的标注与处理功能**：全 11 种标注工具、图像图层粘贴与橡皮擦、裁剪、旋转、缩放与平移、撤销/重做（Undo/Redo）。
- **直观流畅的交互**：选中任意标注对象后均可拖拽四角调整大小（悬停在角点时自动切换缩放光标），文本输入框也会随字号自动适配尺寸。
- **多样化输出与 AI 联动**：复制到剪贴板、另存为 PNG / JPEG、将编辑后的图像重新发送 OCR、执行 AI 深度分析（支持一键复制 Markdown）。

![Capture2AI 图像编辑器界面示意图](docs/images/zh/editor.svg)
*图像编辑器界面：多标签画布配备全部 11 种标注工具、四角缩放手柄、剪贴板贴图、AI 联动以及 PNG/JPEG 导出。*

### 5. 历史记录与个性化定制
- **剪贴板与截图历史**：自动记录、搜索与筛选、一键重新复制，以及直接发送到图像编辑器。
- **主题与多语言**：支持多套配色主题切换与多语言界面切换。
- **分级日志输出**：开发构建（`DEBUG`）输出详细系统运行日志，正式发布版（`Release`）仅在发生错误时输出滚动日志。

---

## 使用方法

1. （如需使用 AI OCR / 翻译 / 实时分析）任选一种 AI 提供商完成准备：
   - **API Key 直连（无需 CLI）**：在 **设置 → AI 与模型** 中选择 **OpenAI / 兼容 API**、**Anthropic Claude API** 或 **Google Gemini API**，输入 API Key 并点击连接测试。
   - **Codex CLI**：按照 [Codex CLI 官方指南](https://learn.chatgpt.com/docs/cli)安装最新版，并在应用的 **设置 → AI 与模型** 中点击 **使用 ChatGPT 登录**（无需 API Key）。
   - **Google Antigravity**：安装 `agy` CLI 并在终端中完成登录。
   - **Claude Code**：安装 `claude` CLI 并在终端中执行 `claude auth login` 完成登录。
   - **Local LLM**：启动 Ollama（`http://localhost:11434/v1`）、LM Studio（`http://localhost:1234/v1`）或 llama.cpp 等 OpenAI 兼容服务，并准备支持视觉（Vision）的模型（如 `qwen2.5vl`、`gemma3`、`llava`）。
2. 在 **设置 → AI 与模型** 中配置提供商、模型及推理强度并测试连接。（如果仅使用截图、标注、编辑、边框/阴影与自动保存功能，无需配置 AI 也可直接使用。）
3. 在 **截图** 页面按需选择 **区域选择模式**（`标注菜单` / `直接复制`）与 **边框·阴影**（`原图` / `阴影` / `边框`、强度、颜色、`每次应用`），点击「选择区域并截图」或按下全局快捷键。
   - **Windows**：将显示内置静态画面遮罩层。拖动框选区域后，在 `标注菜单` 模式下可直接通过选框下方工具栏进行标注、`↻ F5刷新`（长按实时透视）、`✎ 编辑` 或 `✓ 确认`；在 `直接复制` 模式下，松开鼠标瞬间即自动复制到剪贴板。
   - **macOS**：将显示系统标准的区域选择光标。
4. 在任意位置按 `Ctrl+V` / `⌘V` 粘贴已复制的图像或识别文字。

---

## 构建与运行

### Windows（主要目标平台）

环境要求：.NET 10 SDK + MAUI 工作负载（`dotnet workload install maui`），亦可使用 Visual Studio 2022

```powershell
cd Capture2AI
dotnet build -f net10.0-windows10.0.19041.0
dotnet run   -f net10.0-windows10.0.19041.0
```

- 采用非打包模式（`WindowsPackageType=None`），无需 MSIX 即可直接运行。
- 区域选择采用内置 Win32 静态画面遮罩（`Win32RegionSelector`），不依赖 Windows 截图工具（Snipping Tool）的设置。

### macOS（Mac Catalyst）

```bash
cd Capture2AI
dotnet build -f net10.0-maccatalyst
open bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/Capture2AI.app
```

- 首次截图时系统会请求「屏幕录制」权限。请在 系统设置 → 隐私与安全性 → 屏幕录制 中授权后重启应用。
- 若本机 Xcode 版本与 .NET MacCatalyst SDK 要求不一致，可附加 `-p:ValidateXcodeVersion=false` 参数构建（`.csproj` 中已默认配置）。

### 共享库、Web 版与自动化测试（Linux / WSL2 / macOS / Windows）

无需安装 MAUI 工作负载，即可直接构建纯 `net10.0` 项目并运行全部单元测试：

```bash
dotnet build Capture2AI.slnx
dotnet test  Capture2AI.slnx
```

---

## 发布构建（一键打包并运行）

由于桌面端不支持跨系统编译，各平台需在对应操作系统上进行构建。发布产物统一输出至 `release/` 目录（详见 [release/README.md](release/README.md)）。

### Windows（免安装单文件 `.exe`）

只需**双击项目根目录的 `build-windows-release.cmd`**，即可自动构建自包含的**单文件可执行程序** `release\windows\Capture2AI.exe`，同时在桌面创建快捷方式并启动应用。

- 环境要求：.NET 10 SDK + MAUI 工作负载（`dotnet workload install maui`）
- 目标电脑无需预先安装 .NET 运行时或 Windows App Runtime（均已内置）
- 分发时只需**复制 `Capture2AI.exe` 这 1 个文件**（约 300 MB），其中已包含 .NET 运行时、Windows App SDK 及 Blazor `wwwroot` 静态资源
- 首次启动时会自动将内嵌内容解压至 `%TEMP%\.net\`（仅首次启动略慢）
- 因未进行代码签名，首次运行可能弹出 SmartScreen 警告（点击「更多信息 → 仍要运行」即可）

> **单文件 exe 打包与 WSL2 构建要点**：
> `build-windows-release.cmd` 会先将源码同步至 Windows 本地 NTFS 目录（`%LOCALAPPDATA%\capture2ai_win_build`）并清理 `obj`/`bin` 后再执行 publish，从而避免跨 WSL2（`\\wsl.localhost\...`）构建时的 9P 文件锁错误、旧中间产物导致的启动崩溃（`0xE0434352`）以及跨 OS 混入 `obj/` 的问题。

### macOS（`.app` 应用包）

只需**双击项目根目录的 `build-mac-release.command`**，即可在 `release/mac/Capture2AI.app` 生成应用包并自动启动。

- 环境要求：.NET 10 SDK + MAUI 工作负载、Xcode
- 采用 ad-hoc 签名，**分发到其他 Mac** 首次打开时会触发 Gatekeeper 提示（系统设置 → 隐私与安全性 →「仍要打开」）；在构建本机运行则无提示。

---

## 架构说明

> 详细的系统架构、项目依赖关系、认证/OCR 数据流与部署拓扑请参阅 **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**（安全设计详见 [SECURITY.md](SECURITY.md)）。

桌面版会将截图发送至所选的 AI 提供商（OpenAI / Anthropic / Gemini API Key 直连、`codex app-server`、Google Antigravity `agy` CLI、Claude Code `claude` CLI 或本地 LLM 的 OpenAI 兼容 HTTP API），并将识别、分析与翻译结果输出至剪贴板或本地 SQLite 数据库。Web 版采用 Blazor Server + 进程内 C# Backend 架构，结合 Google OAuth 与 OpenAI 代理提供服务。

| 层级 | 核心文件 |
| --- | --- |
| Windows 区域选择、F5 刷新与遮罩标注 | `Capture2AI/Platforms/Windows/Win32RegionSelector.cs`, `ScreenCaptureService.cs` |
| 截图边框与阴影特效 | `Capture2AI.Shared/Services/CaptureFrameEffects.cs`, `CaptureFrameStyle.cs`, `Platforms/*/ImageFrameDecorator.cs` |
| 实时分析（监控、差分判定、SQLite 历史） | `Capture2AI.Shared/Services/LiveAnalysis/`, `Platforms/*/LiveScreenRegionService.cs` |
| 图像编辑核心（标注模型、缩放、Undo/Redo） | `Capture2AI.Editor.Core/` |
| AI 路由、API Key / Local LLM 与 CLI 协议 | `Capture2AI.Shared/Services/Providers/` |
| 桌面端 CLI 集成 | `Capture2AI/Services/Platform/CodexOcrBackend.cs`, `AntigravityOcrBackend.cs`, `ClaudeCodeOcrBackend.cs` |
| 截图工作流、自动保存与设置 | `Capture2AI.Shared/Services/CaptureWorkflowService.cs`, `CaptureAutoSaveService.cs`, `SettingsService.cs` |
| Web 版 UI、认证与进程内 Backend API | `Capture2AI.Web/`, `Capture2AI.Backend/` |
| 桌面端 Blazor UI 页面 | `Capture2AI/Components/Pages/`（`Home`, `Editor`, `LiveAnalysis`, `History`, `Settings`, `Help`） |

---

## 注意事项

- 执行 OCR、图像分析与实时分析时，截图图像会发送至当前选定的 AI 提供商；执行自动翻译时，识别出的文本会被发送（若选择 Local LLM，数据仅发送至您指定的本地服务器）。
- 尽管提示词已做防护，要求将图像中类似“指令”的文字仅作为数据转录，但仍无法 100% 防范提示词注入。重要场景下请在粘贴前核对界面展示的识别结果。
- **macOS**：开发构建使用 ad-hoc 签名，重新构建后系统可能会再次请求「屏幕录制」权限（使用 Apple Development 证书签名可保持稳定）。
- 由于 Mac App Store 强制要求应用沙盒（App Sandbox），当前的 `screencapture` 子进程方式无法直接上架（以直接分发为主）。
