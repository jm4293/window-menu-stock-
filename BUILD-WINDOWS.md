# 윈도우에서 빌드하기 (.exe 만들기)

이 프로젝트는 **C# / .NET 8 WinForms** 진짜 네이티브 앱이라 **윈도우 PC에서 빌드**합니다.
(맥에서는 WinForms 빌드가 안 됩니다.)

## 1. 준비물

- **.NET 8 SDK** (윈도우): https://dotnet.microsoft.com/download/dotnet/8.0 → "SDK" 설치
  - 설치 확인: `명령 프롬프트(cmd)` 또는 `PowerShell` 에서
    ```
    dotnet --version
    ```
    `8.x.x` 가 나오면 OK.

## 2. 프로젝트를 윈도우로 옮기기

- **방법 A (추천): Git** → `git clone` 후 `cd menu-windows`
- **방법 B: 파일 복사** → `src\`, `StockBar.csproj`, `app.manifest`, `icon.png` 만 있으면 됩니다.
  (`bin\`, `obj\` 폴더는 복사하지 마세요.)

## 3. 바로 실행해 보기 (개발용)

프로젝트 폴더에서:

```
dotnet run
```

→ 빌드 후 **우측 하단 알림 영역(시계 옆)** 에 아이콘이 뜹니다. 좌/우클릭하면 메뉴가 열립니다.

## 4. 배포용 .exe 만들기

### (A) 단일 실행파일 — .NET 설치 불필요 (추천)

받는 사람이 .NET을 안 깔아도 그냥 실행되는 단일 `.exe`:

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

결과물:
```
bin\Release\net8.0-windows\win-x64\publish\StockBar.exe
```
이 `StockBar.exe` 하나만 복사해 더블클릭하면 실행됩니다. (용량 ~70–150MB, .NET 런타임 포함)

> 32bit 가 필요하면 `-r win-x86`, ARM 윈도우면 `-r win-arm64` 로 바꾸세요.

### (B) 용량 작은 버전 — 받는 사람이 .NET 8 런타임 설치 필요

```
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```
→ 수 MB 짜리 `StockBar.exe`. 단, 실행 PC에 **.NET 8 Desktop Runtime** 이 있어야 합니다.

## 5. (선택) 시작할 때 자동 실행

`Win+R` → `shell:startup` → 열린 폴더에 `StockBar.exe` 의 **바로 가기**를 넣으면
로그인 시 자동으로 트레이에 뜹니다.

## 6. (선택) exe 아이콘 넣기

`icon.png` 를 `icon.ico` 로 변환해 프로젝트 폴더에 두면(파일명 `icon.ico`) exe 아이콘으로 들어갑니다.
온라인 변환 사이트나, ImageMagick 이 있으면:
```
magick icon.png -define icon:auto-resize=16,32,48,256 icon.ico
```
`icon.ico` 가 없어도 빌드·실행에는 문제 없습니다.

## 자주 묻는 것

- **"Windows의 PC 보호" 경고가 떠요**: 서명되지 않은 앱이라 그렇습니다.
  `추가 정보` → `실행`. (정식 배포하려면 코드 서명 인증서 필요)
- **트레이 아이콘 글자가 작아요**: 윈도우 트레이는 16~32px 정사각형이라 어쩔 수 없습니다.
  전체 시세는 **아이콘에 마우스를 올리면 툴팁**으로 보입니다. 종목명이 필요 없으면
  메뉴에서 **종목명 표시**를 꺼서 툴팁을 간결하게 할 수 있습니다.
- **시세가 안 떠요**: 메뉴 → **API 키 설정…** 에서 LS증권 APP KEY/SECRET 을 확인하세요.
  메뉴의 **지수/주식 응답 보기(진단)** 로 실제 API 응답을 확인할 수 있습니다.
- **실시간이 안 와요**: 정규장 시간(09:00~15:30)에만 체결이 들어옵니다. 장외 시간엔
  5초 간격 REST 스냅샷만 갱신됩니다.
