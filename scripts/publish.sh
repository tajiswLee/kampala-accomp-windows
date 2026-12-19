#!/bin/sh
# 윈도우 앱을 exe 하나로 묶어 dist/kampala-반주앱.exe로 둔다(맥에서 실행).
# IncludeAllContentForSelfExtract 필수: WPF DirectWriteForwarder.dll(C++/CLI)은 exe 안에서 바로 못 읽음(시작 즉시 꺼짐)
# 어셈블리 이름은 Kampala로 두고 exe 파일 이름만 바꿈(묶은 exe는 이름을 바꿔도 동작)
set -e
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf dist/win-x64
dotnet publish src/Accomp.Win -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:PublishReadyToRun=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/win-x64 -nologo -v q
mv dist/win-x64/Kampala.exe "dist/kampala-반주앱.exe"
rmdir dist/win-x64
ls -la "dist/kampala-반주앱.exe"

# 빌드할 때마다 Drive 프로젝트의 windows-app-네이티브exe/에 최신 exe 복사(12/12 사용자 요청)
# Drive 프로젝트 폴더: DRIVE_PROJECT=<폴더>로 정할 수 있고, 없으면 홈의 「내 드라이브…」 아래에서 찾음
DRIVE_PROJECT="${DRIVE_PROJECT:-$(ls -d "$HOME"/내\ 드라이브*/@AI_Works/@261127_악보반주 2>/dev/null | head -1)}"
if [ -n "$DRIVE_PROJECT" ]; then
  DRIVE="$DRIVE_PROJECT/windows-app-네이티브exe"
  mkdir -p "$DRIVE"
  cp "dist/kampala-반주앱.exe" "$DRIVE/"
  ls -la "$DRIVE/kampala-반주앱.exe"
else
  echo "Drive 프로젝트 폴더를 못 찾아 복사 건너뜀(DRIVE_PROJECT=<폴더>로 지정)"
fi
