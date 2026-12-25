# 제3자 고지 (KSH Mahjong)

## 패 그림

- riichi-mahjong-tiles (FluffyStuff): https://github.com/FluffyStuff/riichi-mahjong-tiles
- 라이선스: CC0 1.0 (퍼블릭 도메인). 표시할 의무는 없지만 고마워서 적음
- `tools/make_tiles.py` 로 무늬만 뽑아 `KSHMahjong/KSHMahjong/Assets/Tiles/` 에 넣음. 패 몸통(모서리, 그림자, 다크 모드)은 앱이 직접 그림

## 고수의 판단 (v3.12)

- c3 (lynkas): https://github.com/lynkas/c3 , 학습된 모델 `model-c3-best.pth` (v1.0)
- 앱에 든 `KSHMahjong.Core/Match/mind.bin` 은 이 모델에서 첫 층을 빼고 나머지를 가져와, 이 앱의 입력에 맞는 앞부분을 새로 붙여 더 가르친 것. 8비트로 줄여 담음
- c3 의 입력 만들기는 Mortal(AGPL-3.0)의 것인데, 그 코드와 모델은 앱에도 저장소에도 들어 있지 않음. 앱은 자기 입력(`Sight.cs`)을 새로 만들어 씀
- 라이선스: MIT

```
MIT License

Copyright (c) 2026

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 화면 읽기 학습에 쓴 것 (v3.8)

작혼 화면에서 패와 숫자를 알아보는 작은 신경망(`KSHMahjong.Core/Screen/*.bin`)은 아래 그림과 글꼴로 만든 표본으로만 학습함.
그림과 글꼴 파일은 앱에 들어 있지 않고, 작혼의 그림이나 화면 캡처는 학습에 쓰지 않음.

- riichi-mahjong-tiles (FluffyStuff, CC0 1.0)
- mj-tiles (MIT, Copyright (c) 2026 Kenta Kobayashi): https://github.com/ModernMahjongSociety/mj-tiles
- riichi-ui-css (MIT, Copyright (c) 2022 EmeraldCoder): https://github.com/EmeraldCoder/riichi-ui
- 글꼴 (SIL Open Font License 1.1): Noto Sans/Serif CJK·JP·KR·TC, M PLUS 1p, Klee One, LXGW WenKai TC, Yuji Boku/Mai/Syuku, Potta One, Ma Shan Zheng, Zhi Mang Xing, Liu Jian Mao Cao, Kaisei Tokumin, Hina Mincho, Shippori Mincho, Zen Antique, Zen Old Mincho, Nanum Gothic, Oswald, Roboto. DejaVu Sans (Bitstream Vera 라이선스)

## 라이브러리

- Avalonia (MIT): https://github.com/AvaloniaUI/Avalonia
- SkiaSharp / Skia (MIT / BSD 3-Clause), HarfBuzzSharp / HarfBuzz (MIT)
- .NET (MIT)

## 상표

작혼(Mahjong Soul)은 Yostar / Cat Food Studio 의 게임입니다. KSH Mahjong 은 이 회사들과 관계없는 개인 무료 훈련 앱이며,
게임에 접속하지 않고, 게임의 그림과 로고도 쓰지 않습니다. v3.8 의 [작혼 같이 보기] 는 PC 에 떠 있는 창의 그림만 찍어서 읽습니다.
