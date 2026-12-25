# kampala-반주앱 윈도우 네이티브판 — 코드 저장소

윈도우용 반주 앱을 C#·.NET으로 새로 만든다(12/12 사용자 결정). 기존 자바(Kotlin·Compose) 윈도우판 `../261202_윈도우용반주앱`은 고치지 않고 그대로 둔다.
목표: **윈도우 네이티브, exe 파일 하나에 모든 것**(실행 환경·기본 음원 포함), **디자인과 기능은 맥 앱과 같게**(맥 저장소 `../261128_맥용악보반주`, 12/12 새 화면 A안).
맥·안드로이드 코드는 고치지 않는다. 곡 파일 형식 기준은 Google Drive 프로젝트 폴더 `@AI_Works/@261127_악보반주/score-to-song/SKILL.md`. 응답·문서는 한국어. 사용자가 요청한 작업만 하고(커밋 포함), 단계마다 사용자 확인 후 다음 단계로 간다.

## 방식(12/12 결정)
- 언어: C# / .NET 11(이 맥에는 `brew install dotnet`로 SDK 11.0.101 설치)
- 화면: WPF(+ Fluent 테마). 맥 화면과 같은 배치: 왼쪽 곡 목록, 가운데 악보, 오른쪽 설정 패널(양쪽 접기), 위쪽 도구 줄, 설정 창, 반주 세기 설명 창, 메뉴·단축키
- 소리: MeltySynth(순수 C# sf2 합성, `third_party/MeltySynth`에 원본을 넣고 한 곳 고침) + NAudio 3(WASAPI 출력). 기존 FluidSynth DLL을 쓰지 않음. 악기별 크기는 측정해 맥 기준값에 맞춤
- 묶기(예정): 자체 포함 단일 파일(PublishSingleFile, win-x64), 기본 음원 GeneralUser GS를 exe 안에
- 시험: 이 맥의 Parallels "Windows 11" 가상 머신에서 실행해 확인(사용자 결정)

## 구조
- `src/Accomp.Core/`: 핵심 로직(플랫폼 무관, net11.0). 맥 `Sources/AccompCore`의 Song·Chord·Arranger·Conductor를 그대로 옮기고, Player.tick의 음 만들기 부분은 안드로이드처럼 `Sequencer`로 뗌
  - `Sounds.cs`(악기 메뉴 5개, 안드로이드와 같은 목록·순서·기본값), `Gains.cs`(메뉴별 크기 dB, tools/Calibrate가 씀, 손으로 고치지 않음), `Scheduler.cs`(안드로이드 Scheduler: 마디 → 샘플 시각 MIDI 사건, 흔들기·멜로디 때 피아노 -12·"없음" 빼기)
- `src/Accomp.Audio/`: 소리(net11.0, 윈도우 출력만 윈도우 전용)
  - `Engine.cs`: 악기마다 MeltySynth 합성기 하나 + 카운트인. 안드로이드 engine.c와 같은 경로: 악기 gain → 원음 72% + 잔향(Wet 0.67) → 피크 리미터 1.0(24ms 복귀) → 카운트인 더함 → 전체 0.8. 사건 큐(Push, 샘플 시각), SendNow(바로), Silence, 악기별 최대값(TakePeaks)
  - `Reverb.cs`: Freeverb(roomsize 0.7, damp 0.4, width 1 = 안드로이드 FluidSynth 설정값). `SoundBank.cs`: sf2 캐시, 기본 음원 GeneralUser GS는 어셈블리에 포함(→ exe 안), 기본 악기 라이브러리 `%APPDATA%\kampala-반주앱\SoundBanks`(맥에서 돌릴 땐 맥 앱 폴더)
  - `Player.cs`: 맥 Player와 같은 동작(재생·정지·마디 누름 이동 예약·길게 누름 시작 지점·구간·엔딩·예약 취소·반복·세기·템포·조옮김·멜로디·멜로디만·멜로디 크기·악기 고르기). 10ms마다 작업 스레드에서 150ms 앞까지 예약, 시각 = 엔진이 렌더한 샘플 수. 상태 바뀌면 Changed(다른 스레드)
  - `WasapiOutput.cs`: NAudio 3 WasapiPlayer, 공유 모드·이벤트·40ms·MMCSS "Pro Audio", 기본 장치 따라가기(Default Device Stream Routing). 샘플레이트 = 처음 기본 장치 믹스 형식
- `src/Accomp.Win/`: 화면(WPF, net11.0-windows, Fluent 테마 ThemeMode=System). 맥 화면과 같은 배치: 메뉴(파일·보기·연주·도움말) · 도구 줄(곡 목록 접기·제목 | 재생·엔딩·구간 반복·예약 취소 | 반주 세기·템포·오른쪽 패널 접기) · 곡 목록 | 구간 줄·악보·상태 줄 | 오른쪽 패널
  - `MainWindow.xaml(.cs)`: 맥 ContentView+AppModel. 재생기 Changed(다른 스레드) → Dispatcher로 Refresh. 단축키는 창 PreviewKeyDown(맥 메뉴 단축키와 같음, 한글 입력 상태도 처리)
  - `ScoreCanvas.cs`: 악보+마디 칸 5가지 모양(맥 ScoreView 색·두께 그대로), 누르기·0.7초 길게 누르기(cues)
  - `Prefs.cs`: 설정 파일 `%APPDATA%\kampala-반주앱\settings.json`(맥 UserDefaults 자리), AppSettings(설정 한 벌), 이름표
  - `SettingsWindow.cs`(Ctrl+,), `DynamicsHelpWindow.cs`
- `third_party/MeltySynth/`: MeltySynth 2.4.1 원본(MIT). zone 없는 악기·프리셋을 오류 대신 무음으로(TimbresOfHeaven.sf2 'Heart Beat' 때문에 파일 전체를 못 읽었음). README.md에 출처·바꾼 곳
- `tools/Calibrate/`: 크기 측정·맞추기(오프라인). `check <곡> <음원폴더> [wav]`, `calibrate <곡> <음원폴더>`(Gains.cs 씀), `dump <곡> <음원폴더> <출력>`(안드로이드 tools/measure용 사건 파일)
- `tools/SoundCheck/`: 실제 재생기로 곡을 틀어 0.5초마다 마디·악기 크기, 끝에 시간 오차·렌더 간격(끊김)을 화면과 exe 옆 `soundcheck-log.txt`에. 윈도우는 WASAPI, `--offline`은 장치 없이 실제 속도 렌더(맥). 곡을 안 주면 exe에 든 「주님의 선하심」
- `tests/Accomp.Core.Tests/`: xUnit. `GoldenTest`(맥이 만든 기준 음 목록과 걸음마다 같은지), `CoreTest`(곡 파일 읽기·저장·시작 지점)
  - `resources/songs`, `resources/golden`: 안드로이드 저장소 `core/src/test/resources`와 같은 파일(diff 없음 확인 12/25). 기준 음 목록은 맥 커밋 `897dcdf`의 코드로 만든 것(SOURCE.txt에는 커밋 전이라 "68ad93b + 커밋 전 변경(12/25)")
  - `UpdateTest`: 12/25에 옮긴 기능(안드로이드 UpdateTest와 같음)

## 명령
- `export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1`
- 시험: `dotnet test` (12/25: 23개 통과, GoldenTest는 12곡 진행 86개)
- 크기 다시 맞추기: `dotnet run --project tools/Calibrate -c Release -- calibrate "tests/Accomp.Core.Tests/resources/songs/주님의 선하심.json" "$HOME/Library/Application Support/AccompMac/SoundBanks"` (약 20초)
- 앱 exe(윈도우): `scripts/publish.sh` → `dist/kampala-반주앱.exe` 하나, Drive 프로젝트 `windows-app-네이티브exe/`에도 복사(약 108MB, 아이콘 = 맥 앱 아이콘에서 여백만 자른 `src/Accomp.Win/Assets/AppIcon.ico`). 어셈블리 이름은 Kampala, exe 파일 이름만 바꿈. **IncludeAllContentForSelfExtract 필수**: WPF의 DirectWriteForwarder.dll(C++/CLI 혼합 어셈블리)은 메모리에서 못 읽어 BadImageFormatException으로 시작 즉시 꺼짐(12/12 확인). 첫 실행 때 임시 폴더에 풀어 씀
- Parallels에서 실행: `prlctl exec "Windows 11" --current-user cmd /c <bat 경로>`(한글 경로는 chcp 65001 bat으로). 곡 파일 경로를 인자로 주면 그 곡을 열고 그 폴더가 곡 폴더가 됨. 앱을 띄운 `prlctl exec`는 앱이 꺼질 때까지 끝나지 않으므로 뒤에서 돌림. 화면은 `prlctl capture "Windows 11" --file <png>`
- Parallels에서 키·마우스 시험(12/25): 동작마다 PowerShell을 새로 띄우면 그 창이 앱을 가리거나 초점을 가져가 입력이 빠짐 → 최소화한 PowerShell 하나를 띄워 두고 공유 폴더의 명령 파일을 읽어 `keybd_event`·`mouse_event`를 보내게 함. 시험 전에 `settings.json`을 따로 두었다가 되돌리고, 곡은 임시 폴더 사본으로
- 소리 확인 exe(윈도우): `dotnet publish tools/SoundCheck -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -p:EnableCompressionInSingleFile=true -o dist/soundcheck-win-x64` → `SoundCheck.exe` 하나(약 78MB) + `run-soundcheck.bat`(Parallels에서 맥 음원 폴더 `\\Mac\Home\Library\...\SoundBanks`가 보이면 그것을 씀)

## 같은 동작 보장
- 맥 핵심 로직이 바뀌면: 안드로이드 저장소에서 기준 음 목록을 다시 뽑아(`tools/golden`) `tests/Accomp.Core.Tests/resources/golden`에 복사하고, C#을 고쳐 `dotnet test` 통과 확인

## 소리 측정(N2, 12/12)
- 방식은 안드로이드 tools/measure와 같음: 「주님의 선하심」 풀 반주·멜로디 켬·카운트인 끔, 앞 12.5초, 0.5초마다 악기별 최대값(gain 곱한 원음), 첫 구간 뺀 평균. 기준(맥 앱 기본값 11/28): 피아노 0.31 베이스 0.35 패드 0.09 멜로디 0.23 드럼 0.29
- 결과: 메뉴 44개 모두 맞춘 뒤 기준과 차이 최대 0.05dB. 기본 악기: 피아노 0.309 베이스 0.351 패드 0.090 멜로디 0.231 드럼 0.291, 전체 최대 0.790(리미터 안 걸림)
- 잔향 크기: 안드로이드 엔진(FluidSynth, 맥에서 measure.c로 렌더)과 같은 사건을 렌더해 전체 RMS를 맞춤. 안드로이드 0.1295, 여기 Wet 0.67에서 0.130(Wet 1.0이면 0.158로 크고 리미터에 닿음). 악기별 크기는 안드로이드 렌더와도 같음(0.308/0.347/0.089/0.236/0.283)
- 맥 오프라인 재생기 확인(SoundCheck --offline 12초): 카운트인 4박 3.43초·마디 3.43초(템포 70), 시간 오차 -0.03%, 렌더 간격 최대 34ms
- 윈도우 실제 장치(12/12, Parallels Windows 11 26200, x64 exe를 ARM에서 에뮬레이션, 스피커 48kHz, 맥 음원 폴더 \\Mac\Home\...\SoundBanks 사용): 20초 재생 정상, 악기 크기 맥 오프라인과 같은 흐름, 렌더 간격 최대 27.5ms·한 번 렌더 최대 6.8ms(끊김 의심 없음), 음원 준비 1.1초. 시간 차 +0.35%(엔진 20.500초/실제 20.429초)는 출력 버퍼만큼 엔진이 앞서는 고정 차이(약 70ms)로 시간이 갈수록 벌어지는 것 아님

## 진행 상황
- N1(12/12): 저장소, 핵심 로직 C# 이식, 기준 음 시험 통과. **사용자 확인 전**
- N2(12/12): 소리 엔진·재생기·윈도우 출력, 맥 측정·Parallels 실제 장치 실행 확인(위). **사용자 확인 전**
- N3(12/12, 진행 중): WPF 화면 첫판. Parallels에서 실행 확인: 곡 목록·악보·마디 칸·구간 버튼·오른쪽 패널 표시, 재생·카운트인·지금 마디 파랑·이동 예약 주황·상태 줄 문구·정지·오른쪽 패널 접기. 사용자 확인(12/12 "잘 동작하는 것 같아"), 아이콘·exe 이름 반영. 키보드 단축키·설정 창·악기 바꾸기·칸 모양은 아직 직접 안 눌러 봄
- 새 기본 건반(12/16, 커밋 `7fe5dcd`): 「Salamander 그랜드 (sfz)」를 sfizz 1.2.3 공식 DLL(`third_party/sfizz/`)로 재생. `Voices.cs`의 IVoice로 sf2(MeltySynth)·sfz를 나눔. `app.manifest`의 UTF-8 코드 페이지가 없으면 한글 폴더의 sfz를 못 읽음(윈도우 10 1903 이상). 사용자 청취 확인 전
- 0.2.0(12/25, 커밋 `13317bf`): 맥 `897dcdf`의 연주·예배 기능을 옮김
  - Core: `Fermata.cs`·`TapTempo.cs`·`ScoreLayout.cs`, 코드 종류 확대, 카운트인 박 수, 곡 파일 점검(`Song.Validated`), 값 하나만 저장(`Song.SaveValue`), `Sequencer`·`Scheduler`의 일시 정지·이어서·늦은 필인·조 올리기·밀린 음 뒤로 밀기
  - Audio: `Player`의 Pause·Resume·NextSection·RaiseKey
  - Win: `Setlist.cs`(세트리스트·페달 동작·예배 전 점검·확인 창·화면 꺼짐 방지), 예배 모드(F11), 악보 맞춤 3가지, 페르마타 표시(글꼴에 없을 수 있어 직접 그림), 탭 템포(T), 조 올리기(K), Ctrl+←/→ 세트리스트 앞·뒤 곡, 설정 창의 페달 동작
  - 확인: `dotnet test` 23개. 맥에서 재생기를 실제 속도로 돌려 일시 정지 때 모든 악기 0, 이어서·조 올리기·멜로디 끄기·엔딩 측정. Parallels에서 위 기능을 직접 눌러 확인(다시 켠 뒤 세트리스트·악보 맞춤 유지 포함). **실제 윈도우 PC·블루투스 페달·청취는 확인 전**
- exe는 `scripts/publish.sh`가 Drive `windows-app-네이티브exe/`에 복사함(N4). 다음 단계는 정해진 것 없음

## 주의
- TOH 음원은 개인·비상업 전용, exe에 넣지 않는다
