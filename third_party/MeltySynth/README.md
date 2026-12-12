# MeltySynth (가져온 원본)

- 출처: https://github.com/sinshu/meltysynth 태그 v2.4.1, 커밋 1ad7ba0b9f7324461b08aeca75a220ab1253de56 (MIT, `LICENSE.txt`)
- `src/`는 원본 `MeltySynth/src` 그대로, 아래만 바꿈(주석 "kampala 수정")
  - `Instrument.cs`, `Preset.cs`: zone이 없는 악기·프리셋을 오류로 멈추지 않고 소리 없는 것으로 둠. TimbresOfHeaven.sf2의 'Heart Beat' 악기 때문에 파일 전체를 못 읽었음(FluidSynth는 건너뜀)
