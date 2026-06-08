# StockBar (Windows 네이티브)

맥 메뉴바 앱([../menu](../menu), Swift)을 **윈도우 진짜 네이티브**(C# / .NET 8 WinForms)로
포팅한 버전입니다. LS증권 OpenAPI로 한국 지수·종목 시세를 받아 **작업표시줄 트레이**(시계 옆)에
표시합니다.

## 맥 버전과의 차이 (중요)

맥은 상단 **메뉴바에 긴 텍스트**("코스피 2,650.12 ▲0.45% 삼성전자 71,000 ▲1.2%")를 그대로
보여줄 수 있지만, **윈도우 트레이는 작은 정사각형 아이콘 하나**만 들어갑니다. 그래서:

- **트레이 아이콘** = 대표 1~2개 항목의 **화살표 + 등락%**를 색으로 그려서 표시
  (상승=빨강, 하락=파랑 — 한국식)
- **마우스를 올리면 툴팁**으로 전체 시세(종목명·가격·등락%)를 전부 표시
- **좌클릭/우클릭** → 메뉴(시세 목록·새로고침·종목 추가/삭제·토글·설정·진단·종료)

기능(시세 조회, 실시간 웹소켓 체결, 종목 추가/삭제, 지수 토글, 진단, 설정 저장)은 맥 버전과 동일합니다.

## 설정 파일

맥과 동일하게 홈 폴더의 `.stockbar\config.json` 에 저장됩니다.
윈도우 경로: `C:\Users\<사용자>\.stockbar\config.json`

처음 실행 시 API 키가 없으면 **키 입력 창**이 자동으로 뜹니다. LS증권 OpenAPI 의
APP KEY / APP SECRET 을 입력하면 바로 시세가 나옵니다.

## 빌드 / 실행

→ [BUILD-WINDOWS.md](BUILD-WINDOWS.md) 참고. (윈도우 PC + .NET 8 SDK 필요)

빠른 실행:

```
dotnet run
```

배포용 단일 .exe:

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## 파일 구성

| 파일 | 역할 |
|------|------|
| [src/Program.cs](src/Program.cs) | 진입점(중복 실행 방지 + 트레이 앱 시작) |
| [src/TrayApp.cs](src/TrayApp.cs) | 본체: 트레이 아이콘·메뉴·갱신 루프 (맥 `AppDelegate` 대응) |
| [src/LSClient.cs](src/LSClient.cs) | LS OpenAPI REST(토큰·t1102·t1511·t8436) |
| [src/LSWebSocket.cs](src/LSWebSocket.cs) | 실시간 체결 웹소켓 |
| [src/Config.cs](src/Config.cs) | `~/.stockbar/config.json` 읽기/쓰기 |
| [src/Quote.cs](src/Quote.cs) | 시세 모델 + 한국식 색/화살표 규칙 |
| [src/TrayIconRenderer.cs](src/TrayIconRenderer.cs) | 등락%를 트레이 아이콘 이미지로 그림 |
| [src/Dialogs.cs](src/Dialogs.cs) | 입력/설정/진단 대화상자 |
| [src/Json.cs](src/Json.cs) | LS 응답(문자열/숫자 혼재) 유연 파싱 |
