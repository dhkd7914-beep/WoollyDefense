"""Build a portable offline review library without touching Unity or source files.

python -B Tools~/dev/author-library.py artlist.json new-directory
"""
import argparse
from fractions import Fraction
import hashlib
import json
import math
from pathlib import Path
import re
import shutil
import subprocess


def read(p):
    return json.loads(p.read_bytes().decode("utf-8-sig"))


def sha(p):
    with p.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def probe(path):
    data = json.loads(subprocess.check_output([
        "ffprobe", "-v", "error", "-show_streams", "-show_format", "-of", "json", str(path)]))
    v = next(item for item in data["streams"] if item["codec_type"] == "video")
    a = next((item for item in data["streams"] if item["codec_type"] == "audio"), {})
    duration = float(v.get("duration") or data["format"]["duration"])
    if not math.isfinite(duration) or duration <= 0:
        raise ValueError(f"No finite duration for {path}")
    return dict(duration=duration, width=v["width"], height=v["height"],
                fps=round(float(Fraction(v["avg_frame_rate"])), 4),
                codec=v["codec_name"], profile=v.get("profile"), pixelFormat=v["pix_fmt"],
                audio=a.get("codec_name"), bytes=path.stat().st_size, sha256=sha(path))


def ff(*args):
    subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-n", *map(str, args)], check=True)


def inputs(path):
    rows = read(path)
    if not isinstance(rows, list) or not rows:
        raise ValueError("Supply a nonempty artlist array")
    seen = set()
    fields = ("id", "title", "prefab", "note", "adjust", "limitation", "origin", "status")
    for row in rows:
        key = row["id"]
        if (not re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]{0,63}", key) or key.lower() in seen or
                re.fullmatch(r"(?:con|prn|aux|nul|com\d|lpt\d)", key, re.I)):
            raise ValueError(f"Invalid or duplicate id {key}")
        seen.add(key.lower())
        if not isinstance(row.get("keywords", []), list) or type(row["stage"]) is not int:
            raise ValueError(f"Expected an integer stage and keyword list for {key}")
        shot = Path(row["shot"]).resolve(strict=True)
        if not (shot / "shot.mp4").is_file():
            raise FileNotFoundError(shot / "shot.mp4")
        sec = float(row["poster"])
        if not math.isfinite(sec) or sec < 0:
            raise ValueError(f"Invalid poster seconds for {key}")
        item = {k: str(row.get(k) or "").strip() for k in fields}
        item["title"] = item["title"] or key
        item["status"] = item["status"] or "미판정"
        item.update(stage=row["stage"], poster=sec, keywords=[str(s) for s in row.get("keywords", [])])
        yield item, shot


def find_scene(shot, receipt, listdir):
    # Unity stores either an absolute scene path or one relative to the project.
    src = Path(receipt.get("scene") or "")
    candidates = [shot / "scene.json"]
    if src.suffix.lower() == ".json":
        if src.is_absolute():
            candidates.append(src)
        elif ".." not in src.parts:
            candidates += [shot / src, listdir / src]
            candidates += [p / src for p in shot.parents if (p / "Assets").is_dir()]
    for path in candidates:
        if not path.is_file():
            continue
        try:
            raw = path.read_bytes().decode("utf-8-sig")
            parsed = json.loads(raw)
        except (UnicodeError, ValueError):
            continue
        if isinstance(parsed, dict) and any(k in parsed for k in ("actors", "fx", "beats", "cams")):
            expected = receipt.get("sceneHash")
            digest = hashlib.md5(raw.encode(), usedforsecurity=False).hexdigest()[:16]
            return path, ("unverified" if not expected else "match" if expected == digest else "changed")
    return None, "missing"


def package(item, shot, output, listdir):
    dest = output / "works" / item["id"]
    dest.mkdir(parents=True)
    original = dest / "shot.mp4"
    small = dest / "small.mp4"
    still = dest / "poster.jpg"
    shutil.copyfile(shot / "shot.mp4", original)
    item["original"] = src = probe(original)
    item["posterAt"] = min(item["poster"], max(0., src["duration"] - 1.1/max(1, src["fps"])))
    ff("-ss", item["posterAt"], "-i", original, "-frames:v", 1, "-q:v", 2, "-update", 1, still)
    if not still.is_file():
        raise ValueError(f"No poster frame in {original}")
    audio = (["-map", "0:a:0"] if src["audio"] else
             ["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-map", "1:a:0"])
    ff("-i", original, *audio, "-map", "0:v:0", "-vf", "fps=30,scale=480:-2:flags=lanczos,setsar=1",
       "-af", "apad", "-shortest", "-c:v", "libx264", "-preset", "fast", "-crf", 21,
       "-profile:v", "baseline", "-g", 30, "-pix_fmt", "yuv420p", "-c:a", "aac",
       "-b:a", "96k", "-movflags", "+faststart", small)
    item["preview"] = v = probe(small)
    if (v["width"] != 480 or v["fps"] != 30 or v["codec"] != "h264" or "Baseline" not in v["profile"]
            or v["audio"] != "aac" or v["pixelFormat"] != "yuv420p" or abs(v["duration"] - src["duration"]) > .051):
        raise ValueError(f"Invalid preview: {small}")
    buf = small.read_bytes()
    if not 0 < buf.find(b"moov") < buf.find(b"mdat"):
        raise ValueError(f"Fast start unavailable: {small}")
    ff("-i", small, "-f", "null", "-")
    files = item["files"] = {}
    for name in ["receipt.json", "metrics.json", "shot.json", "shot.keys.json", "shot.cues.json"]:
        if (shot / name).is_file():
            shutil.copyfile(shot / name, dest / name)
            files[name] = sha(dest / name)
    receipt = read(dest / "receipt.json") if "receipt.json" in files else {}
    expected = (receipt.get("products") or {}).get("shot.mp4")
    if expected and src["sha256"] != expected:
        raise ValueError(f"Recording differs from receipt: {original}")
    scene, item["sceneState"] = find_scene(shot, receipt, listdir)
    if scene:
        shutil.copyfile(scene, dest / "scene.json")
        files["scene.json"] = sha(dest / "scene.json")
    item["folder"] = dest.relative_to(output).as_posix() + "/"
    item["take"] = shot.parent.name + "/" + shot.name
    print(item["id"], item["status"], item["take"], v["bytes"], flush=True)


def build(source, output):
    rows = list(inputs(source))
    if output.exists():
        raise FileExistsError(f"Choose a new directory: {output}")
    if any(output.resolve().is_relative_to(shot) for _, shot in rows):
        raise ValueError("Keep library output outside all shot folders.")
    output.mkdir(parents=True)
    for item, shot in rows:
        package(item, shot, output, source.parent)
    write_page(output, [item for item, _ in rows])


def write_page(output, items, issues=()):
    data = json.dumps(items, ensure_ascii=False, indent=2, allow_nan=False)
    (output / "library.json").write_text(data + "\n", encoding="utf-8")
    def safe(text):
        return text.replace("<", r"\u003c").replace(">", r"\u003e").replace("&", r"\u0026").replace("_", r"\u005f")
    html = PAGE.replace("__LIBRARY_DATA__", safe(data))
    html = html.replace("__FAILED_DATA__", safe(json.dumps(issues, ensure_ascii=False)))
    (output / "index.html").write_text(html, encoding="utf-8")
    print("Ready:", output / "index.html")


PAGE = r"""<!doctype html>
<html lang="ko">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="dark"><title>VfxForge · 작품 라이브러리</title>
<style>
:root{--ink:#eef3fb;--muted:#a4b5c9;--base:#0a0e15;--panel:#121b29;--line:#2a384a;--mint:#99ebd3;--gold:#f5c170}
*{box-sizing:border-box}
body{margin:0;color:var(--ink);background:radial-gradient(ellipse at 24% 0,#132635,transparent 700px),var(--base);font:15px/1.62 system-ui,'Malgun Gothic',sans-serif;word-break:keep-all;overflow-wrap:anywhere}
main{width:min(1220px,94%);margin:auto;padding-bottom:55px}header,.row,.actions,.tags,.links{display:flex;align-items:center;gap:10px;flex-wrap:wrap}header,.row{justify-content:space-between}
header{padding:23px 0 18px;border-bottom:1px solid var(--line)}
.brand,.label,.clock,.index{font:600 13px/1.5 ui-monospace,Consolas,monospace;letter-spacing:.07em}
.brand{letter-spacing:.14em;display:flex;align-items:center;gap:12px}
.mark{width:21px;height:21px;border:2px solid var(--mint);border-radius:50%;position:relative;transform:rotate(-35deg)}
.mark:after{content:'';position:absolute;height:2px;width:32px;left:-7px;top:8px;background:var(--mint)}
a{color:var(--mint);text-underline-offset:4px}a:hover{text-decoration-thickness:2px}
h1,h2,h3,p{margin:0}h1{font-size:clamp(26px,3.4vw,37px);letter-spacing:-.05em}h2{font-size:22px;letter-spacing:-.025em}h3{font-size:18px;line-height:1.4}
.head{padding:22px 0 16px}.small,footer,.meta{font-size:13px;color:var(--muted)}.index,.label{color:var(--gold)}
button,input,select{font:inherit;letter-spacing:inherit;color:var(--ink);background:#162130;border:1px solid #37465d;border-radius:8px;min-height:42px;padding:8px 13px;max-width:100%;min-width:0}
button,select{cursor:pointer}
button:hover,select:hover{border-color:#86aaad}button[aria-pressed=true]{background:#1c3b3e;border-color:#6eb5a5;color:var(--mint)}
button.primary{font-weight:700;color:#06251e;background:var(--mint);border-color:var(--mint);min-width:92px}
button:disabled{opacity:.55;cursor:default}
:focus-visible{outline:3px solid var(--gold);outline-offset:3px}[hidden]{display:none!important}
#viewer{border-radius:17px;overflow:hidden;background:#101925;border:1px solid var(--line);scroll-margin:12px}
#screen{padding:14px;display:grid;grid-template-columns:minmax(0,1.95fr) minmax(260px,1fr);gap:16px}
#screen.paired{grid-template-columns:repeat(2,minmax(0,1fr))}
#more{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:16px;padding:12px 14px 19px;border-top:1px solid var(--line)}
#incident-list{margin-top:16px;display:grid;gap:14px}
#incidents{margin-top:24px}
#screen.paired video{max-height:46vh}
.screen,.details{min-width:0}.screen{position:relative;display:flex;flex-direction:column;gap:10px}
video,.still img{width:100%;display:block;aspect-ratio:16/9;object-fit:contain;background:#05080e;border-radius:9px}
.choices{display:flex;align-items:center;gap:9px}.choices select{flex:1}
.letter{width:28px;text-align:center;color:var(--mint);font:700 16px monospace}
.details{display:flex;flex-direction:column;gap:10px;padding:10px 7px}
.details h2{line-height:1.35}.details p{color:#d4dce7}
dl{display:grid;grid-template-columns:auto minmax(0,1fr);gap:6px 13px;margin:0;font-size:14px}dt{color:var(--muted)}dd{margin:0}.concern{color:#fac88b}.links{font-size:13px;gap:6px 13px}
.badge{font-weight:650;font-size:12px;color:#b7c8e4;background:#25334a;border-radius:5px;padding:3px 8px}.ok{color:#a7edd0;background:#183b36}.no{color:#ffbea9;background:#452932}
#bar{padding:12px 18px 16px;background:#0b131e;border-top:1px solid var(--line)}
#seek{margin:0;padding:0;accent-color:var(--mint);width:100%;min-height:28px;cursor:pointer}#clock{font-variant-numeric:tabular-nums;color:#cdddF1}
#message{color:#ffc98e}#library{padding-top:32px;scroll-margin:12px}#filters{display:grid;grid-template-columns:minmax(0,1fr) auto auto auto;gap:8px;margin:15px 0}
#grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(min(100%,295px),1fr));gap:16px;margin-top:16px}article{background:var(--panel);border:1px solid var(--line);border-radius:14px;padding:11px;display:flex;flex-direction:column;gap:11px;min-width:0}
article.selected{border-color:#78caba;box-shadow:0 0 0 1px #78caba}article .row,article p,article .tags{padding:0 3px}article p{color:#bdcada;font-size:14px}article .row:last-child{margin-top:auto}
.still{position:relative;background:transparent;text-align:left;padding:0;border:0;width:100%}.still .index{position:absolute;top:9px;left:9px;color:white;background:#060d17df;border-radius:6px;padding:4px 8px}.still .play{position:absolute;bottom:10px;right:10px;border-radius:50%;width:34px;height:34px;background:#0d1423db;color:var(--mint);text-align:center;padding:6px 0 0 2px}
.tag{font-size:12px;min-height:32px;color:#cbdae8;padding:4px 8px;background:transparent;border-color:#344457}.tags{gap:6px}
footer{border-top:1px solid var(--line);padding:20px 0;margin-top:30px}
@media(max-width:820px){#screen{grid-template-columns:1fr}.details{padding:2px 5px}#screen.paired{gap:10px}#filters{grid-template-columns:1fr 1fr auto}#q{grid-column:1/-1}#screen:not(.paired) .screen,#screen:not(.paired) .details{grid-column:1}input,select{font-size:16px}}
@media(max-width:630px){#screen.paired{grid-template-columns:1fr}#screen.paired .details{grid-row:auto}#screen{padding:10px;gap:9px}#screen.paired .screen{gap:4px}#screen.paired .screen video{max-height:26vh}
header{padding:16px 0;gap:7px}h2{font-size:19px}.head{padding:16px 0 12px}button,select,input{padding:7px 10px}.actions{gap:6px}.actions button{font-size:14px}.brand{font-size:12px}#bar{padding:8px 10px 13px}#grid{grid-template-columns:1fr}#clock{font-size:13px}.details{font-size:14px}.details dt,.details dd{font-size:13px}#filters{grid-template-columns:minmax(0,1fr) minmax(0,1fr) auto}#filters button{padding:7px}#filters select{padding:6px;font-size:14px}.links{gap:6px 10px}#more{gap:12px;padding:11px;grid-template-columns:1fr}.actions{column-gap:5px}#bar .actions button{padding:6px}}
@media(max-width:820px){#screen:not(.paired) .details{display:none}#screen:not(.paired)~#more{grid-template-columns:1fr}}
@media(min-width:821px){#screen:not(.paired)~#more{display:none}}
</style></head>
<body><main>
<header><div class="brand"><span class="mark" aria-hidden="true"></span> VFXFORGE</div><div class="links"><a href="#library">작품 찾기 ↓</a><a href="library.json">목록 JSON</a></div></header>
<div class="row head"><h1>이펙트 라이브러리</h1><div class="actions"><span id="summary" class="small"></span><button id="compare" aria-pressed="false">두 작품 비교</button></div></div>
<section id="viewer" aria-label="작품 미리보기">
<div id="screen"></div>
<div id="bar">
<input id="seek" type="range" min="0" max="1" step="0.001" value="0" aria-label="재생 시각">
<div class="row"><div class="actions"><button id="run" class="primary">▶ 재생</button><button id="reset">처음</button>
<button id="rate" aria-pressed="false">0.25배속</button><button id="repeat" aria-pressed="false">반복</button>
<button id="audio" hidden>소리 A</button></div><output class="clock" id="clock"></output></div>
<p id="message" role="status"></p></div><div id="more"></div></section>
<section id="library"><div class="row"><h2>작품 찾기</h2><span id="count" class="small" role="status"></span></div>
<div id="filters"><input type="search" id="q" aria-label="작품 검색" placeholder="이름, 움직임, 소재, 기각 이유 검색"><select id="stage" aria-label="제작 단계"><option value="">전체 단계</option></select>
<select id="status" aria-label="판정"><option value="">전체 판정</option></select><button id="clear">초기화</button></div>
<div id="grid"></div><p id="empty" hidden>조건에 맞는 작품이 없습니다.</p></section>
<section id="incidents" hidden><h2>제작 실패와 파일 변경</h2><div id="incident-list"></div></section>
<footer>판정은 제작 목록에 기록된 값을 표시합니다. 비교 재생은 두 영상의 시작을 맞추고 먼저 끝나는 영상은 마지막 화면을 유지합니다. 시각을 정밀하게 확인할 때는 원본 영상을 사용하세요.</footer>
</main>
<script type="application/json" id="issues">__FAILED_DATA__</script>
<script type="application/json" id="data">__LIBRARY_DATA__</script>
<script>
'use strict';
const $=id=>document.getElementById(id), works=JSON.parse($('data').textContent);
const el=(tag,cls='',txt='')=>{const n=document.createElement(tag);n.className=cls;n.textContent=txt;return n};
const ui=(txt,fn,cls='')=>{const n=el('button',cls,txt);n.onclick=fn;return n};
const link=(label,href)=>{const n=el('a','',label);n.href=href;n.target='_blank';n.rel='noopener';return n};
const opt=(s,val,title)=>{const o=el('option','',title);o.value=val;s.append(o)};
const mark=(n,state)=>n.setAttribute('aria-pressed',String(state));
const sec=v=>v.toFixed(2)+'초';
const fmt=v=>v>=1000000?(v/1000000).toFixed(1)+' MB':Math.ceil(v/1000)+' KB';
const approved=w=>/^(approved|승인|승인작|승인됨|채택|승인 완료)$/i.test(w.status);
const rejected=w=>/^(rejected|reject|기각|반려|탈락|미채택|폐기|기각작)$/i.test(w.status);
const badge=w=>el('span','badge '+(approved(w)?'ok':rejected(w)?'no':''),w.status);
let ids=[0,Math.min(1,works.length-1)], dual=false, voices=0, movies=[], speed=1, loop=false, time=0, total=0, playing=false, epoch=0, raf=0;
function progress(t){
  time=Math.max(0,Math.min(t,total));
  $('seek').value=time;
  $('seek').setAttribute('aria-valuetext',sec(time));
  $('clock').textContent=sec(time)+' / '+sec(total);
}
function stop(){
  playing=false;epoch++;cancelAnimationFrame(raf);
  movies.forEach(v=>v.pause());
  $('run').textContent='▶ 재생';
}
function setTime(t){
  progress(t);
  movies.forEach((v,i)=>{v.currentTime=Math.min(time,works[ids[i]].preview.duration-.001)});
}
function sound(){
  movies.forEach((v,i)=>{v.muted=i!==voices});
  $('audio').textContent='소리 '+(voices?'B':'A');
  $('audio').setAttribute('aria-label','현재 '+(voices?'B':'A')+' 소리 재생 중. 다른 작품으로 전환');
}
function tick(){
  if(!playing)return;
  const lead=movies.reduce((a,b)=>a.duration>=b.duration?a:b);
  if(!lead.ended && lead.readyState>=2){
    progress(lead.currentTime);
    for(const v of movies){
      if(v===lead || v.ended || v.duration<=time)continue;
      if(Math.abs(v.currentTime-time)>.066 && !v.seeking)v.currentTime=time;
    }
  }
  if(lead.ended){stop();progress(total);if(loop){setTime(0);start()}return}
  raf=requestAnimationFrame(tick);
}
async function start(){
  if(playing)return;
  if(time>=total-.01)setTime(0);
  playing=true;$('run').textContent='Ⅱ 정지';$('message').textContent='';
  const ticket=++epoch;
  try{
    await Promise.all(movies.map((v,i)=>{
      v.playbackRate=speed;
      if(time>=works[ids[i]].preview.duration-.002)return;
      return v.play();
    }));
    if(ticket===epoch && playing)tick();
  }catch(e){
    if(ticket===epoch){stop();$('message').textContent='재생할 수 없습니다. 작은 영상 링크로 열어 보세요.'}
  }
}
function toggle(){if(playing)stop();else start()}
function meta(w,letter){
  const pane=el('div','details'), top=el('div','row'), dl=el('dl'), links=el('div','links');
  top.append(el('span','label',(dual?letter+'   /   ':'')+w.stage+'단계'),badge(w));
  pane.append(top,el('h2','',w.title),el('p','',w.note));
  for(const [k,val] of [['조절',w.adjust],['출처',w.origin],[rejected(w)?'기각 이유':'한계',w.limitation]]){
    if(val)dl.append(el('dt','',k),el('dd',val===w.limitation?'concern':'',val));
  }
  pane.append(dl,el('span','meta',w.original.width+' × '+w.original.height+' · '+w.original.fps+'fps · '+sec(w.original.duration)+' · '+w.take));
  links.append(link('원본 '+fmt(w.original.bytes),w.folder+'shot.mp4'),link('작은 영상 '+fmt(w.preview.bytes),w.folder+'small.mp4'));
  const labels={'source.json':'다시 편집할 설정','build.json':'제작 이력','contact.json':'타격 시각','receipt.json':'촬영 기록','metrics.json':'검수','shot.json':'음향','scene.json':w.sceneState==='match'?'촬영 대본':w.sceneState==='changed'?'변경된 대본':'대본 사본'};
  for(const [k,label] of Object.entries(labels))if(w.files[k])links.append(link(label,w.folder+k));
  pane.append(links);
  return pane;
}
function choose(side,next,fromGrid){
  const other=1-side;
  if(next===ids[other])ids[other]=ids[side];
  ids[side]=next;
  if(side===1)dual=true;
  mount();
  if(fromGrid){$('viewer').scrollIntoView({block:'start'});$('run').focus({preventScroll:true})}
  else $('choice'+side).focus({preventScroll:true});
}
function mount(){
  stop();movies=[];voices=0;
  $('viewer').querySelector('#screen').classList.toggle('paired',dual);
  $('screen').replaceChildren();$('more').replaceChildren();$('message').textContent='';
  mark($('compare'),dual);
  $('audio').hidden=!dual;
  const items=ids.slice(0,dual?2:1).map(i=>works[i]);
  total=Math.max(...items.map(w=>w.preview.duration));$('seek').max=total;progress(0);
  items.forEach((w,i)=>{
    const letter=i?'B':'A', select=el('select'), holder=el('div','screen'), row=el('div','choices'), video=el('video');
    select.id='choice'+i;
    select.setAttribute('aria-label',letter+' 작품 선택');
    works.forEach((x,k)=>opt(select,k,x.stage+'단계 · '+x.title));
    select.value=ids[i];select.onchange=()=>choose(i,+select.value,false);
    row.append(el('div','letter',letter),select);
    video.setAttribute('aria-label',w.title);video.playsInline=true;video.preload='metadata';
    video.poster=w.folder+'poster.jpg';video.src=w.folder+'small.mp4';video.onclick=toggle;video.style.cursor='pointer';
    video.onerror=()=>{if(movies.includes(video)){$('message').textContent='영상 파일을 열 수 없습니다. 작품 폴더를 확인하세요.';stop()}};
    movies.push(video);holder.append(row,video);$('screen').append(holder);
    $('more').append(meta(w,letter));
    if(!dual)$('screen').append(meta(w,letter));
  });
  sound();highlight();
}
$('run').onclick=toggle;
$('reset').onclick=()=>{const resume=playing;stop();setTime(0);if(resume)start()};
$('rate').onclick=()=>{speed=speed===1?.25:1;movies.forEach(v=>v.playbackRate=speed);mark($('rate'),speed!==1)};
$('repeat').onclick=()=>{loop=!loop;mark($('repeat'),loop)};
$('audio').onclick=()=>{voices=1-voices;sound()};
$('seek').oninput=()=>{stop();setTime(+$('seek').value)};
$('compare').disabled=works.length<2;
$('compare').onclick=()=>{dual=!dual;mount()};
document.addEventListener('keydown',e=>{
  if(!works.length || e.target!==document.body || e.metaKey || e.altKey || e.ctrlKey)return;
  if(e.code==='Space'){e.preventDefault();toggle()}
  if(e.key==='/'){e.preventDefault();$('q').focus()}
});
const cards=works.map((w,i)=>{
  const card=el('article'),still=ui('',()=>choose(0,i,true),'still'),img=el('img'), title=el('div','row'), tags=el('div','tags'),foot=el('div','row');
  still.setAttribute('aria-label',w.title+' 선택');
  img.src=w.folder+'poster.jpg';img.alt=w.title+' 대표 장면';img.loading='lazy';
  still.append(img,el('span','index',w.stage+'단계  ·  '+sec(w.original.duration)),el('span','play','▶'));
  title.append(el('h3','',w.title),badge(w));
  for(const kw of w.keywords)tags.append(ui(kw,()=>{$('q').value=kw;filter();$('q').focus()},'tag'));
  const second=ui('비교에 추가',()=>choose(1,i,true));
  second.setAttribute('aria-label',w.title+' 비교에 추가');second.disabled=works.length===1;
  foot.append(link('원본 열기',w.folder+'shot.mp4'),second);
  const desc=rejected(w)&&w.limitation?'기각 이유 · '+w.limitation:w.note;
  card.append(still,title,el('p','',desc),tags,foot);
  $('grid').append(card);
  return {card,second,terms:[w.id,w.title,w.note,w.origin,w.status,w.prefab,w.adjust,w.limitation,w.stage+'단계',...w.keywords].join(' ').toLowerCase()};
});
function highlight(){
  cards.forEach(({card,second},i)=>{
    const active=i===ids[0] || dual&&i===ids[1];card.classList.toggle('selected',active);
    second.disabled=works.length===1 || i===ids[0] || dual&&i===ids[1];
    second.textContent=i===ids[0]?'선택 A':dual&&i===ids[1]?'선택 B':'비교에 추가';
  });
}
const faults=JSON.parse($('issues').textContent).map(x=>{
  const card=el('article'), title=el('div','row'), body=el('p','concern',x.why), links=el('div','links');
  title.append(el('strong','',x.title),el('span','badge no',x.status));
  if(x.attempt)links.append(link('실패한 설정',x.attempt));
  if(x.record)links.append(link('실패 기록',x.record));
  card.append(title,body,links);$('incident-list').append(card);
  return {card,stage:x.stage,status:x.status,terms:[x.title,x.status,x.why,x.stage+'단계'].join(' ').toLowerCase()};
});
$('incidents').hidden=!faults.length;
function filter(){
  const parts=$('q').value.trim().toLowerCase().split(/\s+/), stage=$('stage').value,status=$('status').value;
  let matches=0;
  cards.forEach(({card,terms},i)=>{
    const w=works[i];
    card.hidden=(stage!==''&&String(w.stage)!==stage)||(status!==''&&status!==w.status)||!parts.every(t=>terms.includes(t));
    if(!card.hidden)matches++;
  });
  let problems=0;
  faults.forEach(x=>{
    x.card.hidden=(stage!==''&&String(x.stage)!==stage)||(status!==''&&status!==x.status)||!parts.every(t=>x.terms.includes(t));
    if(!x.card.hidden)problems++;
  });
  $('incidents').hidden=problems===0;
  $('count').textContent=matches+' / '+works.length+'편'+(problems?'  ·  확인할 기록 '+problems+'건':'');
  $('empty').hidden=!!(matches+problems);
}
$('summary').textContent=works.length+'편  ·  '+(faults.length?'확인할 기록 '+faults.length+'건':'승인 '+works.filter(approved).length+'  ·  기각 '+works.filter(rejected).length);
[...new Set([...works,...faults].map(w=>w.stage))].sort((a,b)=>a-b).forEach(k=>opt($('stage'),k,k+'단계'));
[...new Set([...works,...faults].map(w=>w.status))].forEach(k=>opt($('status'),k,k));
$('q').oninput=filter;$('stage').onchange=filter;$('status').onchange=filter;
$('clear').onclick=()=>{$('q').value=$('stage').value=$('status').value='';filter();$('q').focus()};
if(works.length){mount()}else{$('viewer').hidden=true;$('compare').hidden=true}filter();
</script></body></html>"""


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("artlist", type=Path)
    parser.add_argument("output", type=Path)
    arg = parser.parse_args()
    build(arg.artlist, arg.output)
