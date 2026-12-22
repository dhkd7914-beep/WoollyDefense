# VfxForge 재료 스크립트

이름이 `~`로 끝나는 폴더라 유니티가 가져오지 않는다(게임에 들어가지 않는다).

## 필요한 것

- Blender 5.2: `C:/Program Files/Blender Foundation/Blender 5.2/blender.exe`
- Python 3.13과 numpy, scipy, PIL(Pillow)
- 결과는 게임 프로젝트 `Assets/VfxForge/Art/`에 둔다. 패키지의 `FxImport`가 이 폴더의 가져오기 설정(선형 색, `_6x6`처럼 끝나면 Clamp 아니면 Repeat, FBX 노멀 가져오기)을 맞춘다.

## 스크립트

| 파일 | 하는 일 | 명령 |
|---|---|---|
| `blender/fx_assets.py` | 검기 메시 4종 FBX(`FX_Slashes.fbx`)와 노이즈 텍스처 4장(검기 결, 침식, 꼬리 결, 충격 고리) | `blender -b --factory-startup --python fx_assets.py -- <출력 폴더>` |
| `blender/smoke.py` | 연기 시뮬레이션과 렌더(장마다 `f####.png`) | `blender -b --factory-startup --python smoke.py -- <출력 폴더>` |
| `ink_brush.py` | 먹 붓 결 텍스처(`T_InkBrush.png`): 털 결·마른 꼬리·짙은 바깥 날. 먹 모습의 `band` 칸 | `python ink_brush.py --out <Assets/VfxForge/Art> [--seed 7]` |
| `atlas.py` | 연기·불 장들을 그림판으로(`--hold 2`면 2코마 홀드, `--cols/--rows` 직사각 격자 지원) | `python atlas.py --frames <장 폴더> --out T_SmokePuff_6x6.png [--grid 6 \| --cols 4 --rows 2] [--hold 2]` |
| `blender/fireflip.py` | 불꽃·폭발·연기를 시뮬레이션해 툰(`CONSTANT`) 또는 리얼 매끈한(`LINEAR`) 램프로 찍는다(`frames/f####.png`, 알파 곧음). 기존 캐시 재렌더 가능 | `blender -b --factory-startup --python fireflip.py -- <출력 폴더> <flame\|burst\|smoke> <장 수> <칸 px> [sim\|render\|both] [CONSTANT\|LINEAR] [캐시 폴더]` |
| `blender/vdbflip.py` | 외부 OpenVDB(JangaFX CC0 등)를 자동 크기 정규화 후 툰(`toon`)·리얼(`linear`) 볼륨으로 골라 찍는다 | `blender -b --factory-startup --python vdbflip.py -- <vdb 폴더> <출력 폴더> [--frames 36] [--px 256] [--style toon\|linear] [--fade-top 0.14]` 뒤 `atlas.py` |
| `blender/fx_meshes.py` | 바위·얼음 가시(`FX_RockSpike`, `FX_RockSpikeCluster`, `FX_IceSpikeCluster`), 바위 파편 섬 6개(`FX_RockShards`), 양면 3D 잎·꽃잎(`FX_Leaves`, `FX_Petals`), 3D 화살(`FX_Arrow`), 각진 운석 바위(`FX_MeteorRock`) FBX 8종 | `blender -b --factory-startup --python fx_meshes.py -- <Art/Made 폴더>` |
| `assets/measure.py` | 오디오(`peakSec`/`loudStartSec`/피크/Attack/Tail/루프), 모션, 프리팹, 이미지 및 메시(`mesh_bounds` FBX/OBJ 바운딩·주축) 측정 | `catalog.py scan` / `python -c "import measure"` |
| `art/patterns.py` | 남의 그림 없이 무늬를 숫자로 그린다: sigil(룬 마법진), swirl(소용돌이 구름), rays(태양 빛살), spear(불창), drop(물방울), ripple(물결 고리), splash(물보라 왕관), ice 3종, flash 5종(`flash_cross` 신성 십자 포함) | `python patterns.py <종류\|all\|ice\|flash> --out <png\|폴더> [--size 1024] [--seed 1]` |
| `art/elements.py` | 원소·유기물 2D 재료 14종: 잎(`T_Leaf`, `T_LeafSpin_4x4`), 꽃잎(`T_Petal`, `T_PetalSpin_4x4`), 깃털(`T_Feather`), 피(`T_BloodSplat`, `T_BloodStreak`, `T_BloodBurst_4x4`), 독·산(`T_PoisonBubble_4x4`, `T_AcidPool`, `T_PoisonGas`), 눈결정(`T_Snowflake`, `T_Snowflake_2x2`), 비벌집 방사형 지각 균열(`T_CrackStar`) | `python art/elements.py <종류\|all> --out <Art/Made 폴더> [--size 1024] [--seed 5]` |
| `art/anime_sheets.py` | 작화풍 8장 하드 셀 손그림풍 시트 4종: 3톤 불꽃(`T_AnimeFlame_4x2`), 2D 히트 파열(`T_AnimeHit_4x2`), 2단 셀 연기(`T_AnimeSmoke_4x2`), 카나다 번개(`T_AnimeBolt_2x4`) | `python art/anime_sheets.py <종류\|all> --out <Art/Made 폴더> [--seed 7]` |
| `sfx.py` | 사건 목록(cues)에서 효과음 WAV | `python sfx.py --cues cues.json --out out.wav [--map map.json]` |
| `dev/t.sh` | 바뀐 C#을 다시 컴파일하고 이름이 맞는 테스트만 돌린다. 컴파일 끝(`completed`)을 1초마다 보고, 실패한 테스트만 자세히 낸다. 한 줄 고친 뒤 ShapeTests 27초 | `bash dev/t.sh <필터> [프로젝트 경로]` |

`vfx bind`와 `vfx seq --video`는 `sfx.py`를 저절로 부른다. 파이썬과 ffmpeg 경로는 `profile.json`의 `"python"`, `"ffmpeg"`(없으면 환경변수 `VFXFORGE_FFMPEG`, 그다음 PATH)에서 찾는다.

### sfx.py 소리 고르기

cue: `{"t": 초, "kind": 사건 종류, "recipe": 레시피, "sound": 소리 이름, "strength": 0~1, "dur": 초}`.
고르는 순서: `sound` → map의 레시피 → map의 사건 종류 → 종류 기본(swing whoosh, thrust thin_whoosh, hit hit, clash clash, plant thud, dash wind, spin heavy_whoosh, land land, charge charge) → 옛 레시피 이름 기본.
소리 이름: whoosh, heavy_whoosh, thin_whoosh, wind, clang, clash, hit, boom, charge, thud, land, poof, tinkle, shimmer, flare.
| `art/comfy_run.py` | 로컬 ComfyUI(127.0.0.1:8188)에 API 워크플로를 보내고 결과 그림을 모은다 | ComfyUI 폴더의 `.venv` 파이썬으로 `comfy_run.py wf.json <출력 폴더>` |
| `art/mk_zimg.py` | Z-Image Turbo 워크플로(1024², 4장, 9단계) JSON을 만든다 | `python mk_zimg.py "<설명문>" <seed> <접두어> wf.json` |
| `art/atlas_tiger.py` | 영상 장(`roarvid/`)에서 16장을 골라 금빛으로 다시 칠한 4×4 그림판. 장 고르기(`pick`)로 넘김 빠르기를 정한다(앞 4칸 = 입 벌림) | `python atlas_tiger.py <출력 png>` |
| `art/fang.py` | 위아래 턱이 맞물리는 이빨 자국 2×2 그림판 | `python fang.py <출력 png>` |
| `art/cutline.py` | 양끝이 뾰족한 가는 칼빛 한 줄(섬광 무리용) | `python cutline.py <출력 png>` |
| `art/blades.py` | 칼날 실루엣 셋(검·창·단검, 256×64, 칼끝이 왼쪽 = 늘인 조각의 앞). burst `align: "velocity"`용 | `python blades.py <출력 폴더>` |

ComfyUI로 그림을 만들면 `AI_생성_목록.md`(게임 프로젝트 뿌리)에 파일·도구·설명문을 적는다. 상업 사용이 되는 모델만 쓴다(Z-Image-Turbo·Wan2.2-TI2V-5B는 Apache-2.0).
| `dev/agent_time.py` | 대화 기록 한 구간의 시간: 도구 종류별 초, 생각·작성 초, C# 수정 수 | `python dev/agent_time.py <기록.jsonl> <시작Z> <끝Z> [--json]` |
| `art/bolts.py` | 번개 줄기 그림판(1x4), 하늘에서 내리치는 긴 번개(1024×128 네 장), 땅 번개(2x2), 방사 균열, 일섬 선(T_LaserLine), 만화 임팩트 집중선(T_ImpactLines) | `python art/bolts.py <Art 폴더> [씨앗]` |
| `art/unpack.py` | 받아 둔 꾸러미의 채널 묶음 그림(Vefects `FB_*_RBC_*`: R 심·B 테·A 모양)을 우리 셰이더 꼴(흰 RGB + 알파)로 푼다. light(번개)·smoke(먼지)·gray(회색 한 장) | `python art/unpack.py <입력> <출력.png> --mode light\|smoke\|gray` |
| `dev/upkg.py` | .unitypackage를 유니티에 통째로 들이지 않고 목록을 보거나 일부만 꺼낸다(.meta 함께, GUID 유지) | `python dev/upkg.py list <꾸러미> [--ext png,wav] [--grep 낱말]` / `extract <꾸러미> <폴더> --grep … [--keep-tree]` |
| `tests/test_sfx.py` | sfx.py가 wav 파일 소리(경로, `a.wav+b.wav` 겹침, 표본율 맞춤)를 트는지 | `python -m unittest discover -s Tools~/tests` |
| `art/rocks.py` | 각진 돌 하나가 한 바퀴 구르는 16장(4x4). burst + flipbook [4,4] + alpha로 튀는 돌조각 | `python art/rocks.py <Art 폴더> [씨앗]` |
| `art/feather_edge.py` | ComfyUI·나노바나나 생성 텍스처 가장자리 알파/밝기 누수 검사 및 원형/사각 페더링(사각 클리핑 방지) | `python art/feather_edge.py <입력.png> <출력.png> [--mode radial\|box] [--check-only]` |

### 자동 카탈로그 기록 (`note_outputs`) & 언리얼 공용 백엔드

- `atlas.py`, `sfx.py`, `ink_brush.py`, `art/*.py`, `blender/fx_assets.py`, `blender/fx_meshes.py`는 저장한 최종 결과물(.png/.wav/.fbx)을 `assets/auto_note.py`(`catalog.try_note`)로 카탈로그 `"made"` 패키지에 자동 기록한다. (`blender/fireflip.py`, `smoke.py`, `vdbflip.py`의 낱장 프레임 시퀀스는 `atlas.py`가 최종 플립북만 적도록 건너뛴다. `VFXFORGE_NO_NOTE=1`이거나 `VFXFORGE_CATALOG_OUT` 없이 시스템 임시 폴더에 쓸 때는 기록을 건너뛴다.)
- Unreal Engine 5.8/5.9 백엔드와 공식 `ModelContextProtocol` 연동은 `../Unreal~/README.md` (`python Unreal~/vfx_ue.py ...`) 참조.
