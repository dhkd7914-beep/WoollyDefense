"""Post an API-format workflow to the local ComfyUI, wait, copy outputs. Usage: comfy_run.py workflow.json outdir"""
import json, sys, time, urllib.request, shutil, os
wf = json.load(open(sys.argv[1], encoding='utf-8')); out = sys.argv[2]; os.makedirs(out, exist_ok=True)
B = 'http://127.0.0.1:8188'
req = urllib.request.Request(B + '/prompt', data=json.dumps({'prompt': wf}).encode(), headers={'Content-Type': 'application/json'})
try:
    pid = json.load(urllib.request.urlopen(req))['prompt_id']
except urllib.error.HTTPError as e:
    print('ERROR', e.read().decode()[:2000]); sys.exit(1)
t0 = time.time()
while True:
    h = json.load(urllib.request.urlopen(f'{B}/history/{pid}'))
    if pid in h:
        st = h[pid].get('status', {})
        if st.get('completed') or st.get('status_str') in ('success', 'error'):
            break
    if time.time() - t0 > 1800: print('TIMEOUT'); sys.exit(2)
    time.sleep(2)
h = h[pid]
if h.get('status', {}).get('status_str') == 'error':
    print('RUN ERROR', json.dumps(h['status'].get('messages', []))[-2000:]); sys.exit(3)
root = os.environ.get('COMFY_OUTPUT') or os.path.expanduser('~/AppData/Local/Comfy-Desktop/ComfyUI-Shared/output')
copied = []
for node, o in h['outputs'].items():
    for kind in ('images', 'gifs', 'videos', 'animated'):
        for f in o.get(kind, []) if isinstance(o.get(kind), list) else []:
            if not isinstance(f, dict) or 'filename' not in f: continue
            src = os.path.join(root, f.get('subfolder', ''), f['filename'])
            if os.path.exists(src):
                copied.append(shutil.copy(src, out))
if copied:
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'assets'))
    from auto_note import note_outputs
    note_outputs(copied)
print(f'done {time.time()-t0:.1f}s, {len(copied)} files -> {out}')
