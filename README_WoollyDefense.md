# Woolly Defense (가제) — Unity 프로토타입

기획서 4종(컨셉 v0.3 · 전투 v0.2 · 아웃게임 v0.2 · UI v0.2)과 데이터 테이블 v0.4를 기준으로 만든 플레이 가능한 프로토타입입니다.
Unity **6000.6.10f1 (2D URP)**, 세로 360 × 640 dp 기준.

## 실행
- 에디터에서 아무 씬(예: `Assets/Scenes/SampleScene`)이나 열고 **Play** → `GameRoot`가 자동으로 생성되어 로비부터 시작합니다.
- 전용 씬이 필요하면 메뉴 **WoollyDefense › Main 씬 만들기 · 빌드 목록 등록** (`Assets/WoollyDefense/Scenes/Main.unity`).
- Game 뷰 해상도는 세로 비율(예: 1080 × 1920, 9:19.5)을 권장합니다. 긴 화면은 전투 영역이 늘어납니다.
- 저장 데이터: `Application.persistentDataPath/woolly_profile.json` — 메뉴 **WoollyDefense › 저장 데이터 초기화** 로 삭제.
- 런 이어 하기: 하루가 끝나 '다음날'을 기다릴 때마다 `woolly_run.json` 에 저장하고, 런이 끝나면 지웁니다. 앱을 다시 켜면 로비에서 **이어하기 / 포기하기**를 묻습니다 (전투 · 선택지 도중에 꺼졌으면 마지막으로 끝난 날 다음부터). 날마다 난수 시드를 고정해, 같은 날을 다시 해도 판정 · 이벤트가 같습니다.
- 사운드 · 진동: `Resources/Audio/<이름>.wav` 를 이름으로 재생합니다 (임시 합성음 — `python Tools/make_audio.py`, 진짜 소리는 같은 이름으로 바꿔 넣기). 배경음 `Bgm_Lobby · Bgm_Battle · Bgm_Boss`. 설정(배경음 · 효과음 · 진동)은 로비 메뉴와 인게임 일시 정지에 있고 프로필에 저장됩니다. 누를 수 있는 버튼은 딸깍 + 짧은 진동 (비활성 버튼은 없음).
- 로비 햄버거 메뉴에 개발용 치트(골드 · 보석 · 스태미나 · 재료 지급)가 있습니다.

## Android (모바일)
- 빌드 대상은 **Android** 입니다. 이 PC 에서 처음 스크립트를 읽을 때 `Editor/AndroidSetup.cs` 가 한 번 설정을 적용하고 Android 로 전환합니다 (다시 하려면 메뉴 **WoollyDefense › Android › 설정 적용 · Android 로 전환**).
- 설정: 패키지 `com.kindhero.woollydefense` (이미 다른 이름을 정했으면 유지) · 세로 고정 · IL2CPP · ARM64 · 최소 API 26 · 노치(안전 영역) 밖에는 그리지 않음 · 화면 꺼짐 방지 · 백그라운드로 갈 때 저장.
- APK: 메뉴 **WoollyDefense › Android › APK 빌드** → `Builds/Android/WoollyDefense.apk` (디버그 키 서명). 빌드하려면 Unity Hub › 설치 › 6000.6.10f1 › 모듈 추가 › Android Build Support 아래 **OpenJDK** 와 **Android SDK & NDK Tools** 가 있어야 합니다.
- Android 뒤로 가기 버튼 = ESC 처리 (팝업 닫기 · 일시 정지).
- 아래 QA 도구의 실행 파일은 PC(Windows) 빌드용입니다 (`WoollyEditorTools.BuildWindows`).

## 데이터 테이블 → 게임
기획 테이블을 고치면 아래 한 줄로 다시 뽑습니다 (Excel에서 한 번 저장해 수식 캐시를 갱신한 뒤).

```
python Tools/xlsx2json.py "D:\기획서\WoollyDefense_DataTable"
```

- 출력: `Assets/WoollyDefense/Resources/Data/*.json` (시트별) + `Scripts/Data/TableRows.g.cs` (행 클래스 자동 생성)
- 테이블 규칙(1행 Key · 2행 타입 · 5행부터 데이터, `none` 컬럼 · `__` 시트 제외)은 `00_테이블구조_가이드.xlsx` 그대로입니다.
- 텍스트 테이블이 아직 없어서, 작업자용 컬럼(검색용 이름 · `__로그문구` · `__카드설명` 등)의 한국어 원문을 `Localization.json` 으로 함께 뽑아 NameKey / DescKey / LogTextKey 자리에 씁니다.
- 아트(임시): `python Tools/make_art.py` — 유닛 시안 14종 정리, 나눔스퀘어라운드(OFL) 복사, 전투 배경 3종 · 아이콘 · 투사체 이펙트 생성.

## 선택지 트리 (데이터 테이블 v0.5)
선택지는 **계열(Family) 안에서 단계(Tier)를 밟아** 올라갑니다. 선행 카드를 고른 적이 있어야 후속 카드가 나옵니다.

```
[0 시작점] 검사 양 합류 · 출정 ─▶ [1 기본] 검기 발사 ─┬▶ [2 강화] 검기 강화 (교체) ─▶ [3 완성] 검기 난무 (2성 필요, 교체)
                                                    └▶ [2 보조] 검술 수련 (추가)      └▶ [4 조합] 뇌전 검사 (+ 영웅 '휴대용 번개')
```
- 미니언 5계열은 1 → 2 강화 / 2 보조 → 3 완성 → 4 조합, 영웅 기술 10계열은 1 → 2. 전체 표는 `Choice.xlsx` 의 `__선택지_트리` 시트.
- `Choice` 컬럼: `Family` · `Tier` · `RequireChoices`(모두) · `RequireAnyChoices`(하나) · `ExcludeChoices`(갈래, 한쪽에만 적어도 서로 막힘) · `RequireMinStar` · `ReplaceSkills`(고르면 빠지는 기술).
  선행은 '고른 기록' 기준이라 교체로 기술이 사라져도 다음 단계는 계속 열립니다. 생성 스크립트가 선행 단계가 더 낮은지 · 교체 기술이 선행에서 얻은 기술인지 검사합니다.
- `ChoiceGroup`: `PoolKeys` (여러 풀 합침) · `MinTier`~`MaxTier` (일반 1~3, 상위 · 보스 2~4 — 조합은 상위에서만) · `FollowUpSlots` (이어지는 카드 보장 장수).
  선행을 채운 후속 카드는 가중치 × `EventRule.FollowUpWeightMul` (1.5배).
- 빈도: `StageDay.ClearChoiceGroup` — 짝수 날(보스 날 제외) 웨이브가 끝나면 일반 선택지. 양떼 마을 한 판 기준 선택지 약 2.6~3.1회 → 6.6~7.1회 (출정 포함).
- 인게임: 카드에 단계(●●○) · 교체 · 선행 완료 · 다음 단계 표시, 하단 '기술 트리' 버튼에 계열별 고름 / 나올 수 있음 / 잠김(이유), 마지막 미니언을 교체할 때 멈추는 기술 경고.
- 자동 진행(밸런스 시뮬 · QA 봇)은 조합 → 높은 단계 기술 → 소환 → 특수 → 스탯 순으로 고릅니다 (`AutoPlayer.Score`).
- 표 생성: `D:\기획서\WoollyDefense_DataTable\_생성스크립트` (build_tables → build_skill → build_event_choice → LibreOffice로 다시 계산 → build_guide). v0.4 원본은 `_이전버전\v0.4`.

## 광고 · 보석 · 미션 (데이터 테이블 v0.6 — 인앱 없음)
보석은 **광고 · 미션 · 스테이지 보상**으로만 얻고, 보석으로 재화를 사거나 뽑기를 합니다. 원화 상품은 없습니다. 표는 모두 `Shop.xlsx` 에 있습니다.

| 시트 | 내용 |
|---|---|
| `ShopProduct` | 일일 · 스태미나 · **광고 보석** (보석 한 줌 25 × 하루 4회, 보석 주머니 50 × 하루 2회 · 30분 쿨타임). `CostType` 은 Free / AD / Fund, AD 상품은 `AdPlacementKey` |
| `AdPlacement` | 광고 위치 — 보상형 7곳 (부활 · 리롤 · 보상 2배 · 스태미나 · 일반 상자 · 보석 2종)의 하루 제한 · 쿨타임, 배너 `BN_Top` 의 로비 / 인게임 노출 |
| `Mission` | 일일 7 (마지막은 '모두 완료') · 주간 5 (월요일 초기화) · 업적 12. `Counter` 로 세는 값을 고름 |
| `__보석_수입` | 매일 하는 유저 하루 보석 ≈ 430 (일일 120 · 주간 50 · 광고 200 · 반복 클리어 60) → 고급 10회 6.3일, 천장 27.9일 |

- 스테이지 보상: 최초 클리어 보석 300 / 500 / 800, 반복 클리어 15 / 20 / 30, 생존 상자 25 + 5 × 일수 (`Common.xlsx` Reward).
- **광고 코드**: `Meta/Ads.cs` 가 하루 제한 · 쿨타임 · 실패(중간에 닫기) 처리와 미션 `WatchAd` 집계를 맡고, 실제 광고는 `IAdProvider` 가 띄웁니다.
  에디터 · PC 는 `View/SimulatedAds.cs` (가짜 광고 화면 2.5초 → '보상 받기'), QA 봇 · 자동 진행 · 테스트는 바로 보상(`InstantAdProvider`).
- **AdMob** (2026-11-27, Google Mobile Ads Unity 플러그인 `com.google.ads.mobile` 11.7.0 — OpenUPM 레지스트리, Unity EDM 2.1.1 함께):
  - `Scripts/AdMob/AdMobProvider.cs` (어셈블리 `WoollyDefense.AdMob`, 플러그인이 있을 때만 컴파일 · Android/iOS/에디터) — **기기에서만** `Ads.NativeFactory` 로 등록되어 쓰입니다.
    시작하면 광고 동의(UMP) 갱신 → 필요하면 동의 창 → 초기화 (13세 이상 일반: 아동 대상 표시 없음 · 광고 등급 상한 T), 보상형 광고 미리 불러 두기(없으면 `AdLoadTimeoutSec` 8초까지 '불러오는 중'), 화면 위 고정 적응형 배너.
    광고 중에는 게임 소리를 멈춥니다. 유럽 등에서 필요하면 로비 메뉴에 '광고 · 개인정보 설정' 버튼이 생깁니다.
  - ID는 표에서: 앱 ID `Common.xlsx GameRule AdMobAppIdAndroid · AdMobAppIdIos` (에디터를 열 때 · Android/iOS 빌드 직전에 `Editor/AdMobSetup.cs` 가 플러그인 설정 `Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset` 에 넣음, 메뉴 **WoollyDefense › 광고 › AdMob 앱 ID 적용**),
    광고 단위 `Shop.xlsx AdPlacement.AdUnitAndroid · AdUnitIos`. 지금은 전부 Google 공개 샘플 · 테스트 ID 이고 `GameRule AdMobTestMode = 1` 이라 표 값과 관계없이 테스트 광고만 나옵니다.
  - **출시 전**: AdMob 계정에서 앱 · 광고 단위를 만들어 표의 ID 를 바꾸고, 출시 빌드만 `AdMobTestMode = 0`. 개발 중 실제 광고를 누르면 계정이 정지될 수 있습니다.
    Android 빌드에는 Unity Hub 의 Android SDK · NDK · OpenJDK 모듈이 필요하고 (빌드 때 Gradle 이 play-services-ads 25.5.0 · UMP 4.0.0 을 받음), AdMob 최소 API 24 · 목표 API 35 입니다.
- **상단 배너**: 배너 높이 + `GameRule BannerGapDp`(6dp) 만큼 화면 위를 비우고, 로비 UI · 인게임 UI · 전투 카메라가 모두 그 아래로 내려옵니다 (`GameRoot.SafeViewport`).
  SDK 가 없으면 그 자리에 '광고 배너 자리 · 320×50' 을 그립니다. 빈 띠는 배너와 일시 정지 · 배속 버튼이 붙지 않게 하는 용도 (AdMob 실수 클릭 정책).
- **미션 UI**: 모험 탭 왼쪽 위 '미션' 버튼 (받을 수 있으면 빨간 점, 모험 탭에도 점). 일일 · 주간 · 업적 탭, 모두 받기.
  세는 곳: 로비 입장(출석) · 스테이지 시작 · 런 정산(생존 일수 · 처치 · 클리어 · 선택지 · 3단계 · 조합) · 뽑기 · 성장(레벨업 · 훈련 · 각성 · 장비 강화 · 미니언 · 특성) · 광고.
- 인앱이 없으므로 '광고 제거' 상품도 없습니다 — 배너는 항상 보입니다 (`AdPlacement BN_Top` 의 `ShowInBattle` 을 끄면 전투 중에는 숨김).

## 전투 맵 (2D 타일맵)
스테이지 맵은 `Assets/WoollyDefense/Resources/Map/<Key>.prefab` (BattleMap 테이블 `BgPrefab` 경로) — Grid(칸 1.25m) 아래 Tilemap 레이어 5장입니다.
늑대는 굴(스폰)에서 나와 **길을 따라** 걷고, 바리케이드 앞에서 길을 거슬러 3마리씩 줄을 섭니다. 미니언은 길 옆 **배치 칸**에 섭니다.

| 레이어 | 칠하는 것 | 게임에서 |
|---|---|---|
| `Ground` | 바닥 (`Ground` 타일 — 체크무늬 자동) | 그림만 |
| `Path` | 늑대가 걷는 길 (`Path` 타일) | 스폰 → 영웅까지 **한 줄로 이어져야 함** (갈림길 · 고리 · 끊김 불가, 길 칸끼리는 앞뒤 칸 말고 붙으면 안 됨) |
| `Slots` | 미니언 배치 칸 (`Slot` 타일) | 영웅에 가까운 칸부터 채움. 스테이지 `SlotCount` 를 넘는 칸은 전투에서 숨김 |
| `Deco` | 나무 · 바위 · 꽃 · 굴 · 광장 · 울타리 | 그림만 (유닛보다 아래에 그려짐) |
| `Markers` | `Mark_Spawn` · `Mark_Barricade` · `Mark_Hero` (길 위) | 길 시작 · 바리케이드 자리 · 길 끝. 게임에서는 숨김 |

- **고치기**: 프리팹을 열고 **Window › 2D › Tile Palette** 에서 테마 팔레트(`Art/Tiles/Palettes/Meadow · FrostHill · ShadowForest`)로 칠한 뒤 메뉴 **WoollyDefense › 맵 › 맵 검사** — 길 길이 · 칸 수 · 오류를 알려 줍니다.
- 맵 프리팹이 있으면 BattleMap 테이블의 `SpawnPos · BarricadePos · HeroPos · SlotPositions` 대신 타일맵을 씁니다 (프리팹이 없을 때만 테이블 좌표로 곧은 길).
- 영웅 칸 가운데가 월드 (0, 0) — 카메라 기준이므로 `Mark_Hero` 는 화면 아래 가운데 칸에 둡니다.
- 타일 아트(임시): `python Tools/make_tiles.py` → 메뉴 **WoollyDefense › 맵 › 타일 에셋 · 팔레트 갱신**.
- 기본 맵 3종 뼈대: `python Tools/make_maps.py` (배치 글자판) → 메뉴 **WoollyDefense › 맵 › 기본 맵 프리팹 만들기 (덮어쓰기)** — 직접 칠한 내용이 사라지니 처음 한 번만.
- 밸런스 주의: 길이 길수록 늑대가 사거리 밖에 머무는 시간이 늘어 **시간 초과가 늘어납니다** (스폰 → 바리케이드: 양떼 마을 · 서리 언덕 17.5m, 그림자 숲 13.8m — 예전 곧은 길 6m). 웨이브 시간(`WaveRule.Duration`)과 함께 맞춰 주세요.

## 코드 구조 (`Assets/WoollyDefense/Scripts`)
| 폴더 | 내용 |
|---|---|
| `Data/` | `GameDB`(테이블 로드 · 키 사전 · GameRule 접근), 자동 생성 행 클래스, 스탯 enum |
| `Core/` | `StatSheet`(Add / Rate 합산), 시드 난수 |
| `Battle/` | **전투 시뮬레이션** — Unity 오브젝트에 의존하지 않는 순수 로직. 늑대 위치 = 길 위 거리 + 옆 간격. 시간 제한 웨이브, 3줄 대열(길을 거슬러 늘어섬), 바리케이드(이월 · 추가 설치 · 수리 · 가시), 투사체 16종(유도 · 직선 · 포물선 · 위치 생성 · 즉시, 관통 · 범위), 고정 감소 방어(최소 1), 치명타, 보스 행동 정지 점감(100 → 50 → 25% → 4초 면역), 밀어내기(보스 면역), 버프 9종, PassiveSkill 발동 조건 14종 × 대상 12종 |
| `Run/` | 하루 진행 — 다음날 → 판정(행운 · 연속 실패 방지 · 네잎클로버) → 이벤트 → 선택지 / 상인 / 소환 → 웨이브 → 정산, 미니언 칸 자동 배치 · 머지 · 칸 초과(교체 / 판매), 보스 보상 선택지, 광고 부활, 로그 |
| `Map/` | `MapBaker`(맵 프리팹 타일맵 → 길 · 칸 · 마커), `CheckerTile`(체크무늬 바닥 · 길 타일) |
| `Meta/` | 아웃게임 — 재화 · 스태미나 · 계정 레벨 · 영웅 레벨 / 각성 / 훈련 · 장비(강화 · 머지 · 일괄 머지) · 미니언 레벨 · 특성 · 뽑기(천장 · 10회 보정 · 미니언 카드) · 상점 · 스테이지 정산 · 저장 |
| `View/` | `GameRoot`(부트 · 화면 전환), `BattleView`(전투 스프라이트 · 이펙트), `SpriteLib`, `AutoPilot`(검증용 자동 진행) |
| `UI/` | 코드로 만드는 uGUI — `UIKit`, 인게임(HUD · 스탯 바 · 로그 · 하단 버튼 · 판정 · 선택지 · 칸 초과 · 결과 등), 로비(모험 · 스테이지 · 영웅 · 장비 · 미니언 · 특성 · 상점 · 뽑기) |

## 테스트
`Assets/WoollyDefense/Tests/EditMode` — Test Runner(EditMode)에서 실행.
테이블 참조 무결성, 맵 프리팹 3종이 길 · 칸을 제대로 읽히는지와 늑대가 길을 벗어나지 않고 바리케이드 · 영웅 앞에 줄 서는지, 전투 안에서 발동하는 스킬 전부(런 기술 · 장비 · 정예 · 보스 패턴)가 실제로 발동하는지, 에디터에서 SampleScene · Main 씬을 Play 했을 때 로비 → 웨이브까지 도는지, 기획서 예시 수치(강타 치명타 204 · 7일차 시간 초과 201 · 최소 피해 1 · 보스 점감 · 밀어내기), 머지 · 칸 초과, 판정 확률(행운 · 연속 실패), 전 스테이지 × 영웅 자동 런, 아웃게임 정산 · 장비 머지 · 뽑기 천장.

## QA 도구
빌드한 실행 파일(또는 에디터 Play)에 인자를 주면 자동으로 플레이하며 화면을 저장합니다.

| 인자 | 하는 일 |
|---|---|
| `-qa -shots <폴더>` | **QA 봇** — 버튼을 그 화면 좌표에서 레이캐스트해 실제로 누르며 로비 전 탭 · 1스테이지 클리어 · 방패 양 해금 · 2스테이지(칸 초과 교체/판매 · 보스 보상 · 일시 정지 → 포기)까지 진행. 가려진 버튼 · 못 찾은 버튼 · 예외 · 검은 전투 화면 · 평균 FPS 30 미만을 `qa_report.txt` 에 기록 |
| `-qa -qascenario late` | 만렙 성장으로 그림자 숲 30일 끝까지 (보스 3종 · 정예 · 무리 소환 · 칸 봉쇄 · 성능) |
| `-qa -qascenario fail` | 시간 초과 · 중간 보스 놓침(큰 피해 + 보상 지급) 흐름 |
| `-qa -qascenario lite` | 로비 + 3일 · 런 이어 하기 확인 — 화면 비율 점검용 (`-screen-width/-height` 와 함께) |
| `-autopilot -shots <폴더>` | 로직 호출로 빠르게 한 판 진행하며 주요 화면 저장 |
| `-apspeed 4` | 자동 진행 배속 |

예) `WoollyDefense.exe -qa -shots D:\QaShots -apspeed 4 -screen-width 540 -screen-height 960 -screen-fullscreen 0`

## 밸런스 시뮬레이션
메뉴 **WoollyDefense › 밸런스 시뮬레이션 (CSV)** — 스테이지 × 영웅 × 성장 단계(신규 · 초반 · 중반 · 후반)마다 자동 런 12판을 돌려
승률 · 평균 생존 일수 · 부활 사용 · 전투력을 `BalanceReport.csv` 로 저장합니다. 성장 단계는 실제 아웃게임 계산(`Outgame.BuildLoadout`)을 그대로 거칩니다.
자동 진행 규칙: 선택지는 조합 → 높은 단계 기술(미니언 먼저) → 소환 → 특수 → 스탯 순, 상인은 양털로 살 수 있는 첫 상품, 부활 1회 사용.

## 기획서 대비 아직 안 된 것 (2026-11-23 점검)
- 외부 연동이 필요: AdMob 실제 앱 · 광고 단위 ID (지금은 Google 테스트 ID), 기기에서 광고 · 동의 창 · 배너 위치(노치) 확인, 우편 · 공지 (서버), 이벤트 · 패스.
- 결제(인앱)는 넣지 않기로 함 (2026-11-27) — 보석은 광고 · 미션 · 스테이지 보상으로만.
- 기획 결정 필요: 늑대 처치 시 양털 지급(컨셉 p.32 · 전투 v0.2 에는 없음), 상인 '최대 체력 · 치명타 피해' 상품(데이터 없음), 컨셉에만 있는 기술 3종(관통 돌진 등).
- 아트 필요: 성급별 미니언 장식, 버프 · 디버프 아이콘 (지금은 색 변화로만 표시).
- 다국어: 텍스트가 한국어 한 열뿐이고 코드에 한국어 문구가 남아 있음.
- 노치 대응은 Android 설정(안전 영역 밖에 그리지 않음)으로만 처리.
- 상단 일차 트랙 · 로그 접기는 UI 기획서와 모양이 다름 (최근 바뀐 그대로 둠).

## 기획서에 없어 임시로 정한 값
- 전투력 산식: 공격력 × 60 + 체력 × 3 + 방어 × 40 + 치명타% × 50 (+ 미니언 보너스)
- 신규 계정 시작 재화: 골드 1,500 · 보석 300 · 스태미나 30
- 각성 '전 스탯 추가'는 단계별 값을 누적(10 → 25 → 45%)해 공격력 · 체력 · 방어에 적용
- 대열은 줄당 3마리, 맨 앞줄만 공격 (늑대 사거리 0.6m 기준)
- 패배 시 보상 = 계정 경험치 + 새로 도달한 생존 상자(로비에서 수령). 양털은 소멸
- 에디터 · PC 의 광고는 가짜 광고 화면 (2.5초) — QA 봇 · 자동 진행은 바로 지급. Android · iOS 기기에서는 AdMob (테스트 광고)
- 미션 · 광고 보석 · 스테이지 보석 수치는 '매일 하는 유저 하루 약 430 보석' 목표로 잡은 제안값 (`Shop.xlsx` `__보석_수입`)
