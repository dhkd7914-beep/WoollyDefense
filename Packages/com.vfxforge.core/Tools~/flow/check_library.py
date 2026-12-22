"""Optional, local Chromium test of the packaged review page. Uses a fresh temporary profile."""
import argparse
from pathlib import Path
from playwright.sync_api import sync_playwright
from review import check_video, read, save, sha


def check(root,output,channel,query):
    items=read(root/'library.json')
    issues=read(root/'issues.json')
    for x in items:
        path=(root/x["folder"]).resolve()
        assert path.is_relative_to(root.resolve())
        for name,info in [('shot.mp4','original'),('small.mp4','preview')]:
            assert check_video(path/name)['sha256']==x[info]['sha256']
        assert all(sha(path/k)==v for k,v in x["files"].items())
    output.mkdir(parents=True,exist_ok=False)
    result=dict(items=len(items),issues=len(issues),screens=[],errors=[])
    with sync_playwright() as p:
        browser=p.chromium.launch(channel=channel,headless=True,args=["--disable-background-networking"])
        for w,h in [(1360,864),(390,844)]:
            page=browser.new_page(viewport=dict(width=w,height=h))
            page.set_default_timeout(13000)
            page.on('pageerror',lambda error:result["errors"].append(str(error)))
            page.route("http://**/*",lambda r:r.abort())
            page.route("https://**/*",lambda r:r.abort())
            page.goto((root/'index.html').resolve().as_uri(),wait_until='load')
            page.wait_for_function("document.querySelectorAll('#grid article').length===%d"%len(items))
            info=dict(width=w,height=h)
            if items:
                if len(items)>1:
                    page.locator('#compare').click()
                    page.wait_for_function("document.querySelectorAll('video').length==2")
                page.wait_for_function("[...document.querySelectorAll('video')].every(v=>v.readyState>=1)")
                page.locator('#run').click()
                page.wait_for_function("[...document.querySelectorAll('video')].every(v=>v.currentTime>.28&&!v.paused)")
                page.locator('#run').click()
                page.locator('#rate').click()
                page.locator('#repeat').click()
                page.locator('#seek').evaluate("""s=>{s.value=2.32;s.dispatchEvent(new Event('input',{bubbles:true}))}""")
                page.wait_for_function("[...document.querySelectorAll('video')].every(v=>!v.seeking&&v.readyState>=2)")
                info["timings"]=page.locator("video").evaluate_all("list=>list.map(v=>[v.currentTime,v.videoWidth,v.videoHeight,v.playbackRate])")
                assert all(abs(f[0]-min(2.32,items[i]["preview"]["duration"]-.001))<.065 and f[1]==480 and f[3]==.25
                    for i,f in enumerate(info['timings'])),info
                if len(items)>1:
                    page.locator('#audio').click()
                    assert page.locator("video").evaluate_all("list=>list.map(v=>v.muted)")==[True,False]
                page.evaluate("window.scrollTo(0,0)")
                page.screenshot(path=str(output/f"pair-{w}.png"))
                page.locator('#q').fill(items[0]["id"])
                assert page.locator('#grid article:visible').count()>=1
                page.locator('#clear').click()
            if issues:
                page.locator('#status').select_option(issues[0]['status'])
                assert page.locator('#incident-list article:visible').count()>=1
                assert page.locator('#grid article:visible').count()==0
                page.locator('#clear').click()
            if query:
                page.locator('#q').fill(query)
                assert page.locator('#incident-list article:visible').count()>0
            info['overflow']=page.evaluate("document.documentElement.scrollWidth - window.innerWidth")
            assert info['overflow']<=1,info
            result['screens'].append(info)
            page.close()
        browser.close()
    save(output/'page.json',result)
    if result['errors']:raise ValueError(result['errors'])
    print(result)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('library',type=Path)
    parser.add_argument('out',type=Path)
    parser.add_argument('--channel',default='chrome')
    parser.add_argument('--query')
    a=parser.parse_args()
    check(a.library,a.out,a.channel,a.query)
