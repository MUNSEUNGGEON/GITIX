# GITIX

GITIX는 Windows에서 저장소 상태를 살펴보고, 파일 변경을 검토해 커밋하거나 원격 저장소와 동기화할 수 있는 한국어 Git 클라이언트입니다. C#과 WPF로 작성했으며 설치된 Git for Windows를 사용합니다.

## 시작하기

Windows 10 또는 11, Git for Windows, .NET 8 SDK가 필요합니다. 이 저장소를 받은 뒤 PowerShell에서 프로젝트를 실행하세요.

```powershell
git clone https://github.com/MUNSEUNGGEON/GITIX.git
Set-Location GITIX
dotnet run --project .\GitWorkbench\GitWorkbench.csproj
```

실행 파일을 만들려면 `dotnet build .\GitWorkbench\GitWorkbench.csproj -c Release`를 실행하세요. `GitWorkbench\bin\Release\net8.0-windows\GITIX.exe`가 생성됩니다. 이 빌드를 실행하려면 .NET 8 Desktop Runtime이 필요하며, 실행 파일은 같은 폴더의 DLL과 설정 파일을 함께 사용합니다.

앱에서 **저장소 홈 → 폴더 열기**를 선택하세요. 처음 시작하는 프로젝트는 **새 저장소 초기화**, 원격 프로젝트를 내려받으려면 **URL로 Clone**을 사용하세요. Git을 찾지 못하면 **원격 · 설정 → git.exe 선택**에서 경로를 지정할 수 있습니다.

## 주요 작업

| 작업 | 화면과 동작 |
| --- | --- |
| 변경 내용 확인 | **변경 사항**에서 파일을 선택하고, 작업 폴더 또는 스테이징 비교를 봅니다. |
| 로컬 커밋 | 파일별 **포함** 또는 **모두 포함**을 누르고 메시지를 입력한 뒤 **로컬 커밋**을 누릅니다. 작성자 정보는 **원격 · 설정**에서 저장소 단위로 설정합니다. |
| 브랜치와 커밋 이력 | **브랜치 · 이력**에서 로컬 브랜치를 생성·전환합니다. 커밋을 선택하면 하단에 작성자, 날짜, 변경 파일과 줄 수가 표시됩니다. 파일을 선택하면 추가·삭제된 줄을 확인할 수 있습니다. 병합 커밋은 첫 번째 부모를 기준으로 비교합니다. |
| 원격 동기화 | 상단 **Fetch**로 원격 정보를 가져오고, **Pull**로 로컬 브랜치를 업데이트합니다. Pull은 fast-forward만 지원합니다. 이력이 갈라지면 이력 화면에서 확인한 뒤 Git Bash에서 병합 방식을 선택하세요. **Push**는 대상 브랜치를 확인한 뒤 실행합니다. |
| Stash로 임시 보관 | **변경 사항 → 임시 보관**에서 파일 변경을 보관합니다. 새 파일도 포함할 수 있습니다. **Stash · 임시 보관**에서 다시 적용하면 보관 항목은 목록에 남습니다. |
| 파일 변경 폐기 | **변경 사항**에서 추적 중인 파일을 선택하고 **선택 파일 변경 폐기**를 누릅니다. 스테이징되지 않은 수정만 되돌리며, 이미 스테이징한 내용은 유지합니다. |
| 마지막 로컬 커밋 취소 | **브랜치 · 이력 → 마지막 로컬 커밋 취소**를 누릅니다. 취소 후 파일 변경은 스테이징에 남습니다. 마지막 Fetch에서 원격에 포함된 것으로 확인된 커밋과 첫 커밋·병합 커밋은 차단합니다. |
| 로그와 외부 도구 | **명령 로그**에서 실행 명령과 종료 코드를 확인하고, **Git Bash 열기**로 현재 저장소에서 터미널을 엽니다. |

**로컬 커밋과 Push는 별개입니다.** 로컬 커밋은 내 PC에 기록됩니다. 원격에 올리고 싶을 때만 Push하세요. 파일 변경 목록이 비어 있어도 아직 Push하지 않은 커밋이 남아 있을 수 있습니다.

상단 모드 버튼으로 다크·라이트 테마를 전환할 수 있습니다. 왼쪽 패널의 토글로 탐색 영역을 접거나 펼치며, 두 설정은 다시 실행해도 유지됩니다.

## 글꼴

제목 표시줄의 GITIX 로고 텍스트는 Inter Bold, 한글·영문 UI는 Pretendard, diff와 로그는 JetBrains Mono를 사용합니다. 글꼴은 앱에 포함됩니다. 원본 라이선스는 [Inter](GitWorkbench/Assets/Fonts/Inter-OFL.txt), [Pretendard](GitWorkbench/Assets/Fonts/Pretendard-OFL.txt), [JetBrains Mono](GitWorkbench/Assets/Fonts/JetBrainsMono-OFL.txt)를 참고하세요.

## 프로젝트 구성

- `GitWorkbench/MainWindow.xaml`은 WPF 화면을 정의합니다.
- `GitWorkbench/GitClient.cs`는 Git CLI 실행과 저장소 상태 처리를 맡습니다.
- `GitWorkbench/CommitHistory.cs`는 커밋 이력과 변경 파일 정보를 읽습니다.
- `GitWorkbench/Assets`와 `GitWorkbench/Themes`는 GITIX 디자인 키트의 실행용 아이콘과 다크·라이트 리소스를 담고 있습니다.
