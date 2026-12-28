# Build / validation
- Windows 11 x64, .NET SDK 8.0.x, WebView2 Runtime. 인터넷이 NuGet restore에 필요할 수 있음.
- build.bat: restore, Release build, console tests, win-x64 self-contained publish. WebView2 Runtime은 별개.
- C# tests: 외부 호출 차단, 원본 해시, 명시적 필드 및 XML escaping, 수식·기타 엔트리 유지.
- 이번 작업: node --check, XML/HTML 구조 및 ZIP 테스트. Windows SDK 없이 C# build/test/실행 불가.
- Windows acceptance checklist:
  1. 환경설정 저장, 실행 재시작, API 키 저장/삭제, 외부 호출 차단 확인.
  2. 모니터/영역/창 캡처 및 미리보기, 취소, 이미지 가리기, 2개 이상 첨부.
  3. Ollama 설치 모델 조회. 확인 불가/클라우드 모델 차단, 로컬 모델 실제 분석.
  4. 원본 해시 유지, 기존 문서 열기, 자리표시자 입력 후 결과 확인, 수식/매크로/레이아웃 검증.
  5. 전역 단축키 충돌·트레이·종료, 작업 이력에 개인정보 미저장.
  6. 네트워크 모니터에서 앱 외부 API 호출이 없는지 확인.

## 0.2.0 확인 추가
- 실제 Windows에서 미니 창 크기/펼침/캡처 메뉴 글자 잘림/DPI/트레이 아이콘 확인.
- 설치된 qwen2.5vl:7b 및 qwen2.5:7b가 목록에 모두 보이는지, 이미지 모델만 선택 가능한지 확인.
- 구버전 API 응답 시 qwen25vl 모델 식별 테스트, 원격 모델 차단 테스트 실행.
- HTML 미리보기는 mock 메시지를 사용한 정적/상호작용 시안이며 실제 WinForms/AI 실행이 아니다.

## 0.3.0
- C# 오프라인 mock HTTP 테스트 추가: 결제 연동/알 수 없음/폐쇄 계정/잘못된 키/모델 미지원/요금제 변경 차단, 정상 무료 경로와 429 미재시도. 실제 Google API 키 없이 테스트 가능.
- Windows에서 gcloud auth login 실행 후 무료 프로젝트를 사용하여 연결 테스트(생성 없음), 실제 공개/비민감 이미지 분석, Ollama 전환을 점검할 것.
- 현재 Linux 환경에 dotnet 없음: C# 컴파일, 오프라인 C# 테스트 및 실제 Gemini 호출은 미검증.

## 0.4.0
- 오프라인 라우팅 테스트: Gemini 성공, 미등록/차단, 전송 거부, 쿼터 실패, 로컬 전용, 취소. ChatGPT/Claude 건너뛰기 순서 및 상태 기록 검증.
- Windows에서 기존 설정 1회 이전, Gemini 키 미등록 상태의 자동 로컬 전환, 설정 모델 미설치 시 로컬 이미지 모델 자동 선택, UI 연계 내역 확인.
- 네트워크 확인: ChatGPT/Claude API 요청 0건, 웹 버튼은 사용자가 누른 경우에만 열림.
- Linux 검사: JS 구문, HTML ID, 프로젝트 XML, ZIP 무결성. .NET SDK 미설치로 C# 빌드/테스트는 실행하지 못함.

## 0.5.0
- 오프라인 테스트 추가: 설정 JSON 복원, 다중 모니터 작업 영역 좌표, 법제처 XML 응답·오류.
- Windows 확인: 불투명도 40~100%, 위치 고정/해제, 접기/펼침 및 모니터 변경, 재시작 설정과 단축키 유지.
- 선택 기능: Node.js 20+와 install-kordoc.bat 실행 후 HWPX 생성/검증/한글 열기; 법제처 OC 등록 후 공개 법령 검색/원문 확인.
- C# 컴파일/Windows 실행 및 CLI/실 API는 이 환경에서 미검증.

## 0.6.0
- 분석 지침 5개 기본값, 기존 단일 지침 이전, 개별 변경 및 JSON 재시작 복원 C# 테스트 추가.
- Windows 확인: 접기·펼치기 시 상단/하단 잘림 없는지, 미리보기 및 긴 결과 내부 스크롤, 분석 모드 선택과 설정 지침 일치 및 재실행 복원.
- Linux에서 JS 구문·HTML·CSS 정적 검사 및 ZIP 무결성 검사. Chromium 실행 파일 및 .NET SDK 부재로 실제 UI 렌더링 및 C# 빌드·테스트 미실행.

## 0.7.0
- 오프라인 설정 JSON 마이그레이션/트레이 시작 옵션 직렬화 테스트 추가.
- Windows: 실행 즉시 창과 작업 표시줄 버튼 없이 아이콘만 표시되는지, 초기화 중 열기 및 단축키 요청, 숨긴 상태의 캡처 성공 및 취소, 창 닫기/트레이 종료, 설정 및 기존 위치 복원 점검.
- Linux에서 JS/HTML/프로젝트 XML·ZIP 정적 검증. .NET SDK와 Windows UI가 없어 C# 빌드 및 실제 트레이/단축키는 미검증.

## 0.8.0
- 5개 분석 방식과 사용자 서식 JSON의 공통 프롬프트 구성 테스트 추가. Gemini 및 Ollama 호출에 동일 프롬프트를 전달하는지 소스 확인.
- Windows에서 기존 설정 유지, 일반 이미지와 합성 소득·재산 예시 표(이전/최신/반영 값 상이, 빈칸, 실제 0)를 로컬 모델로 확인할 것. 실제 행정 자료는 외부 전송 금지.
- Linux 정적 검사 및 ZIP 확인. .NET SDK 부재로 C# 컴파일/테스트 및 실제 AI 판독은 미확인.

## 0.8.1
- 오프라인 릴리스 JSON 버전 비교, 초안/사전 버전 차단, 외부 URL 및 누락 해시 거부, 파일 해시 비교, 설정 이전 테스트 추가.
- .github/workflows/release.yml: main 푸시 시 Windows 빌드·오프라인 테스트·자체 포함 publish·Inno Setup 설치 및 제거 스모크 테스트, SHA-256 생성, 소스 ZIP 및 설치파일 검증 후 승인된 버전 릴리스. 동일 태그 덮어쓰기 금지.
- 실제 PC의 트레이 동작 및 업그레이드/취소 후 재실행은 별도 검증 필요. 로컬 Linux에는 .NET SDK 없음.
