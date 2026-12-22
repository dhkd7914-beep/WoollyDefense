# VfxForge

게임 이펙트를 JSON으로 적어 두고, 엔진에서 굽고, 찍고, 재는 파이프라인이다. 같은 JSON을 Unity와 Unreal 두 엔진이 읽는다.

쓰는 쪽은 주로 AI 실행자(Claude Code, Codex 같은 코딩 에이전트)다. 사람은 글로 주문하고 나온 영상과 그림판을 보고 판정한다. 그래서 모든 명령이 JSON으로 답하고 틀리면 `error`와 고칠 자리 `path`를 돌려준다.

버전 0.8.2. 혼자 쓰던 도구를 그대로 올린 저장소라 [알아 둘 한계](#알아-둘-한계)를 먼저 읽기를 권한다.

## 구성

저장소는 세 덩어리다.

| 덩어리 | 폴더 | 하는 일 | 상태 |
|---|---|---|---|
| Unity 백엔드 | `Editor/`, `Runtime/`, `Shaders/`, `Textures/`, `Tests/` | UPM 패키지 `com.vfxforge.core`. 조립표를 파티클 프리팹으로 굽고, 미리보기 무대에서 찍고, 밝기·면적·박자를 잰다 | 주로 쓰는 쪽. 시험 있음 |
| Unreal 백엔드 | `Unreal~/` | 같은 JSON을 Niagara·Level Sequencer·Movie Render Graph로 옮기는 Python. 공식 Unreal MCP로 에디터와 통신 | 실험. [Unreal~/README.md](Unreal~/README.md) 첫머리에 어디까지 되는지 적혀 있다 |
| 엔진 밖 도구 | `Tools~/` | 재료를 만드는 Python·Blender 스크립트(무늬 텍스처, 연기·불 시뮬레이션, 메시), 효과음 합성 `sfx.py`, 산 에셋 색인 `catalog.py` | 스크립트마다 따로 돈다. [Tools~/README.md](Tools~/README.md) |

이름이 `~`로 끝나는 폴더는 Unity가 가져오지 않는다. 그래서 Unreal 쪽 코드와 Python 도구, 문서, 견본이 패키지 안에 같이 있어도 게임 빌드에는 들어가지 않는다.

그 밖에 `Samples~/`(견본 조립표·대본·IlluGen 그래프), `Documentation~/`(실행자 안내와 지식 문서)가 있다.

## 다루는 파일

| 파일 | 자리(Unity 프로젝트 기준) | 뜻 |
|---|---|---|
| 조립표(recipe) | `Assets/VfxForge/Recipes/*.json` | 이펙트 하나. 겹(layer)을 쌓아 만든다. 겹 종류는 15가지: arc, burst, crystal, decal, decal-strip, flash, light, mesh-fx, ring, screen, shape, shatter, stroke, trail, umbra |
| 모습(look) | `Assets/VfxForge/Looks/*.json` | 색·결·세기. 조립표는 `"color": "core"`처럼 칸 이름만 쓰고, 모습이 실제 색을 정한다. 같은 이펙트를 금빛·먹빛으로 바꿔 끼운다 |
| 묶음(set) | `Assets/VfxForge/Sets/*.json` | 동작 사건(베기, 찌르기, 디딤, 착지 등)마다 어떤 조립표를 띄울지 정한 규칙. 게임이 가져가는 것은 이것이다 |
| 대본(scene) | `Assets/VfxForge/Scenes/*.json` | 배우, 동작, 카메라, 이펙트, 히트스톱을 시간순으로 적은 장면. 영상으로 찍어 확인한다 |
| 프로파일 | `Assets/VfxForge/profile.json` | 프로젝트 설정(폴더, 카메라, 바닥, 색 이름). 없으면 기본값으로 돈다 |

## 설치

### Unity

필요한 것: Unity 6000.3 이상, URP 17.3. 영상을 뽑으려면 PATH에 `ffmpeg`, 효과음까지 넣으려면 Python 3과 numpy·scipy.

1. `Packages/manifest.json`의 `dependencies`에 한 줄을 넣는다.

   ```json
   "com.vfxforge.core": "https://github.com/iamnotarobotmaybe99-cyber/vfxforge.git"
   ```

   저장소를 내려받았다면 `"file:<내려받은 폴더>"`로 적어도 된다.

2. 명령을 보내는 길은 둘이다.
   - 켜 둔 에디터에 보내기: `com.unity.pipeline` 패키지와 `unity` 명령줄 도구가 있으면 `unity command vfx <이름> ...`이 된다. 에이전트가 쓰기에는 이쪽이 빠르다.
   - 에디터를 띄우지 않고 돌리기: `Unity -batchmode -projectPath <프로젝트> -executeMethod VfxForge.Editor.Batch.Run -vfx <이름> ... [--result out.json]`. 되는 명령은 `doctor`, `list`, `layer`, `check`, `try`, `snap`, `measure`, `build`, `build-all`, `shot`, `seq`, `seq-bench`, `compose`, `flow`, `flow-exchange`, `flow-library`뿐이다. 셋은 여기서 이름이 다르다. `build --all`은 `build-all`, `seq --wall`은 `seq --clock wall`, `flow-exchange --water-only`는 `--solo water`로 쓴다. 없는 이름으로 부르면 목록을 보여 준다.

3. **처음 돌리기 전에 프로젝트부터 점검한다.** `doctor`는 필요한 것(에디터 상태, URP, 패키지 셰이더, 프로젝트 파일, ffmpeg, python)을 한 줄씩 확인하고, 준비가 안 된 것에는 고칠 방법을 붙여 준다. `--starter`를 붙이면 첫 실험에 필요한 최소 부품을 먼저 프로젝트에 복사한다: 프로파일(색 칸과 가까운 카메라), 모습 하나와 그 텍스처 넉 장, 원형 14개, 조립표 둘. 이미 있는 파일은 덮어쓰지 않는다.

   ```powershell
   unity command vfx doctor --starter --project-path <프로젝트> --caller plugin --skill unity-pipeline
   ```

   결과가 `ready: true`일 때만 다음으로 간다. `fail`은 굽기나 찍기를 막고, `warn`은 기능 하나를 못 쓴다는 뜻이다(예: ffmpeg가 없으면 영상이 안 나온다).

4. 첫 이펙트 둘을 돌린다. 캐릭터도 산 에셋도 필요 없다. 자세한 것은 [Samples~/Starter](Samples~/Starter/README.md).

   ```powershell
   unity command vfx try --name fx_starter_hit --project-path <프로젝트> --caller plugin --skill unity-pipeline
   unity command vfx try --name fx_starter_arc --look starter --project-path <프로젝트> --caller plugin --skill unity-pipeline
   ```

   둘째는 원형을 이어받은 것이다. 원형은 색·텍스처·밝기를 칸 이름으로 적기 때문에 `--look`이 있어야 한다.

DirectX 12에서 미리보기 촬영이 불안정했던 적이 있어 촬영용 에디터는 `-force-d3d11`로 켜서 써 왔다.

### Unreal

필요한 것: Unreal Engine 5.8 또는 5.9, Python 3.

```powershell
python Unreal~/vfx_ue.py engines
python Unreal~/vfx_ue.py mcp-setup --project <언리얼 프로젝트 폴더> --port 8000
python Unreal~/vfx_ue.py check --file a_slash_arc --event swing
```

조립표 검사(`check`)와 에디터 연결(`mcp-setup`, `mcp-ping`, `mcp-tools`)은 그대로 써도 된다. Niagara로 굽고 Sequencer로 찍는 쪽(`compile`, `bake`, `run-scene`)은 Unity만큼 시험하지 못했다.

## 자주 쓰는 명령

Unity 쪽 명령은 모두 `unity command vfx <이름> --project-path <프로젝트> --caller plugin --skill unity-pipeline` 꼴이다.

| 명령 | 하는 일 |
|---|---|
| `doctor [--starter]` | 돌리기 전 점검: 준비됐는지, 무엇을 고칠지. `--starter`는 첫 실험 부품을 넣어 준다 |
| `try --name <조립표> [--look <모습>]` | 굽고, 찍고, 잰다. 조립표 하나를 볼 때. `--look`은 칸 이름을 풀어 준다 |
| `check --name <조립표>` / `check --set <묶음>` | 규칙 검사. 굽기 전에 틀린 곳을 `path`로 알려 준다 |
| `layer --kind <종류>` | 그 겹이 받는 키와 기본값 |
| `shot --file <대본>[,<대본>…] --video` | 장면을 찍는다. 대본을 여럿 주면 나란히 붙인 비교 그림이 나온다 |
| `approve --file <대본>` | 고른 판을 굳힌다. 대본·조립표가 찍을 때와 같은지 해시로 확인한다 |
| `motion --rig <캐릭터> --clip <FBX>` | 동작에서 사건(베기, 찌르기, 디딤 등)을 뽑는다 |
| `bind --rig --clip --set [--look]` | 동작에 묶음을 입혀 영상과 잰 값을 낸다 |
| `build --name` / `build-all` | 게임이 쓸 프리팹으로 굽는다 |
| `archetypes`, `template --name` | 출발점으로 쓸 원형과 장면 틀 목록 |
| `assets-fix`, `profile`, `prefab-size` | 산 에셋을 URP에 맞추고 길이·크기·색을 재 둔다 |

전체 목록과 키는 [Documentation~/kb/reference.md](Documentation~/kb/reference.md), 일하는 순서는 [Documentation~/guide.md](Documentation~/guide.ko.md)에 있다.

## 게임에 붙이기

- 구운 프리팹 하나를 띄울 때는 `VfxForgePool.Play`를 부른다. 풀에서 꺼내 쓰고 다 사라지면 돌려놓는다.
- 동작에 맞춰 저절로 띄우려면 캐릭터에 `VfxMotionBinder`를 달고 구운 묶음(`<output>/Sets/<묶음>@<모습>.asset`)과 동작 기록을 넣는다. 타격은 `OnHit`, 멈춤·흔들림·소리는 `OnSpawn`으로 받아 게임이 정한다.
- 빌드 전에 폴더째 굽는 것은 `Forge.BuildAll`.

순서와 붙여 보고 안 것은 [Documentation~/kb/game-binding.md](Documentation~/kb/game-binding.md)에 있다.

## IlluGen과 같이 쓰기

JangaFX의 IlluGen(노드로 텍스처·메시를 만드는 도구)을 재료 공급원으로 쓸 수 있다. IlluGen 그래프가 조각 경계, 결, 굴절 맵 같은 것을 내보내면 VfxForge가 Unity로 들여와 재질과 프리팹에 연결한다. **평가판으로도 이 연동을 돌려 볼 수 있다.**

- 그래프 24개가 `Samples~/IlluGen/`에 있다. `*.bindings.json`은 그래프의 어느 출력이 어느 재질 칸으로 가는지 적은 연결 목록이다.
- `Tools~/dev/illugen-study.ps1`(PowerShell 7)이 한 번에 돈다: 그래프 렌더 → 출력 해시 확인 → Unity 반입 → 프리팹 생성 → 같은 대본을 기존 판과 새 판으로 촬영 → 비교 영상. 해시가 같으면 텍스처를 다시 만들지 않는다.

  ```powershell
  $env:VFXFORGE_PROJECT = '<Unity 프로젝트 폴더>'
  $env:VFXFORGE_UNITY = '<Unity.exe 경로>'
  & ./Tools~/dev/illugen-study.ps1 -Set resonance -Control chime-resonate -Variant chime-fracture
  ```

- 준비물: 설치된 IlluGen(평가판 또는 정식), IlluGen MCP 0.1.1(`%LOCALAPPDATA%/VfxForge/illugen-mcp-0.1.1`), ffmpeg, Python. 촬영용 Unity 프로젝트는 닫아 둔다.

평가판에 대해 알아 둘 것(2026-12-18에 JangaFX 사이트에서 확인):

- [평가판 받는 곳](https://jangafx.com/software/illugen/try). 처음 실행한 날부터 기간이 흐른다. 출시 기사들은 14일로 적었고 [사용권 계약](https://jangafx.com/legal/end-user-license-agreement)에는 30일로 적혀 있어 서로 다르니, 받는 시점의 안내를 따른다.
- 사용권 계약은 평가판으로 내보낸 결과물을 **상업적으로 쓰지 못한다**고 적는다. 정식 라이선스를 사면 풀린다. 기간이 끝나면 내보내기가 막힌다.
- 그래서 평가판은 "이 연동이 내 작업에 맞는지" 보는 데 쓰고 게임에 넣을 재료는 정식 라이선스로 다시 내보낸다.
- 이 저장소에는 IlluGen 출력물(PNG·OBJ)이 들어 있지 않다. 그래프 파일만 있고 각자 자기 IlluGen으로 내보내야 한다.

IlluGen이 없어도 패키지의 기본 기능(조립표, 굽기, 촬영, 재기)은 모두 된다. IlluGen이 필요한 것은 아래 "견본" 중 일부뿐이다.

## 알아 둘 한계

**바로 되는 것.** 조립표·모습·묶음·대본을 읽고 굽고 찍고 재는 기반, 15가지 겹, 검사, 승인, 게임용 런타임(`VfxForgePlayer`, `VfxForgePool`, `VfxMotionBinder`). 무늬 텍스처는 `Textures/`에 들어 있고 모두 `Tools~/art/patterns.py`로 직접 그린 것이다.

**재료를 따로 넣어야 되는 것(견본).** `Editor/Preview/`의 `…Build.cs`, `…Stage.cs`와 `Tools/VfxForge/Build …` 메뉴 대부분은 특정 장면 하나를 만들던 코드다. 아래가 프로젝트에 있어야 돈다. 없으면 무엇이 없는지 알려 주고 멈춘다.

- 사람형 캐릭터 FBX: `Assets/RefScene/MH/Hero_FullBody.fbx` 자리에 둔다. 원래 쓰던 것은 MetaHuman에서 내보낸 것이라 재배포할 수 없어 뺐다. 자기 Humanoid 캐릭터를 넣으면 된다.
- IlluGen 출력물: `Assets/VfxForge/Art/IlluGen/<이름>/`. 대본의 `bladeLight`(칼날 빛)도 `edge.json` 그래프의 출력 두 장이 필요하다.
- 산 에셋: `Samples~/Combat`, `Samples~/Briefs`, `Samples~/Flow`, `Samples~/Scenes/t_cast*.json` 등은 `Assets/Bought/…` 경로의 유료 동작·이펙트 팩(Frank 동작 팩 등)을 가리킨다. 팩은 들어 있지 않다. 경로를 자기 에셋으로 바꿔 틀로 쓴다.


**들어 있지 않은 것.** 산 에셋, 남의 그림·영상, IlluGen·EmberGen 출력물, Unreal 시험 프로젝트, 시험 기록과 시험 영상.

## 문서

| 문서 | 내용 |
|---|---|
| [Documentation~/guide.md](Documentation~/guide.ko.md) | 사용 안내: 주문에서 게임에 붙이기까지, 산 에셋과 레퍼런스 다루는 법 |
| [Documentation~/AGENT.md](Documentation~/AGENT.md) | AI 실행자가 먼저 읽는 안내 |
| [Documentation~/kb/reference.md](Documentation~/kb/reference.md) | 명령과 키 전체 |
| [Documentation~/kb/](Documentation~/kb/) | 규칙(`rules.md`), 겪어서 안 것(`lessons.md`), 전투 연출(`combat.md`), 검수 페이지(`review.md`) |

## 라이선스

MIT. 상업적 이용을 포함해 자유롭게 쓰고, 고치고, 다시 배포해도 된다. [LICENSE.md](LICENSE.md)의 고지만 남긴다. 함께 든 견본 텍스처와 메시는 이 패키지의 도구로 만든 것이라 같은 라이선스를 따른다.

의존하는 것: Unity URP, Newtonsoft Json(Unity 패키지), 선택으로 Timeline·Cinemachine·VFX Graph·`com.unity.pipeline`. 바깥 도구는 Blender, ffmpeg, IlluGen(선택)이며 각자의 라이선스를 따른다.
