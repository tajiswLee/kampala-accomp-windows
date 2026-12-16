# sfizz 1.2.3 (sfz 재생 엔진, BSD-2)

- 출처: https://github.com/sfztools/sfizz/releases/tag/1.2.3 — 맥 앱과 같은 판
- `win-x64/sfizz.dll`: 공식 `sfizz-1.2.3-win64.zip`(SHA-256 `7431cbe9b7f2e71a9ff4b12fbbe82c766dbf75b1eedecca627e7506cb06a9fcc`)의 `bin/Release/sfizz.dll` 그대로. KERNEL32만 씀(추가 설치 없음)
- `osx-arm64/libsfizz.dylib`: 맥에서 시험·크기 측정(tools/Calibrate, SoundCheck --offline)할 때만. 같은 판 소스를 맥 저장소 `scripts/build_sfizz.sh`의 cmake 옵션에서 `SFIZZ_SHARED`만 ON으로 바꿔 만든 것. 윈도우 exe에는 안 들어감
- `sfizz-LICENSES.txt`: sfizz와 딸린 라이브러리 라이선스. exe에 넣고 정보 창에서 보여 줌
