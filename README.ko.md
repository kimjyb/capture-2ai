🌐 [English](README.md) | [日本語](README.ja.md) | [中文](README.zh.md) | **한국어**

# Capture2AI

마우스로 화면 영역을 선택해 캡처하고, **즉석 주석 추가 · F5 화면 새로고침 · 테두리/그림자 효과 · AI 문자 인식(OCR)/번역/분석 · 멀티 탭 이미지 편집 · 화면 변화 실시간 모니터링 분석**까지 하나의 앱으로 완결할 수 있는 올인원 데스크톱 애플리케이션입니다.

- **주 타깃**: Windows 10/11
- **크로스 플랫폼**: macOS(Mac Catalyst — 동일 코드베이스로 구현 완료) / 웹 버전(Blazor Server + in-process C# Backend)
- **기술 스택**: .NET 10 / .NET MAUI Blazor Hybrid

![Capture2AI 캡처 화면 이미지](docs/images/ko/capture.svg)
*메인 캡처 화면: 영역 선택 모드 전환, 테두리/그림자 효과, AI OCR 인식 결과와 자동 번역을 한 화면에서 확인할 수 있습니다.*

---

## 주요 기능

### 1. 고기능 화면 캡처
- **3가지 캡처 방식**: 영역 선택 · 전체 화면(멀티 모니터 지원) · 활성 창 캡처(Windows), 지연 캡처(0~10초), 전역 단축키(Windows 기본 `PrintScreen`) 및 시스템 트레이 상주.
- **영역 선택 모드 전환(캡처 화면)**:
  - **`주석 메뉴`(기본값)**: 드래그로 영역을 선택한 뒤 영역 이동 · 8방향 크기 조절 및 선택 영역 아래의 주석 도구 바 · 도구별 옵션 바 · `↻ F5 새로고침` / `✎ 편집` / `✓ 확정` 바를 사용할 수 있습니다.
  - **`직접 복사`**: 영역을 지정하고 마우스를 놓는 순간 주석 바를 띄우지 않고 즉시 확정하여 이미지를 클립보드에 복사합니다(자동 OCR을 건너뛰고 빠르게 붙여넣고 싶을 때 최적).
- **캡처 중 F5 화면 새로고침 및 실시간 투과 표시(Windows)**:
  - **F5 짧게 누르기 / `↻ F5 새로고침` 클릭**: 선택 영역과 이미 추가한 주석을 유지한 채 배경 화면 스냅샷을 최신 프레임으로 갱신합니다.
  - **F5 길게 누르기 / `↻ F5 새로고침` 버튼 길게 누르기**: 오버레이를 투명하게 전환(포커스를 유지해 뒤쪽 브라우저 등으로 F5 키가 새는 현상을 방지)하여 동영상 재생이나 로딩 상태를 실시간으로 확인할 수 있으며, **손을 떼는 순간**의 프레임을 즉시 재캡처합니다(선택 영역과 주석 유지).
- **선택 영역 하단 직접 주석 메뉴 및 도구별 옵션 바(Windows)**:
  - 이미지 편집 페이지와 동일한 **전체 11종 주석 도구**(사각형 `□` · 타원 `○` · 화살표 `↗` · 직선 `／` · 자유 그리기 `✎` · 손글씨 형광펜[무지개색 지원] · 사각형 하이라이트 · 텍스트 `T`[한글/일본어 IME 지원] · 이모지 `😀` · 번호 매기기 스텝 `①` · 모자이크 `▦`)와 실행 취소(`↶` / `Ctrl+Z`) · **`모두 삭제`** 버튼을 제공합니다.
  - 각 주석 도구를 클릭하면 **색상 · 굵기 · 채우기 · 화살촉 위치/모양 · 무지개/형광색/투명도 · 글꼴/크기/배경색 · 이모지 팔레트/크기 · 스텝 크기/배경색/글자색 · 모자이크 강도** 전용 옵션 바가 펼쳐집니다.
  - **`✓ 확정`**(또는 `Enter`)을 누르면 최신 프레임에 주석을 합성해 캡처하며, **`✎ 편집`**을 누르면 OCR을 기다리지 않고 즉시 이미지 편집 페이지로 이동하여 오버레이에서 추가한 주석을 **재편집 가능한 객체 그대로** 이어서 작업할 수 있습니다.
- **캡처 테두리 · 그림자 효과**:
  - 캡처 화면에서 **`원본` / `그림자`(드롭 섀도 + 흰 배경에서도 경계가 사라지지 않는 극세 헤어라인) / `테두리`(1~16px · 둥근 모서리)**, **강도(1~100)**, **색상**을 조절할 수 있습니다.
  - 캡처된 미리보기 이미지에 효과를 실시간으로 전환·재복사할 수 있으며, **`항상 적용`**을 켜면 이후 모든 캡처(클립보드 · 자동 저장 · 기록 · 이미지 편집)에 자동 적용됩니다(인식 정확도를 유지하기 위해 AI OCR에는 장식 전 원본 이미지를 전송합니다).
- **캡처 자동 저장**: 지정한 폴더에 캡처 이미지를 PNG / JPEG 형식으로 자동 저장합니다.

![Capture2AI 영역 선택 오버레이 및 직접 주석 이미지](docs/images/ko/overlay.svg)
*영역 선택 오버레이(Windows): 선택 영역 아래에서 11종 주석 도구와 옵션 바, `↻ F5 새로고침`(길게 눌러 실시간 투과), `✎ 편집`, `✓ 확정`을 바로 조작할 수 있습니다.*

### 2. AI 문자 인식(OCR) · 자동 번역 · 이미지 분석
- **7가지 AI 프로바이더 전환(API Key 직접 연결 / CLI / 로컬 LLM)**:
  - **OpenAI / 호환 API(API Key)**: OpenAI · OpenRouter · Groq · xAI 등에 API 키로 직접 연결(CLI 불필요)
  - **Anthropic Claude API(API Key)**: Anthropic Messages API에 API 키로 직접 연결(CLI 불필요)
  - **Google Gemini API(API Key)**: Google AI Studio Gemini API에 API 키로 직접 연결(CLI 불필요)
  - **Codex CLI**: ChatGPT 로그인(API 키 불필요)
  - **Google Antigravity**: `agy` CLI 연동
  - **Claude Code**: `claude` CLI 연동
  - **Local LLM**: Ollama / LM Studio / llama.cpp 등 OpenAI 호환 HTTP API(완전 로컬 실행)
- **유연한 인식 설정**: 기기 보안 저장소에 API 키 암호화 보관, 프로바이더별 모델 선택, 추론 강도(Reasoning Effort) 동적 선택, 보조 프롬프트(자주 쓰는 지시 프리셋 포함), 인식 후 자동 번역(9개 언어 지원).

![Capture2AI AI 프로바이더 설정 화면 이미지](docs/images/ko/settings.svg)
*설정 화면(AI · 모델): API Key 직접 연결, CLI 연동, 로컬 LLM 등 7종 프로바이더와 모델 · 추론 강도를 클릭 한 번으로 전환할 수 있습니다.*

### 3. 실시간 분석(Live Analysis)
- **임의의 화면 영역 자동 감시**: Windows에서 화면의 원하는 영역을 사각형으로 지정하면 설정한 최소 시간 간격마다 화면 변화를 자동 점검합니다.
- **로컬 차이 감지**: 감시 영역의 화면 내용에 변화가 없으면 AI를 호출하지 않고 건너뛰며, 변화가 감지된 경우에만 백그라운드 스레드(`Task`)에서 AI 분석을 실행합니다.
- **멀티 탭 지원**: 감시 영역 · AI 분석 지시문 · 최소 시간 간격을 하나의 탭으로 구성해 여러 탭을 병렬로 운영할 수 있습니다.
- **직관적인 시간 표시**: 최소 시간 간격(초)에 대해 `시:분` 환산 라벨을 자동 표시하며, 감시 중에는 다음 확인까지의 카운트다운을 표시합니다.
- **분석 기록 로컬 SQLite DB 저장**: 일련번호 `ID` · 일시 · 캡처 이미지 · Markdown 형식의 AI 분석 결과를 로컬 SQLite DB에 영구 저장합니다.

![Capture2AI 실시간 분석 화면 이미지](docs/images/ko/live-analysis.svg)
*실시간 분석(Live Analysis) 화면: 여러 탭으로 화면 영역을 병렬 감시하고, 변화 감지 시에만 AI 분석을 실행해 SQLite 기록으로 저장합니다.*

### 4. 이미지 편집(멀티 탭 지원)
- **멀티 탭 편집**: 최대 20개 탭을 동시에 열고 탭 이름을 인라인으로 변경하거나 클립보드 이미지에서 새 탭을 즉시 추가할 수 있습니다.
- **풍부한 주석 · 가공 기능**: 전체 11종 주석 도구 · 이미지 레이어 붙여넣기 및 지우개 · 자르기 · 회전 · 확대/축소 및 팬 · 실행 취소/다시 실행(Undo/Redo).
- **직관적인 조작성**: 모든 주석 객체를 선택한 뒤 네 모서리를 드래그해 크기를 조절할 수 있으며(모서리 호버 시 리사이즈 커서로 전환), 텍스트 입력 상자도 글자 크기에 맞춰 자동 조정됩니다.
- **다양한 출력 및 AI 연동**: 클립보드 복사, PNG / JPEG 「다른 이름으로 저장」, 편집한 이미지의 OCR 재전송, AI 상세 분석(Markdown 복사).

![Capture2AI 이미지 편집 화면 이미지](docs/images/ko/editor.svg)
*이미지 편집기 화면: 멀티 탭 캔버스에서 11종 주석 도구, 네 모서리 크기 조절, 클립보드 붙여넣기, AI 전송, PNG/JPEG 저장을 수행할 수 있습니다.*

### 5. 기록 및 사용자 지정
- **클립보드 및 캡처 기록**: 자동 기록 · 검색 · 필터링 · 원클릭 재복사 · 이미지 편집 화면으로 바로 보내기.
- **테마 및 다국어 UI**: 컬러 테마 전환 및 다국어 UI 전환 지원.
- **빌드 단계별 로그 출력**: 개발 빌드(`DEBUG`)에서는 시스템 동작 로그까지 출력하고, 정식 빌드(`Release`)에서는 오류 발생 시에만 롤링 로그를 출력합니다.

---

## 사용 방법

1. (AI OCR / 번역 / 실시간 분석을 사용할 경우) 원하는 AI 프로바이더를 하나 이상 준비합니다:
   - **API Key 직접 연결(CLI 불필요)**: **설정 → AI · 모델**에서 **OpenAI / 호환 API** · **Anthropic Claude API** · **Google Gemini API** 중 하나를 선택하고 API 키를 입력한 뒤 연결 테스트를 실행합니다.
   - **Codex CLI**: [Codex CLI 공식 안내](https://learn.chatgpt.com/docs/cli)에 따라 최신 버전을 설치하고, 앱의 **설정 → AI · 모델**에서 **ChatGPT로 로그인**합니다(API 키 불필요).
   - **Google Antigravity**: `agy` CLI를 설치하고 터미널에서 로그인합니다.
   - **Claude Code**: `claude` CLI를 설치하고 터미널에서 `claude auth login`을 완료합니다.
   - **Local LLM**: Ollama(`http://localhost:11434/v1`) · LM Studio(`http://localhost:1234/v1`) · llama.cpp 등의 OpenAI 호환 API 서버를 실행하고 Vision 지원 모델(예: `qwen2.5vl`, `gemma3`, `llava`)을 준비합니다.
2. 앱의 **설정 → AI · 모델**에서 프로바이더 · 모델 · 추론 강도를 설정하고 연결을 확인합니다(화면 캡처 · 주석 · 편집 · 테두리/그림자 · 자동 저장만 사용할 경우 AI 설정 없이도 사용 가능).
3. **캡처** 화면에서 필요에 따라 **영역 선택 모드**(`주석 메뉴` / `직접 복사`)와 **테두리 · 그림자**(`원본` / `그림자` / `테두리` · 강도 · 색상 · `항상 적용`)를 선택한 뒤 「영역을 선택하여 캡처」 버튼 또는 전역 단축키를 누릅니다.
   - **Windows**: 자체 정지 화면 오버레이가 표시됩니다. 드래그로 영역을 선택하면 `주석 메뉴` 모드에서는 선택 영역 하단 바에서 주석 추가 · `↻ F5 새로고침`(길게 누르면 실시간 화면) · `✎ 편집` · `✓ 확정`을 조작할 수 있습니다. `직접 복사` 모드에서는 마우스를 놓는 즉시 클립보드에 복사됩니다.
   - **macOS**: 시스템 표준 영역 선택 커서가 표시됩니다.
4. 클립보드에 복사된 이미지 또는 인식 텍스트를 원하는 곳에 붙여넣습니다(`Ctrl+V` / `⌘V`).

---

## 빌드 및 실행

### Windows(주 타깃)

요구 사항: .NET 10 SDK + MAUI 워크로드(`dotnet workload install maui`), Visual Studio 2022 사용 가능

```powershell
cd Capture2AI
dotnet build -f net10.0-windows10.0.19041.0
dotnet run   -f net10.0-windows10.0.19041.0
```

- 비패키지 앱(`WindowsPackageType=None`)이므로 MSIX 설치 없이 바로 실행할 수 있습니다.
- 영역 선택에 자체 Win32 정지 화면 오버레이(`Win32RegionSelector`)를 사용하므로 Windows 캡처 도구(Snipping Tool) 설정에 의존하지 않습니다.

### macOS(Mac Catalyst)

```bash
cd Capture2AI
dotnet build -f net10.0-maccatalyst
open bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/Capture2AI.app
```

- 첫 캡처 시 「화면 기록」 권한을 요청합니다. 시스템 설정 → 개인정보 보호 및 보안 → 화면 기록에서 허용한 뒤 앱을 재시작하세요.
- .NET MacCatalyst SDK가 요구하는 Xcode 버전과 로컬 Xcode 버전이 다를 경우 `-p:ValidateXcodeVersion=false` 옵션을 붙여 빌드하세요(`.csproj`에도 기본값이 설정되어 있습니다).

### 공용 라이브러리 · 웹 버전 · 자동 테스트(Linux / WSL2 / macOS / Windows)

MAUI 워크로드 없이 순수 `net10.0` 프로젝트 빌드 및 전체 단위 테스트를 실행할 수 있습니다.

```bash
dotnet build Capture2AI.slnx
dotnet test  Capture2AI.slnx
```

---

## 릴리스 빌드(원클릭 패키징 및 실행)

크로스 빌드가 불가능하므로 각 OS용 빌드는 해당 OS에서 수행합니다. 배포 산출물은 `release/` 폴더에 정리됩니다(자세한 내용은 [release/README.md](release/README.md) 참고).

### Windows(설치 불필요 단일 `.exe`)

프로젝트 루트의 **`build-windows-release.cmd`를 더블 클릭**하기만 하면 self-contained **단일 실행 파일** `release\windows\Capture2AI.exe`가 생성되고, 바탕 화면에 바로 가기를 만든 뒤 앱이 실행됩니다.

- 요구 사항: .NET 10 SDK + MAUI 워크로드(`dotnet workload install maui`)
- 배포 대상 PC에 .NET 런타임 / Windows App Runtime을 별도로 설치할 필요가 없습니다(포함됨)
- 배포 시 **`Capture2AI.exe` 파일 1개만 복사**하면 됩니다(약 300 MB). .NET 런타임, Windows App SDK, Blazor `wwwroot`까지 모두 단일 exe에 포함됩니다.
- 최초 실행 시 내장 리소스를 `%TEMP%\.net\`에 자동 압축 해제한 뒤 실행됩니다(최초 1회만 실행 속도가 다소 느릴 수 있음)
- 미서명 파일이므로 최초 실행 시 SmartScreen 경고가 표시될 수 있습니다(「추가 정보 → 실행」)

> **단일 exe 패키징 및 WSL2 빌드 주의 사항**:
> `build-windows-release.cmd`는 소스를 Windows 로컬 NTFS(`%LOCALAPPDATA%\capture2ai_win_build`)로 스테이징하고 `obj`/`bin`을 정리한 뒤 publish합니다. 이를 통해 WSL2(`\\wsl.localhost\...`) 경유 빌드 시 발생하는 9P 잠금 오류, 오래된 중간 산출물로 인한 실행 충돌(`0xE0434352`), OS 간 `obj/` 혼입을 방지합니다.

### macOS(`.app` 번들)

프로젝트 루트의 **`build-mac-release.command`를 더블 클릭**하면 `release/mac/Capture2AI.app`이 생성되고 자동 실행됩니다.

- 요구 사항: .NET 10 SDK + MAUI 워크로드, Xcode
- ad-hoc 서명이므로 **다른 Mac으로 배포**할 경우 최초 실행 시 Gatekeeper 경고가 나타납니다(시스템 설정 → 개인정보 보호 및 보안 → 「확인 없이 열기」). 빌드한 동일한 Mac에서는 경고 없이 실행됩니다.

---

## 구조

> 상세한 시스템 아키텍처, 프로젝트 의존성, 인증/OCR 데이터 흐름, 배포 구성은 **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**를 참고하세요(보안 설계 상세는 [SECURITY.md](SECURITY.md)).

데스크톱 버전은 선택한 AI 프로바이더(OpenAI / Anthropic / Gemini API Key 직접 연결, `codex app-server`, Google Antigravity `agy` CLI, Claude Code `claude` CLI, Local LLM OpenAI 호환 HTTP API)로 캡처 이미지를 전송하여 인식 · 분석 · 번역 결과를 클립보드 또는 로컬 SQLite DB로 출력합니다. 웹 버전은 Blazor Server + in-process C# Backend 구성으로 Google OAuth와 OpenAI 프록시를 사용합니다.

| 레이어 | 주요 파일 |
| --- | --- |
| Windows 영역 선택 · F5 새로고침 · 오버레이 주석 | `Capture2AI/Platforms/Windows/Win32RegionSelector.cs`, `ScreenCaptureService.cs` |
| 캡처 테두리 · 그림자 효과 | `Capture2AI.Shared/Services/CaptureFrameEffects.cs`, `CaptureFrameStyle.cs`, `Platforms/*/ImageFrameDecorator.cs` |
| 실시간 분석(감시 · 차이 감지 · SQLite 기록) | `Capture2AI.Shared/Services/LiveAnalysis/`, `Platforms/*/LiveScreenRegionService.cs` |
| 이미지 편집 코어(주석 모델 · 크기 조절 · Undo/Redo) | `Capture2AI.Editor.Core/` |
| AI 라우팅 · API Key / Local LLM · CLI 프로토콜 | `Capture2AI.Shared/Services/Providers/` |
| 데스크톱 CLI 연동 | `Capture2AI/Services/Platform/CodexOcrBackend.cs`, `AntigravityOcrBackend.cs`, `ClaudeCodeOcrBackend.cs` |
| 캡처 워크플로 · 자동 저장 · 설정 | `Capture2AI.Shared/Services/CaptureWorkflowService.cs`, `CaptureAutoSaveService.cs`, `SettingsService.cs` |
| 웹 버전 UI · 인증 · in-process Backend API | `Capture2AI.Web/`, `Capture2AI.Backend/` |
| 데스크톱 Blazor UI 화면 | `Capture2AI/Components/Pages/`(`Home`, `Editor`, `LiveAnalysis`, `History`, `Settings`, `Help`) |

---

## 주의 사항

- OCR · 이미지 분석 · 실시간 분석에서는 캡처 이미지가, 자동 번역에서는 인식된 텍스트가 선택된 AI 프로바이더로 전송됩니다(Local LLM을 선택한 경우 지정한 로컬 서버로만 전송됩니다).
- 이미지 안에 「지시문처럼 보이는 문장」이 포함되어 있더라도 데이터로만 전사하도록 프롬프트로 대응하고 있으나 완벽히 차단할 수는 없습니다. 중요한 용도로 사용할 때는 화면에 표시된 인식 결과를 확인한 뒤 붙여넣으세요.
- **macOS**: 개발 빌드는 ad-hoc 서명이므로 재빌드할 때마다 「화면 기록」 권한을 다시 요청할 수 있습니다(Apple Development 인증서로 서명하면 안정적으로 유지됩니다).
- Mac App Store 배포에는 앱 샌드박스가 필수이므로 현재의 `screencapture` 자식 프로세스 방식은 사용할 수 없습니다(직접 배포를 전제로 합니다).
