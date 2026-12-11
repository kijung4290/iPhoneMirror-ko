# iPhoneMirror 한국어 오프라인 보안 강화판 (Windows 설치형)

Windows에서 iPhone/iPad 화면을 저지연 USB 유선 및 무선 AirPlay로 미러링할 수 있는 오픈소스 프로그램의 **한국어 현지화 · 오프라인 보안 강화 빌드**입니다.

---

## 원작 출처 및 라이선스

- **원작 프로젝트**: [RayrenSX/iPhoneMirror](https://github.com/RayrenSX/iPhoneMirror)
- **기반 버전**: `v1.8.3`
- **라이선스**: [GNU General Public License v3.0 (GPL-3.0)](LICENSE)
- **한국어판 제작**: parkjuim · 블로그 [blog.naver.com/parkjuim90](https://blog.naver.com/parkjuim90)

본 저장소는 원작 오픈소스 프로젝트(`https://github.com/RayrenSX/iPhoneMirror`)의 공식 `v1.8.3` 소스코드를 기반으로 GPL-3.0 라이선스 조건에 따라 한국어 현지화 및 보안 강화 수정을 적용한 파생 프로젝트입니다.

---

## 주요 변경 사항 (원작 대비)

### 1. 전체 한국어 현지화 (`ko-KR`)
- 메인 앱(`iPhoneMirror.exe`) 전체 UI 및 다국어 사전(777개 항목, 맑은 고딕) 한국어화
- 원작 코드에 하드코딩되어 있던 중국어 UI(기기 바인더, 유선/무선/블루투스 제어 버튼, AirPlay/블루투스 연결 창, 역방향 제어 상태·오류 안내) 전수 한국어화
- 독립 드라이버 관리자(`iPhoneMirror.Driver.exe`) 전체 UI(148개 항목) 및 내장 드라이버 제거 콘솔 스크립트 한국어화
- 네이티브 코어(`iPhoneMirror.Core.dll`) 반환 진단·오류 메시지 한국어 매핑
- Windows 설치 마법사(`Inno Setup 6`, `Korean.isl`) 및 시작 메뉴 바로가기 한국어 적용
- 앱 정보(About) 창, 하단 상태 줄, 설치 마법사에 원작 GitHub 출처 링크 명시

### 화면 간소화
- 카드·대화상자 그림자를 없애거나 줄이고, 버튼·입력칸·카드 모서리를 작게 다듬어 평평한 화면으로 정리
- 앱 정보 창에 한국어판 제작자(parkjuim)와 블로그 바로가기 추가, 하단 상태 줄에 원작·제작자 표기

### 2. 보안 강화 (외부 불필요 통신 및 제3자 링크 제거)
- **중국 제3자 GitHub 프록시 미러 115개 완전 제거** ([GitHubReleaseClient.cs](src/App/Updater/GitHubReleaseClient.cs))
- **시작 시 자동 업데이트 확인 및 백그라운드 네트워크 접속 영구 비활성화** ([App.xaml.cs](src/App/App.xaml.cs), [UpdateSettingsStore.cs](src/App/Updater/UpdateSettingsStore.cs))
- **드라이버 관리자 내 중국 외부 링크(Aisi `i4.cn`, QQ `im.qq.com`) 제거** 후 원작 GitHub 이슈 안내로 교체 ([FailureHelpWindow.xaml.cs](src/DriverInstaller/Windows/FailureHelpWindow.xaml.cs))

> **참고**: 단순 유선 USB 미러링 및 같은 공유기 내 무선 AirPlay 미러링은 인터넷 연결 없이 로컬로만 동작합니다. PC에서 아이폰을 직접 조작하는 선택 기능(유선/무선 역방향 제어)의 `iUsbBridge`를 켜는 경우에만 Apple 개발자 디스크 이미지(DDI) 관련 외부 접속이 필요하므로, 화면 미러링만 사용할 때는 역방향 제어 기능을 켜지 않고 사용하는 것을 권장합니다.

---

## 설치 방법

1. [Releases](https://github.com/kijung4290/iPhoneMirror-ko/releases)에서 `iPhoneMirror-Setup-v1.8.3-ko-x64.exe`를 다운로드해 실행합니다.
2. 설치 마법사 안내에 따라 설치합니다. (무선 AirPlay 방화벽 규칙 자동 등록이 필요하면 관리자 권한으로 설치하세요.)
3. 실행 시 한국어 Windows 환경에서 자동으로 한국어 인터페이스로 시작됩니다.

---

## 원작 문서
- [English README](README.en.md)
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
- [LICENSE (GPL-3.0)](LICENSE)
