"""Turn revision folders and earlier Flow shots into the existing offline review library.
    python -B Tools~/flow/library.py Logs/VfxForge/flow --out G:/Review/Takes01
    python -B Tools~/flow/library.py root --legacy 2=path --out folder --index-only
Old flat recordings may be reviewed; only intact revision snapshots are eligible for export.
"""
from pathlib import Path
import argparse
import importlib.util
import json
import re
import shutil
from review import read, save, sha

HERE=Path(__file__).resolve().parent
module=importlib.util.spec_from_file_location("author_library",HERE.parent/"dev/author-library.py")
art=importlib.util.module_from_spec(module)
module.loader.exec_module(art)
ID=re.compile(r'[A-Za-z][A-Za-z0-9_-]{0,47}\Z')
def valid(tag):
    return bool(ID.fullmatch(tag)) and not re.fullmatch(r'(aux|con|prn|nul|com\d|lpt\d)',tag,re.I)


def folder_path(directory,name):
    if not re.fullmatch(r'[\w.-]+',name) or name in ('.','..'):raise ValueError(f"Invalid file name {name}")
    path=directory/name
    if not path.resolve().is_relative_to(directory.resolve()):raise ValueError("External path")
    return path


def discover(root,legacy):
    root=root.resolve(strict=True)
    for item in sorted(root.iterdir()):
        if not item.is_dir() or not valid(item.name) or item.resolve().parent!=root:continue
        if legacy:
            if (item/'result.json').is_file() and (item/'shots').is_dir():yield item.name,'',item
            continue
        for rev in sorted(item.iterdir()):
            if not rev.is_dir() or not re.fullmatch(r'[0-9]{3,10}',rev.name) or rev.resolve().parent!=item:continue
            if any((rev/n).exists() for n in ('failure.json','build.json','source.json','attempt.json')):
                yield item.name,rev.name,rev


def receipt(folder,key,rev):
    shot=folder/'shots'/key/'001'
    if not shot.resolve().is_relative_to(folder):raise ValueError("Unexpected path")
    manifest={}
    if rev:
        record=folder/'build.json'
        if sha(record)!=(folder/'build.json.sha256').read_text(encoding="utf-8-sig").strip():
            raise ValueError("제작 기록 해시 불일치")
        manifest=read(record)
        if manifest['id']!=key or manifest['revision']!=rev:raise ValueError('다른 작품의 제작 기록')
        for name in ('source.json','result.json',key+'.json','motion.json','contact.json','shot/shot.mp4','shot/receipt.json'):
            if name not in manifest['files']:raise ValueError("목록에서 빠진 파일 · "+name)
        for name,digest in manifest['files'].items():
            path=folder_path(shot,name[5:]) if name.startswith('shot/') else folder_path(folder,name)
            if sha(path)!=digest:raise ValueError('촬영 뒤 변경됨 · '+name)
    proof=read(shot/'receipt.json')
    if 'shot.mp4' not in proof["products"]:raise ValueError("영상 해시 없음")
    for name,digest in proof["products"].items():
        if sha(folder_path(shot,name))!=digest:raise ValueError("촬영 기록과 다름 · "+name)
    source=read(folder/'source.json')
    contact=read(folder/'contact.json')
    result=read(folder/'result.json')
    if key!=contact["id"] or source["flow"]["id"]!=key:raise ValueError("설정의 작품명 불일치")
    if result['prefab']!=f"Assets/VfxForge/Art/Flow/{key}/{key}.prefab":raise ValueError('예상하지 않은 프리팹')
    return shot,manifest,source,contact,result


def describe(folder,key,rev,stage,spec):
    shot,build,source,contact,result=receipt(folder,key,rev)
    score=source['flow']['score']
    finish=source['flow'].get("surface",{})
    maps=finish.get('maps',['elements/BasinSlope','elements/FlameEddy','elements/SlateGrain'])
    forms=[str(layer.get('profile','Ribbon')) for layer in score.get("layers",[])]
    hand=source['flow'].get('hand','')
    clip=source.get('clips',{}).get(source['flow'].get('syncClip',''),"")
    if type(clip)==str:clip=Path(clip).stem
    caption=source.get('_memo') or spec.get('note') or "칼에서 떨어진 물이 독립적으로 움직인 뒤 검과 다시 합쳐진다."
    if forms and not spec.get('note') and not source.get('_memo'):caption=" · ".join(forms)+" 단면의 물길과 검의 합류 시점을 확인한다."
    ident=key+('_r'+rev if rev else '_s'+str(stage))
    title=spec.get('title',key)+(' / '+rev if rev else '')
    time=float(contact['impact'])
    frame=int(round(time*60))
    poster=spec.get('poster',score["release"]+.66*(score["rejoin"]-score["release"]))
    settings=(f"이탈 {score['release']:g}초 · 합류 {score['rejoin']:g}초 · 타격 {time:.3f}초 · "
              f"거품 {finish.get('foam',1):g} · 찢김 {finish.get('tearing',1):g}")
    origin=f"{clip} · IlluGen "+", ".join(maps)
    kw=[key,*forms,hand,'물','검술',*spec.get('tags',[])]
    return dict(id=ident,stage=stage,title=title,poster=poster,keywords=kw,shot=str(shot),
        note=str(caption),adjust=settings,origin=origin,limitation=spec.get('limit',''),
        status="검토 전" if rev else "과정 기록",prefab=result["prefab"]),dict(id=key,prefab=result["prefab"],
        poster=poster,revision=rev,assets=build.get("assets"),pixels={k[7:]:v for k,v in build.get("external",{}).items()
        if k.startswith('pixels:')},impactFrame=frame,shader={k.split("com.vfxforge.core/",1)[1]:v for k,v in
        build.get("external",{}).items() if k.startswith("code:Packages/com.vfxforge.core/Shaders/Flow")})


def generate(root,out,stages=(),notes=None,index=False,selected=()):
    root=root.resolve(strict=True);out=out.resolve()
    groups=[(7,root,False)]+[(stage,folder.resolve(strict=True),True) for stage,folder in stages]
    if any(out.is_relative_to(path) for _,path,_ in groups):raise ValueError("Keep output outside the revision roots")
    out.mkdir(parents=True,exist_ok=False)
    notes=read(notes) if notes else {}
    issues=[];shots=[];rows={};latest={};seen=set();bad=set()
    for stage,parent,legacy in groups:
        for key,rev,folder in discover(parent,legacy):
            if selected and key not in selected:continue
            tag=key+('_r'+rev if rev else '_s'+str(stage))
            if tag.lower() in seen:raise ValueError("Duplicate "+tag)
            seen.add(tag.lower())
            failed=(folder/'failure.json').is_file()
            try:
                if failed:
                    record=read(folder/'failure.json')
                    if record.get("id")!=key or record.get("revision")!=rev:raise ValueError('실패 기록 이름 불일치')
                    why=str(record.get('error') or record.get('reason',''))
                    location=out/'issues'/tag
                    location.mkdir(parents=True)
                    for k in ('failure.json','attempt.json'):
                        path=folder_path(folder,k)
                        shutil.copyfile(path,location/k)
                    issues.append(dict(title=key+' / '+rev,status="제작 실패",stage=stage,why=why,
                        attempt='issues/'+tag+'/attempt.json',record='issues/'+tag+'/failure.json'))
                    continue
                spec=notes.get(tag,notes.get(key,{}))
                row,export=describe(folder,key,rev,stage,spec)
                shots.append(row);rows[tag]=folder
                if rev and (key not in latest or int(rev)>int(latest[key]['revision'])):latest[key]=export
            except (ValueError,OSError,KeyError,IndexError,TypeError) as exc:
                issues.append(dict(title=tag,status='파일 변경',stage=stage,why=str(exc)))
                if rev:bad.add(key)
    order={k:i for i,k in enumerate(selected)} if selected else {k:i for i,k in enumerate(notes)}
    shots.sort(key=lambda r:(-r["stage"],order.get(r["id"],order.get(Path(r['shot']).parent.name,999)),r["id"]))
    export=[latest[k] for k in (selected or sorted(latest)) if k in latest and k not in bad]
    save(out/'artlist.json',shots)
    save(out/'export-list.json',export)
    save(out/'issues.json',issues)
    if index:return shots,issues,export
    library=[]
    # Input is generated locally and validated a second time by the same packager as prior work.
    if shots:
        for item,shot in art.inputs(out/'artlist.json'):
            folder=rows[item["id"]]
            art.package(item,shot,out,folder)
            dest=out/item["folder"]
            for name in ['source.json','contact.json','build.json','build.json.sha256']:
                if not (folder/name).is_file():continue
                shutil.copyfile(folder/name,dest/name)
                item['files'][name]=sha(dest/name)
            scene=folder/(read(folder/'contact.json')['id']+'.json')
            if scene.is_file():
                if (dest/'scene.json').exists() and sha(dest/'scene.json')!=sha(scene):
                    raise ValueError("촬영 대본의 원본과 사본이 다릅니다.")
                shutil.copyfile(scene,dest/'scene.json')
                item['files']['scene.json']=sha(dest/'scene.json')
            library.append(item)
    art.write_page(out,library,issues)
    return shots,issues,export


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root',type=Path)
    parser.add_argument('--out',required=True,type=Path)
    parser.add_argument('--index-only',action='store_true')
    parser.add_argument('--notes',type=Path)
    parser.add_argument('--ids',nargs='*',default=[])
    parser.add_argument('--legacy',action='append',default=[],metavar="STAGE=OLDER_ROOT")
    args=parser.parse_args()
    stages=[(int(s),Path(p))for s,p in (x.split("=",1) for x in args.legacy)]
    rows,issues,latest=generate(args.root,args.out,stages,args.notes,args.index_only,args.ids)
    print("Recorded",len(rows),"issues",len(issues),"exportable",len(latest))
    if any(x["status"]=="파일 변경" for x in issues):raise SystemExit(2)
