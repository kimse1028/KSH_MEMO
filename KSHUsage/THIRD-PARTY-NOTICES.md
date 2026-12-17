# 제3자 고지 (KSH Usage)

KSH Usage 는 아래 오픈 소스 프로젝트의 동작 방식(claude.ai 로그인, 사용량 주소, 응답 읽는 규칙)을 참고해 C# WPF 로 새로 작성한 앱입니다.
원본 코드(Electron/JavaScript)를 그대로 포함하지는 않지만, 원본의 MIT 라이선스 조건에 따라 저작권 고지를 남깁니다.

## claude-usage-widget

- 저장소: https://github.com/SlavomirDurej/claude-usage-widget
- 참고한 버전: 1.7.7
- 라이선스: MIT

```
MIT License

Copyright (c) 2024 Slavomir Durej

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

## 상표

Claude, claude.ai 는 Anthropic 의 상표입니다. KSH Usage 는 Anthropic 과 관계없는 개인 무료 앱이며, Claude 로고를 쓰지 않습니다.
사용량은 claude.ai 웹사이트가 쓰는 내부 주소에서 읽어 오므로, claude.ai 가 바뀌면 잠시 동작하지 않을 수 있습니다.

## 라이브러리

- Microsoft.Web.WebView2 (Microsoft, BSD 3-Clause 형식)
- H.NotifyIcon.Wpf (MIT)
