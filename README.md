<div align="center">
  <img src="./GitWorkbench/Assets/Logo.png" alt="GITIX Logo" width="104" />
  <h1>GITIX</h1>
  <p><strong>Git Interface eXperience</strong></p>
  <p>더 직관적인 Git 작업환경, GITIX</p>
  <p>Windows 기반의 한국어 Git GUI Client</p>
  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 8" />
    <img src="https://img.shields.io/badge/C%23-WPF-239120?style=flat-square" alt="C# WPF" />
    <img src="https://img.shields.io/badge/Git-CLI-F05032?style=flat-square&logo=git&logoColor=white" alt="Git CLI" />
    <img src="https://img.shields.io/badge/Status-In%20Development-F48042?style=flat-square" alt="In development" />
  </p>
  <p><a href="#주요-기능">주요 기능</a> · <a href="#시작하기">시작하기</a> · <a href="#사용-가이드">사용 가이드</a> · <a href="#프로젝트-구성">프로젝트 구성</a></p>
</div>

---

## 프로젝트 소개

**GITIX**는 Git 명령어 기반의 버전 관리 작업을 직관적인 그래픽 인터페이스에서 수행할 수 있도록 개발된 Windows 데스크톱 애플리케이션입니다.

저장소 관리부터 변경사항 확인, 스테이징, 커밋, 브랜치 관리, 원격 저장소 동기화까지 하나의 작업환경에서 수행할 수 있습니다. C#과 WPF로 개발되었으며, 설치된 Git for Windows의 CLI를 활용합니다.

- **직관적인 작업환경** — 한국어 UI와 시각적인 변경사항 확인
- **명확한 작업 흐름** — 로컬 커밋과 원격 Push를 구분하고 주요 작업의 상태를 표시
- **일관된 디자인** — 다크·라이트 테마, 전용 아이콘 및 내장 글꼴

## 프로그램 미리보기

| 다크 모드 | 라이트 모드 |
| :---: | :---: |
| ![GITIX 저장소 홈 다크 모드](./docs/images/gitix-dark.png) | ![GITIX 저장소 홈 라이트 모드](./docs/images/gitix-light.png) |

### 브랜치 및 커밋 이력

커밋을 선택하면 아래에서 작성자, 변경 파일, 추가·삭제된 줄을 확인할 수 있습니다.

![GITIX 브랜치 및 커밋 이력](./docs/images/gitix-history.png)

[Merge · Rebase 화면 보기](./docs/images/gitix-integration.png)

[이미지 변경 비교 화면 보기](./docs/images/gitix-image-preview.png)

## 주요 기능

| 기능 | 상세 설명 |
| :--- | :--- |
| **Repository** | 로컬 저장소 열기, 초기화, Clone 및 최근 저장소 관리 |
| **Changes & Diff** | 변경 파일 확인, 텍스트 Diff와 이미지·HTML의 이전·이후 미리보기 |
| **Stage & Commit** | 파일별·전체 스테이징, 스테이징 해제, 로컬 커밋 |
| **Branch** | 로컬 브랜치 생성 및 전환 |
| **Merge & Rebase** | 로컬 브랜치 병합·리베이스, 충돌 파일 편집·해결 표시, 계속·중단 |
| **Commit History** | 최근 커밋 이력, 작성자, 변경 파일 및 추가·삭제 줄 확인 |
| **History Graph & Search** | 커밋 부모 관계와 브랜치·태그 표시, 메시지·작성자·해시 검색 |
| **Remote Sync** | Fetch, Pull (fast-forward only), Push |
| **Stash** | 변경사항 임시 보관 및 다시 적용 |
| **Undo & Discard** | 마지막 로컬 커밋 취소 및 추적 파일의 미스테이징 변경 폐기 |
| **Git Environment** | Git 실행 경로, 저장소별 작성자 정보 및 원격 URL 설정 |
| **Command Log** | 실행 명령 종류 및 종료 코드 확인, Git Bash 연동 |
| **Personalization** | 다크·라이트 테마, 좌측 패널 접기·펼치기 및 설정 유지 |

### Git 작업 흐름

```mermaid
flowchart LR
    A[Repository] --> B[Changes / Diff]
    B --> C[Stage]
    C --> D[Commit]
    D --> E[Push]
    F[Remote] --> G[Fetch / Pull]
    G --> A
    E --> F
```

> [!TIP]
> 로컬 커밋과 Push는 별도의 작업입니다. 변경 파일 목록이 비어 있어도 아직 원격 저장소에 전송하지 않은 커밋이 남아 있을 수 있습니다.

## 시작하기

### 실행 환경

| 항목 | 요구 사항 |
| :--- | :--- |
| 운영체제 | Windows 10 / 11 |
| Git | [Git for Windows](https://git-scm.com/download/win) |
| 개발 및 소스 빌드 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |
| 프레임워크 종속 빌드 실행 | .NET 8 Desktop Runtime |

### 소스코드 다운로드 및 실행

```powershell
git clone https://github.com/MUNSEUNGGEON/GITIX.git
Set-Location GITIX
dotnet run --project .\GitWorkbench\GitWorkbench.csproj
```

### Release 빌드

```powershell
dotnet build .\GitWorkbench\GitWorkbench.csproj -c Release
```

빌드 결과:

```text
GitWorkbench/bin/Release/net8.0-windows/GITIX.exe
```

위 명령은 프레임워크 종속 빌드입니다. 실행 시 .NET 8 Desktop Runtime 및 출력 폴더에 함께 생성되는 DLL과 설정 파일이 필요합니다.

### Windows x64 설치 패키지 빌드

```powershell
.\installer\Build-GITIX.ps1 -Version 0.2.0
```

스크립트는 .NET 8 Desktop 런타임을 포함한 폴더형 게시본과 사용자 단위 설치용 `GITIX_Setup_x64.msi`를 만듭니다. 빌드 경로는 실행 결과에 표시됩니다. 설치 후에도 Git for Windows는 별도로 필요합니다. MSI를 제거해도 저장소와 앱의 사용자 설정은 유지됩니다.

설치·실행·제거를 검증하려면 기존 GITIX 설치가 없는 테스트 계정에서 `installer/Test-GITIX.ps1`에 생성된 MSI 경로를 지정해 실행하세요.

### 개발 검증

PowerShell에서 아래 명령을 실행하세요. 두 테스트는 임시 저장소를 사용합니다.

```powershell
dotnet run --project .\tests\Gitix.Smoke\Gitix.Smoke.csproj
dotnet run --project .\tests\Gitix.DesktopSmoke\Gitix.DesktopSmoke.csproj
```

## 사용 가이드

### 여러 저장소 전환하기

왼쪽 **작업공간**에서 저장소를 등록하거나 전환하세요. 앱을 열어 둔 동안 각 저장소의 커밋 초안과 화면 상태를 보관합니다. **등록 해제**는 디스크의 저장소나 Git 기록에 영향을 주지 않습니다.

### 처음 커밋하기

1. **저장소 홈**에서 **폴더 열기**, **새 저장소 초기화**, **URL로 Clone** 중 하나를 선택합니다.
2. **변경 사항**에서 파일을 선택하고 작업 폴더 또는 스테이징 비교를 확인합니다.
3. 기록할 파일을 **포함**하고 메시지를 입력한 뒤 **로컬 커밋**을 누릅니다. 이름과 이메일을 등록해야 한다면 **원격 · 설정**에서 현재 저장소의 작성자 정보를 저장합니다.

**변경 사항**에서 PNG, JPEG, BMP, GIF, TIFF, ICO 파일을 선택하면 **작업 폴더** 모드에서 스테이징과 현재 파일을, **스테이징** 모드에서 이전 커밋과 스테이징된 이미지를 나란히 볼 수 있습니다. 텍스트 파일은 줄 단위 차이로 표시합니다. GIF와 여러 페이지가 있는 이미지는 첫 화면을 표시합니다.

`.html`이나 `.htm` 파일은 **화면 미리보기**를 눌러 양쪽 버전의 첫 화면을 이미지로 비교합니다. **코드 Diff**를 누르면 줄 단위 비교로 돌아갑니다. WebView2 런타임이 필요하며, HTML 내부 스타일과 데이터 URI 이미지를 사용합니다. 연결된 CSS·이미지와 JavaScript는 미리보기에 포함되지 않습니다.

### 원격 저장소와 동기화하기

1. 상단 **Fetch**로 원격 정보를 새로 가져옵니다.
2. 원격 변경을 가져오려면 **Pull**을 누릅니다. 앱의 Pull은 fast-forward만 지원합니다. 이력이 갈라졌다면 **브랜치 · 이력**에서 확인하세요. 앱의 **Merge · Rebase**는 로컬 브랜치를 대상으로 합니다. 원격 추적 브랜치를 직접 대상으로 삼으려면 Git Bash를 사용하세요.
3. 로컬 커밋을 공유하려면 **Push**를 누르고 대상 원격과 브랜치를 확인합니다.

### 작업을 잠시 보관하거나 되돌리기

- 커밋 전 작업을 잠시 비워두려면 **변경 사항 → 임시 보관**을 선택합니다. 새 파일도 함께 보관할 수 있습니다. 다시 작업할 때는 **Stash · 임시 보관**에서 항목을 선택하고 **선택 항목 다시 적용**을 누릅니다.
- 추적 파일의 미스테이징 수정만 지우려면 해당 파일을 선택하고 **선택 파일 변경 폐기**를 누릅니다.
- 마지막 로컬 커밋 기록을 취소하려면 **브랜치 · 이력 → 마지막 로컬 커밋 취소**를 사용합니다. 파일 변경은 스테이징에 남습니다.

### 커밋 이력 검색하기

**브랜치 · 이력**의 **이력 범위**에서 현재 브랜치 또는 모든 브랜치와 태그를 선택하세요. 검색은 선택 범위의 최근 최대 300개 커밋을 대상으로 합니다. 검색 중에는 숨겨진 커밋이 연결된 것처럼 보이지 않도록 연결선을 숨깁니다.

### 브랜치 병합·리베이스하기

**Merge · Rebase**에서 대상 로컬 브랜치를 고르고 시작하세요. 작업 폴더에 변경이 있으면 먼저 커밋하거나 Stash에 보관합니다. 충돌이 나면 앱에서 파일을 편집기로 열고, 편집을 마친 뒤 **해결 표시**를 누르세요. 모든 충돌을 해결하면 **계속**할 수 있습니다. **중단**은 작업 시작 전 상태로 돌아갑니다.

### 작업 시 참고 사항

- Stash 다시 적용은 보관 항목을 삭제하지 않습니다.
- 파일 변경 폐기는 미스테이징 변경만 되돌리며 스테이징한 내용은 유지합니다.
- 마지막 로컬 커밋 취소는 변경 내용을 스테이징 상태로 유지합니다. 첫 커밋, 병합 커밋 및 로컬 원격 추적 정보에서 원격에 포함된 것으로 확인된 커밋은 취소할 수 없습니다.
- 병합 커밋의 Diff는 첫 번째 부모를 기준으로 표시합니다.
- Git 실행 파일을 찾지 못하면 원격 · 설정에서 `git.exe` 경로를 지정하세요.

## 기술 스택

| 구분 | 기술 |
| :--- | :--- |
| Language | C# |
| UI Framework | WPF / XAML |
| Target Framework | .NET 8 (`net8.0-windows`) |
| Git Integration | Git CLI / Git for Windows |
| Configuration | JSON |
| Design | GITIX Design System / Dark & Light Theme |

## 디자인 시스템

GITIX는 네이비와 오렌지 기반의 브랜드 색상, 전용 아이콘 및 한글·영문 혼합 UI에 적합한 글꼴을 사용합니다.

| 구분 | 적용 규격 |
| :--- | :--- |
| Brand Navy | `#161D29` |
| Brand Orange | `#F48042` |
| 브랜드 타이틀 | Inter Bold |
| 일반 UI | Pretendard |
| Diff 및 명령 로그 | JetBrains Mono |
| 테마 | Dark / Light |

## 프로젝트 구성

```text
GITIX/
├── GitWorkbench/
│   ├── Assets/
│   │   ├── Fonts/             # 내장 글꼴 및 라이선스
│   │   ├── Icons/             # 다크·라이트 기능 아이콘
│   │   ├── GITIX.ico         # 실행 파일 아이콘
│   │   └── Logo.png          # 브랜드 로고
│   ├── Themes/               # 다크·라이트 테마 리소스
│   ├── App.xaml              # 애플리케이션 공통 리소스
│   ├── Typography.xaml       # 글꼴 리소스
│   ├── MainWindow.xaml       # 사용자 인터페이스
│   ├── MainWindow.xaml.cs    # 화면 동작 및 작업 제어
│   ├── GitClient.cs          # Git CLI 연동 및 상태 처리
│   ├── CommitHistory.cs      # 커밋 이력 및 변경 파일 처리
│   └── GitWorkbench.csproj   # 프로젝트 빌드 설정
├── docs/images/              # 앱 실행 화면
├── installer/                # x64 MSI 빌드 및 설치 검증
├── tests/                    # Git 연동 및 WPF 검증
└── README.md
```

## 라이선스 및 글꼴

프로젝트에 포함된 글꼴의 라이선스는 아래 원문을 참고하세요.

- [Inter — SIL Open Font License](./GitWorkbench/Assets/Fonts/Inter-OFL.txt)
- [Pretendard — SIL Open Font License](./GitWorkbench/Assets/Fonts/Pretendard-OFL.txt)
- [JetBrains Mono — SIL Open Font License](./GitWorkbench/Assets/Fonts/JetBrainsMono-OFL.txt)

현재 저장소에는 프로젝트 자체의 별도 `LICENSE` 파일이 포함되어 있지 않습니다. 글꼴 라이선스는 프로젝트 전체의 소스코드 라이선스를 의미하지 않습니다.

---

<div align="center">
  <img src="./GitWorkbench/Assets/Logo.png" alt="GITIX" width="42" />
  <p><strong>GITIX</strong><br />Git, Simplified.</p>
  <p><a href="https://github.com/MUNSEUNGGEON/GITIX">GitHub Repository</a> · <a href="https://github.com/MUNSEUNGGEON/GITIX/issues">Issues</a></p>
</div>
