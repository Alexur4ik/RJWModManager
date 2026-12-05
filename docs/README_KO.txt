RJW Mod Manager 2.0
===================

※ 이 설명은 AI가 번역했으며 오류가 있을 수 있습니다.

RimWorld + RJW 모드팩용 도구입니다(Windows, Linux, macOS 지원). 설치된 모드 표시, 호환성
검사, git으로 설치한 모드 업데이트, 새 RJW 애드온(이미 설치한 애드온의 애드온 포함) 검색을
할 수 있습니다.

실행
  필요한 것은 모두 포함되어 있습니다(.NET 런타임 내장). 따로 설치할 것이 없습니다.
  Windows   zip을 풀고 RJWModManager.exe를 실행합니다.
            모드 업데이트와 설치에는 Git이 필요합니다. 없으면 GitHub의 Git for Windows
            공식 페이지에서 휴대용 Git(MinGit, 약 35MB)을 프로그램 데이터 폴더로 내려받을지
            묻습니다. 시스템에는 아무것도 설치되지 않습니다. "설정 → 업데이트"에서도 가능합니다.
  Linux     압축을 풀고 ./RJWModManager(x64)를 실행합니다. Git은 패키지 관리자로 설치:
            sudo apt install git / sudo dnf install git / sudo pacman -S git.
            Steam, Flatpak·Snap Steam, Proton에서 실행하는 Windows 버전을 찾습니다.
  macOS     Mac에 맞는 zip(arm64 = Apple Silicon, x64 = Intel)을 풀고 RJWModManager.app을
            "응용 프로그램"으로 옮깁니다. Apple 공증을 받지 않았으므로 처음에는 오른쪽 클릭 →
            "열기" → "열기". 손상되었다고 나오면 터미널에서 실행하세요:
              xattr -dr com.apple.quarantine /Applications/RJWModManager.app
            Git: xcode-select --install(또는 brew install git).
  처음 실행할 때 언어를 선택합니다. RimWorld, 창작마당, Config 폴더 경로는 Steam으로 찾으며,
  실패하면 설정에서 지정하세요.

페이지
  설치됨
    Mods, 창작마당, 게임 Data 폴더의 모든 모드를 로드 순서대로 표시합니다.
    상태: 최신 / 업데이트 있음 / 업데이트됨 / 작동 안 함 / 확인 안 됨 / 확인 오류 /
          Workshop(Steam) / git 없음.
    표시: ✖ 비호환, ✗ 의존성 누락, ⚠ 패치/Def 충돌, ↕ 로드 순서, ⧉ 디스크의 두 번째 사본.
    "업데이트 확인"은 서버와 비교만 합니다(읽기 전용). "체크한 항목 업데이트"는 git fetch +
    reset을 실행하며, 로컬 변경이 있는 모드는 강제 옵션 없이는 건너뜁니다.
    "삭제"는 체크한(또는 선택한) 로컬 모드를 휴지통으로 옮깁니다. 창작마당 모드는 삭제하지
    않습니다(Steam에서 구독 취소). ModsConfig는 바꾸지 않습니다.
    열 머리글 클릭으로 정렬, 스페이스로 행 체크, Esc로 해제.

  호환성
    About.xml(의존성, incompatibleWith, 게임 버전, 중복, 디스크에 없는 모드), 로드 순서,
    내 규칙, RJW 위키 비호환 목록, 패치 충돌, Def 재정의. XML은 게임과 같은 방식으로
    읽습니다. "보고서 저장"은 .txt로 씁니다.

  내 규칙
    비호환 / 필요 / 뒤에 로드 / 메모. 모드는 packageId, ws:<창작마당 ID>, name:<이름>으로
    지정하며 *는 와일드카드입니다. my_rules.json에 저장됩니다.

  찾은 모드
    출처: Libidinous Loader 카탈로그, GitGud / GitLab.com / Codeberg / GitHub 키워드 검색,
    RJW 위키 링크, 설치된 애드온 이름 검색. 같은 packageId의 포크는 묶이며 메인 저장소가
    먼저입니다. ▶(또는 더블클릭 / →)로 사본을 봅니다. About.xml이 없는 저장소는 거의 모드가
    아니며 "About.xml 없음"에서만 보입니다.
    "체크한 항목 설치" = Mods에 git clone(LL zip은 내려받음). 이미 설치되어 있으면 건너뛰기,
    교체(이전 폴더는 휴지통으로, 새 버전은 같은 폴더 이름으로 설치되어 로드 순서 유지;
    실패하면 복원), 나란히 설치(폴더 -2) 중에서 선택합니다.

디스크 변경
  프로그램이 스스로 바꾸는 것은 없습니다. "체크한 항목 업데이트", "체크한 항목 설치",
  "삭제"를 누를 때만 파일이 바뀝니다. ModsConfig.xml, 세이브, 게임 파일은 읽기만 합니다.

검색 필터
  미성년자를 성적으로 다루는 프로젝트는 항상 숨겨집니다(내장, 끌 수 없음). 설정에서 숨길
  단어를 추가할 수 있습니다. 검색할 때마다 필터 로그가 기록됩니다.

데이터, 캐시, 로그
  설정, 규칙, 캐시, 로그 위치:
    Windows  프로그램 옆(쓸 수 없으면 %APPDATA%\RJWModManager)
    Linux    ~/.config/RJWModManager
    macOS    ~/Library/Application Support/RJWModManager
  프로그램 옆에 settings.json을 두면 휴대용이 됩니다. 세션 로그는 러시아어입니다.
  문제가 생기면 세션 로그를 보내 주세요.

소스에서 빌드
  .NET 8 SDK: dotnet publish src/App/App.csproj -c Release -r win-x64 --self-contained
  (또는 linux-x64, osx-arm64, osx-x64). build.sh로 네 가지 모두와 압축 파일을 만듭니다.
