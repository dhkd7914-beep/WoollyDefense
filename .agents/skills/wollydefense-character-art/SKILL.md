---
name: wollydefense-character-art
description: WoollyDefense(WollyDefense)의 미니언, 챔피언, 일반 늑대·엘리트·보스 원화와 Unity 전투·캠프 모션을 제작·수정·재출력한다. 기존 외형을 재현하거나 같은 화풍으로 신규 유닛과 대기·공격·복귀 자세, 늑대의 네 발 보행을 만들 때 사용한다.
---

# WollyDefense 캐릭터 아트

프로젝트에서 `Assets/WoollyDefense/Resources/Data/UnitData.json`과 `Scripts/View/SpriteLib.cs`를 찾아 유닛 키, 분류, 사용 화면을 확인한다. 프로젝트 루트는 `Assets`와 `Tools`가 함께 있는 폴더다. 명령에 쓰는 `<tool>`은 이 스킬 폴더의 `scripts/character_art.py` 절대 경로다.

## 기존 캐릭터 재현

1. 현재 기본 버전은 원화풍이다. `Tools/CharacterArt/character-art-v1.zip`에 담긴 원화 중 일반 늑대 3종은 `Tools/CharacterArt/WolfMasters`의 확정 원화를 우선한다. `original-pose-pins.txt`의 대기·타격 기준점, `OriginalMotionBake.cs` 및 `WolfStride.cs`의 모션, `original-motion-sha256.json`의 출력 검증값을 함께 사용한다. `export --masters`로 현재 기준의 원화를 꺼낼 수 있다.
2. 현재 프로젝트와 기준본이 일치하는지 먼저 확인한다. 숫자 ID나 전체 키로 특정 유닛을 지정할 수 있다.

    ```text
    python "<tool>" --project "<project>" verify
    python "<tool>" --project "<project>" export --unit 10102 --masters --out "<work>"
    ```

3. 픽셀과 파일이 동일해야 할 때는 `export`를 사용한다. 원화에서 다시 굽는 검증은 Windows의 .NET Framework C# 컴파일러로 실행한다.

    ```text
    python "<tool>" --project "<project>" bake --out "<work>"
    python "<tool>" --project "<project>" verify --out "<work>"
    ```

4. 사용자가 프로젝트 적용을 요청하면 선택한 PNG를 `Assets/WoollyDefense/Resources/Sprites`에 반영하고 같은 범위로 `verify`를 실행한다. 지정한 유닛 외의 변경과 기존 `.meta`를 보존한다. 구버전 도트가 필요할 때만 서브커맨드 앞에 `--revision pixel`을 붙여 별도 폴더에 출력한다.

## 수정 또는 신규 유닛

1. [아트 기준](references/art-direction.md)을 읽고 유사한 역할의 기존 유닛 원화를 `export --masters`로 꺼낸다. [도감](references/roster.png)에서 이웃 유닛과 실루엣을 비교한다.
2. 역할·무기·손 위치·옆모습의 특징·주요 색 3~5개를 정하고 원화를 먼저 제작한다. 아군은 대기·공격·스킬·승리·패배의 다섯 포즈를, 몬스터는 대기·공격·패배의 세 포즈를 그린다. 모든 포즈는 왼쪽을 보며 한 줄의 같은 폭 셀에 각각 투명 배경으로 배치한다.
3. 같은 분류와 체형의 템플릿으로 출력한다. 아래 예시는 보우램의 동작을 쓰는 신규 궁수다. 기존 캐릭터의 원화를 수정할 때는 `--new-key`를 생략한다.

    ```text
    python "<tool>" --project "<project>" bake --template 10102 --master "<archer-master.png>" --new-key 10105_NewArcher --out "<work>"
    ```

4. 신규 원화의 프로젝트 반영 전에 [아트 기준](references/art-direction.md)의 프레임 표로 행 순서, 투명 경계, 발바닥 높이, 1배율 장비 판독성을 확인한다. 신규 원화는 대기·타격 자세별 얼굴, 손잡이, 무기 끝과 지지발 좌표를 조정한다. 활이나 투척 무기는 발사 뒤 시위와 빈손까지 검수한다. 기존 키의 재현에는 원화풍 검증값을 사용한다. 의도적으로 변경한 신규 아트는 그 버전의 원화, 결과 PNG, 검증값을 새 리비전으로 보존한다.
5. 검수 결과에 실제로 확인한 유닛·화면·프레임 수와 사용 환경을 적는다.
