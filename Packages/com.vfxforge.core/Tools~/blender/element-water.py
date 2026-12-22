"""Convert verified FLIP frames to independent Unity DEFLATE records."""
from pathlib import Path
import argparse,zlib,struct,hashlib,json
from concurrent.futures import ThreadPoolExecutor
ap=argparse.ArgumentParser()
ap.add_argument('source',type=Path)
ap.add_argument('dest',type=Path)
args=ap.parse_args()
data=json.loads((args.source/'sequence.json').read_text(encoding='utf-8-sig'))
args.dest.mkdir(parents=True,exist_ok=False)

def convert(i):
    buf=(args.source/f'f{i:04d}.bin').read_bytes()
    nv,ni=struct.unpack('<ii',buf[:8])
    if nv<=0 or ni<=0 or ni%3 or 8+24*nv+4*ni!=len(buf): raise ValueError(i)
    codec=zlib.compressobj(1,zlib.DEFLATED,-15)
    blob=struct.pack('<I',len(buf))+codec.compress(buf)+codec.flush()
    if zlib.decompress(blob[4:],-15)!=buf: raise ValueError(i)
    target=args.dest/f'f{i:04d}.bytes'
    with target.open('xb') as f:f.write(blob)
    return dict(file=target.name,vertices=nv,indices=ni,sha256=hashlib.sha256(blob).hexdigest())
with ThreadPoolExecutor(4) as pool:
    frames=list(pool.map(convert,range(data['frames'])))
(args.dest/'frames.json').write_text(json.dumps(dict(frames=frames,originalFps=data['fps']),indent=2))
print(args.dest,len(frames),max(r['vertices'] for r in frames))
