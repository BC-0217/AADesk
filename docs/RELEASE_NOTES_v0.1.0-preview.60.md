**Guides / 언어별 안내서**

[한국어](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/ko/README.txt) · [English](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/en/README.txt) · [日本語](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/ja/README.txt) · [简体中文](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/zh-CN/README.txt) · [Русский](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/ru/README.txt) · [Français](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/fr/README.txt) · [हिन्दी](https://github.com/BC-0217/AADesk/blob/v0.1.0-preview.60/docs/guide/hi/README.txt)

## AADesk v0.1.0-preview.60 — 설정창 및 탭 개선

Windows에서는 **AADesk.exe**를 받아 실행하세요. 기존 preview.57 서버는 업데이트할 필요가 없습니다.

- 설정창을 좁히거나 글자를 키웠을 때 언어, 화면 모드, 서버 역할, 화질, FPS, 해상도, 모니터, 직접 연결 주소 선택란이 잘리거나 겹치는 문제를 수정했습니다.
- 메인과 설정의 탭 5곳에서 다크모드에 남던 흰 테두리와 밝은 배경을 제거했습니다. 선택한 탭은 둥근 파란 배경으로 표시하며 마우스와 키보드 포커스를 구분합니다. 기존 버튼은 그대로입니다.
- 7개 언어로 된 안내서에서 이번 버전의 다운로드와 체크섬을 바로 열 수 있습니다.

## Windows UI update

Download **AADesk.exe** for Windows (.NET Framework 4.8). The video codec is embedded. No server upgrade is required.

- Eight Settings selectors now reserve their actual height as the font or window size changes. Narrow windows no longer retain the previous content width.
- Five tab strips now draw their full background instead of leaving bright native borders in dark mode. Rounded selection, hover and keyboard focus indicators are shared across the main window and Settings. High contrast uses native tabs.
- Seven translated guides now link directly to this release.

**Verification / 검증:** Off-screen light and dark tab rendering, 32 Korean settings layout checks (10/15 pt, two window sizes) and 86 room/UI checks passed. Physical multi-DPI displays, high contrast and live two-PC sessions were not retested. 실제 다중 배율 모니터·고대비·두 PC 원격 연결은 이번에 재검증하지 않았습니다.

**Preview / 시험판:** Use only with permission. Compare downloads with `SHA256SUMS.txt`. The optional Linux x64 server ZIP is unchanged from preview.57. No live servers were changed.

[Previous changes / 이전 변경 내역](https://github.com/BC-0217/AADesk/releases/tag/v0.1.0-preview.57) · [Compare source](https://github.com/BC-0217/AADesk/compare/v0.1.0-preview.57...v0.1.0-preview.60)
