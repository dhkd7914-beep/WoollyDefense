"""Audit an exported set against the Windows reports and compare raw replay frames."""
import argparse
from pathlib import Path
import zipfile
import numpy as np
from PIL import Image
from review import read,save,sha,verify


def audit(root,archive):
    bundle=read(root/'export/export.json')
    output={}
    with zipfile.ZipFile(archive) as project:
        if project.testzip():raise ValueError('Damaged host ZIP')
        if any('RefScene' in x or '/Library/' in x for x in project.namelist()):
            raise ValueError("The host includes authoring data")
        for e in bundle["effects"]:
            if e['prefab'] not in project.namelist():raise ValueError(e["id"])
            folder=root/'series'/e['id']/e['revision']
            _,stats=verify(folder)
            output[e['id']]=dict(triangles=e['triangles'],vertices=e['vertices'],
                soundOffsetMs=stats['soundOffsetMs'],attachedError=stats['edgeGap'],runs={})
    for tag in ('direct11','direct12','present12'):
        report=read(root/tag/'player.json')
        if report['result']!='passed' or set(output)!=set(v['id'] for v in report['effects']):raise ValueError(tag)
        for e in report['effects']:
            item=output[e['id']]
            if e['magentaPixels'] or not all(e[k] for k in
                ('reused','finished','cancelled','wrongHandRejected','liveRecovery','cleanRestart','boundOK')):
                raise ValueError(e['id'])
            if any(r["frameCount"]!=120 for r in e["samples"]):raise ValueError("Incomplete timing sample")
            item['runs'][tag]=dict(api=report['api'],oneMs=e['samples'][3]['frameMedianMs'],
                fourMs=e['samples'][4]['frameMedianMs'],worstMm=e['worstBladeMm'],draws=e['samples'][3]['drawCallsMedian'],
                gpuValidSamples=sum(r['availableGpuFrames'] for r in e['samples']))
    for folder in (root/'direct11/replay').iterdir():
        if not folder.is_dir():continue
        a=sorted(folder.glob('*.png'))
        b=sorted((root/'direct12/replay'/folder.name).glob('*.png'))
        if not a or len(a)!=len(b):raise ValueError("Missing replay images "+folder.name)
        if [x.name for x in a]!=[x.name for x in b]:raise ValueError("Frame numbers differ")
        same=highest=changed=0
        worst=0.
        for x,y in zip(a,b):
            if sha(x)==sha(y):
                same+=1
                continue
            with Image.open(x) as left,Image.open(y) as right:
                delta=np.abs(np.asarray(left,dtype=np.int16)-np.asarray(right,dtype=np.int16))
            highest=max(highest,int(delta.max()))
            changed=max(changed,int(np.count_nonzero(delta.max(axis=2)>12)))
            worst=max(worst,float(delta.mean()))
        output[folder.name]['playback']=dict(frames=len(a),identicalPNG=same,maxAbs=highest,
            maxCountOver12=changed,worstFrameMae=worst)
    save(root/'delivery.json',output)
    print("Standalone",len(output),"effects",[(k,v["playback"])for k,v in output.items() if 'playback' in v])


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root',type=Path)
    parser.add_argument('archive',type=Path)
    args=parser.parse_args()
    audit(args.root,args.archive)
