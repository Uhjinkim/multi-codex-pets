# Multi Codex Pets

[![English](https://img.shields.io/badge/English-475569?style=for-the-badge)](README.md)
[![한국어](https://img.shields.io/badge/한국어-2563eb?style=for-the-badge)](README.ko.md)

코딩 에이전트의 활동에 반응하는 데스크톱 펫입니다.
여러 펫을 화면에 띄우고, 세션을 연결하고, 펫마다 소리와 모습을 꾸밀 수 있습니다.

## 설치

[macOS](#macos) · [Windows](#windows) · [Linux](#linux-wayland)

### macOS

**Apple Silicon Mac · macOS 13 이상**

[**Mac용 다운로드**](https://github.com/Uhjinkim/multi-codex-pets/releases/latest/download/MultiCodexPets.dmg)

DMG를 열고 **MultiCodexPets.app**을 **Applications(응용 프로그램)** 폴더로
드래그한 뒤 실행하세요. 메뉴 막대 아이콘에서 **설정**을 열어 펫을 선택하면 됩니다.

터미널에서 최신 버전을 다운로드하고 설치 창을 열 수도 있습니다.

```bash
curl -fL --retry 3 -o "$HOME/Downloads/MultiCodexPets.dmg" \
  "https://github.com/Uhjinkim/multi-codex-pets/releases/latest/download/MultiCodexPets.dmg" \
  && open "$HOME/Downloads/MultiCodexPets.dmg"
```

설치 창에서 앱을 **Applications** 폴더로 드래그하면 설치가 끝납니다.
업데이트할 때는 실행 중인 앱을 종료하고 새 버전으로 교체하세요.
기존 펫, 소리, 설정은 유지됩니다.

### Windows

Windows 10 이상 · x64 및 ARM64

[**Windows용 설치 파일 다운로드**](https://github.com/Uhjinkim/multi-codex-pets/releases/download/windows-v1.1.0/MultiCodexPets-Setup.exe) · [포터블 버전 및 체크섬](https://github.com/Uhjinkim/multi-codex-pets/releases/tag/windows-v1.1.0)

실행 중인 앱은 트레이에서 종료한 뒤 `MultiCodexPets-Setup.exe`를 실행하세요. 설치 프로그램이 PC에 맞는 버전을 선택하고 현재 사용자 계정의 시작 메뉴에 바로가기를 추가합니다. 코드 서명이 없어 Windows 보안 경고가 표시될 수 있습니다.

[Windows 빌드 및 설치 파일 만들기](DEVELOPMENT.md#windows-app) · [소스 코드](windows/)

### Linux (Wayland)

상단 바 메뉴에는 PyGObject와 libdbusmenu-glib이 필요합니다(Arch 패키지 `python-gobject`, `libdbusmenu-glib`).

[`linux/`](linux)에 있는 Linux 버전은 [Quickshell](https://quickshell.org)용 QML로 작성했으며
Wayland에서 바로 실행됩니다. 컴파일할 필요가 없습니다.
Quickshell, Qt 6 Multimedia, Qt 6 Image Formats(WebP), Python 3.11 이상을 설치한 뒤 실행하세요.

```bash
git clone https://github.com/Uhjinkim/multi-codex-pets.git ~/multi-codex-pets
mkdir -p ~/.config/quickshell
ln -s ~/multi-codex-pets/linux ~/.config/quickshell/multi-codex-pets
qs -c multi-codex-pets
```

펫을 우클릭하면 메뉴가 열립니다. 트레이 아이콘도 쓸 수 있습니다(Waybar 같은 트레이 표시 프로그램 필요).
아래 명령은 Hyprland 단축키로 지정할 수 있습니다.

```bash
qs -c multi-codex-pets ipc call pets settings   # toggle, refresh, quit도 가능
```

시작할 때 Wayland 컴포지터의 지원 기능을 확인해 표시 방식을 선택합니다.

- **Hyprland**에서는 모니터별 작업 영역과 전역 커서 위치를 사용합니다.
- **Sway 등 Layer Shell 지원 환경**에서는 컴포지터가 할당한 영역에 펫을 표시합니다. 전역 커서 추적은 꺼집니다.
- **Layer Shell을 사용할 수 없는 환경**에서는 일반 창에 펫을 표시하고 창 안에서만 커서를 추적합니다. 창 안의 위치와 데스크톱 위치는 따로 저장합니다.

오버레이에서 펫을 클릭해도 아래 창에 입력을 전달하려면 동작 설정에서 **펫을 통과해 클릭**을 켜세요.
다시 펫을 조작하려면 트레이나 위의 IPC 명령으로 설정을 열어 해제하세요.

‘동작 줄이기’는 앱 안에서 설정합니다. Codex가 일반적인 위치에 없으면 기본 펫을 쓰기 위해 `CODEX_APP_PATH`를 지정하세요.

## 내 취향대로 사용하기

- **펫 선택:** 여러 펫을 동시에 띄우고, 설치된 Codex의 기본 펫이나 직접 추가한
  커스텀 펫을 사용할 수 있습니다. 앱에 펫 모음이 포함되어 있지는 않습니다.
- **에이전트 연결:** Codex, Claude, Orca, Antigravity 세션을 연결하면
  에이전트의 활동이 펫의 애니메이션으로 표시됩니다.
- **움직임 선택:** 세션 따라가기, 돌아다니기, 원하는 동작 재생 중에서 고르세요.
  드래그로 위치를 옮기거나 위치를 잠글 수도 있습니다.
- **소리 설정:** 클릭음과 알림음을 직접 추가하세요.
  전체 펫과 개별 펫의 볼륨·음소거를 각각 조절할 수 있습니다.
- **펫 꾸미기:** 이름을 바꾸고 이름표를 꾸미거나 다른 모니터로 옮길 수 있습니다.

펫을 우클릭하면 설정과 빠른 동작을 사용할 수 있습니다.
설정의 펫 격자에도 각 펫의 **동작 미리보기**, **소리 설정**, 옵션 메뉴가 있습니다.

## V2 펫의 커서 바라보기

V2 펫을 우클릭하고 **커서 바라보기**를 선택하세요.

- **끄기:** 기본 애니메이션을 유지합니다.
- **항상:** 쉬거나 입력을 기다릴 때, 작업이 완료되었을 때 커서를 바라봅니다.
- **흔들 때만:** 마우스를 흔들면 잠깐 커서를 바라봅니다.

설정은 선택한 펫에만 적용됩니다. 작업 중 애니메이션, 드래그, macOS의
동작 줄이기 설정이 우선합니다. ‘흔들 때만’은 마우스 움직임을 감지하므로
시스템의 커서 확대 기능을 켤 필요는 없습니다.

## 펫과 소리 추가

설정의 펫 검색에서 Codex Pets의 캐릭터를 찾아보세요.
사이트 안내에 따라 설치한 뒤 **펫 새로고침**을 누르면 됩니다.
커스텀 펫의 기본 저장 위치는 `~/.codex/pets`입니다.

각 펫의 소리 설정에서는 이름이나 별칭으로 Myinstants를 검색할 수 있습니다.
사이트에서 미리 듣고 다운로드한 파일을 클릭음 또는 알림음으로 추가하세요.
추가한 소리도 미리 들어 보고 사용할 소리를 고를 수 있습니다.

## 세션 알림

**설정 → 동작**에서 어떤 활동 변화에 소리를 낼지 선택하세요.
Orca 에이전트가 다른 에이전트에 메시지를 보낼 때의 알림도 별도로 켤 수 있습니다.
메뉴 막대의 **세션 소리 알림**으로 세션 알림을 켜거나 끌 수 있습니다.

## 개인정보

세션 추적은 로컬 데이터를 사용합니다. 대화 데이터를 전송하거나 사용 통계를
수집하지 않습니다. 펫·소리 검색은 브라우저에서 해당 사이트를 엽니다.

## 개발

소스 빌드, 커스텀 펫 형식, 배포 방법은
[개발 참고 문서(영어)](DEVELOPMENT.md)를 확인하세요.

## 라이선스

[MIT](LICENSE)
