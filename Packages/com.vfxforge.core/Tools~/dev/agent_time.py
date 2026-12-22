"""대화 기록(jsonl)에서 한 구간의 시간이 어디에 쓰였는지 잰다.

python agent_time.py <기록.jsonl> <시작 UTC> <끝 UTC> [--json]
  예: python agent_time.py session.jsonl 2026-12-09T07:59:12Z 2026-12-09T08:03:49Z

- 도구 시간: tool_use(어시스턴트) → 같은 id의 tool_result(사용자) 사이. 한 메시지에 여럿이면 각자 잰다(겹칠 수 있다).
- 생각·작성 시간: 앞 결과(또는 구간 시작)에서 다음 어시스턴트 메시지까지.
- Bash는 명령으로 나눈다: unity(vfx 명령·스크립트), python, 그 밖.
- C# 수정: Edit·Write의 .cs 파일, 그리고 .cs를 쓰는 Bash(open(..., 'w')·sed -i).
"""
import json, re, sys
from datetime import datetime

TS = re.compile(r'"timestamp":"([0-9T:\-.]+)Z?"')


def when(s):
    return datetime.fromisoformat(s.rstrip("Z").split("+")[0])


def kind(name, inp):
    if name != "Bash":
        return name
    c = inp.get("command", "")
    if "unity.exe" in c or "/Unity/bin/unity" in c:
        return "Bash:unity(" + ("shot" if "vfx shot" in c else "test" if "t.sh" in c else "vfx" if "command vfx" in c else "eval") + ")"
    if "t.sh" in c:
        return "Bash:unity(test)"
    if c.lstrip().startswith("python") or "python -" in c or "python " in c:
        return "Bash:python"
    return "Bash:other"


def cs_edit(name, inp):
    if name in ("Edit", "Write"):
        return str(inp.get("file_path", "")).endswith(".cs")
    if name == "Bash":
        c = inp.get("command", "")
        return ".cs" in c and ("open(p,'w'" in c or "open(p, 'w'" in c or "sed -i" in c)
    return False


def run(path, t0, t1):
    a, b = when(t0), when(t1)
    uses, results, assistant_ts = {}, {}, []
    with open(path, encoding="utf-8") as f:
        for line in f:
            m = TS.search(line)
            if not m:
                continue
            t = when(m.group(1))
            if t < a or t > b:
                continue
            o = json.loads(line)
            msg = o.get("message") or {}
            c = msg.get("content")
            if not isinstance(c, list):
                continue
            if o.get("type") == "assistant":
                assistant_ts.append(t)
                for x in c:
                    if x.get("type") == "tool_use":
                        uses[x["id"]] = (t, x.get("name"), x.get("input") or {})
            elif o.get("type") == "user":
                for x in c:
                    if x.get("type") == "tool_result":
                        results[x.get("tool_use_id")] = t
    by = {}
    cs = 0
    for i, (t, name, inp) in uses.items():
        k = kind(name, inp)
        d = (results[i] - t).total_seconds() if i in results else 0.0
        e = by.setdefault(k, {"calls": 0, "seconds": 0.0})
        e["calls"] += 1
        e["seconds"] += d
        cs += cs_edit(name, inp)
    # 생각·작성: 구간 시작 또는 앞 결과에서 다음 어시스턴트 메시지까지(결과가 없던 사이는 앞 어시스턴트 메시지부터)
    marks = sorted([(t, "r") for t in results.values()] + [(t, "a") for t in assistant_ts])
    think, last = 0.0, a
    for t, k in marks:
        if k == "a":
            think += max(0.0, (t - last).total_seconds())
        last = t
    total = (b - a).total_seconds()
    for e in by.values():
        e["seconds"] = round(e["seconds"], 1)
    return {"from": t0, "to": t1, "total": round(total, 1), "model": round(think, 1),
            "tools": dict(sorted(by.items(), key=lambda kv: -kv[1]["seconds"])), "toolCalls": len(uses), "csEdits": cs}


def main():
    args = [x for x in sys.argv[1:] if not x.startswith("--")]
    if len(args) != 3:
        raise SystemExit(__doc__)
    r = run(*args)
    if "--json" in sys.argv:
        print(json.dumps(r, ensure_ascii=False, indent=1))
        return
    print(f"구간 {r['from']} → {r['to']}: {r['total']}초, 도구 호출 {r['toolCalls']}번, C# 수정 {r['csEdits']}번")
    print(f"  생각·작성 {r['model']}초")
    for k, e in r["tools"].items():
        print(f"  {k:<22} {e['calls']:>3}번 {e['seconds']:>7.1f}초")


if __name__ == "__main__":
    main()
