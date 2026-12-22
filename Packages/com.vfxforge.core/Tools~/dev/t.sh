#!/usr/bin/env bash
# 사용: t.sh <필터> [프로젝트 경로]  — 바뀐 C#을 다시 컴파일하고 그 테스트만 돌린다.
# 컴파일이 끝나면 상태가 completed(바뀐 것 없으면 up_to_date)다. 이것만 기다린다(전에는 up_to_date만 기다려 3~4분을 버렸다).
export MSYS_NO_PATHCONV=1 PYTHONIOENCODING=utf-8
U=${UNITY_CLI:-<home>/AppData/Local/Unity/bin/unity.exe}
P=${2:-<home>/UnityAgentTest/PipelineTest}
C="--project-path $P --caller plugin --skill unity-pipeline"
S=$(date +%s%N); ms(){ echo $(( ($(date +%s%N)-S)/1000000 )); }
timeout 200 $U command script recompile $C >/dev/null 2>&1
for i in $(seq 1 120); do
  s=$(timeout 30 $U command script recompile_status $C 2>&1)
  echo "$s" | grep -q 'status: completed\|status: up_to_date\|status: idle' && break
  sleep 1
done
if echo "$s" | grep -q 'failed: true\|compilationFailed: true'; then echo "컴파일 실패:"; echo "$s" | head -30; exit 1; fi
echo "[컴파일 $(ms)ms]"
O=$(mktemp); timeout 900 $U command test run --mode editor --filter "$1" $C >"$O" 2>&1; R=$?
grep -E 'Failed|Passed' "$O" | grep -v '^VfxForge.*Passed' | head -40
NP=$(grep -c ' Passed ' "$O"); NF=$(grep -c ' Failed ' "$O")
echo "통과 $NP / 실패 $NF  [모두 $(ms)ms]"
if [ "$NF" -gt 0 ]; then grep -A12 ' Failed ' "$O" | head -60; rm -f "$O"; exit 1; fi
# 실패 줄이 없어도 통과로 보지 않는 경우: 명령이 0이 아닌 코드로 끝났거나(124는 시간 초과), 돌아간 테스트가 하나도 없다.
if [ "$R" -ne 0 ]; then echo "테스트 명령이 코드 $R(으)로 끝났다:"; tail -20 "$O"; rm -f "$O"; exit 1; fi
if [ "$NP" -eq 0 ] && [ "${ALLOW_EMPTY:-0}" != "1" ]; then echo "돌아간 테스트가 없다(필터 '$1'). 일부러 그런 것이면 ALLOW_EMPTY=1."; tail -20 "$O"; rm -f "$O"; exit 1; fi
rm -f "$O"; exit 0
