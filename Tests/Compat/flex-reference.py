"""Regenerate with Python Playwright and a Chromium executable (CHROME)."""
import os,json,itertools,pathlib
from playwright.sync_api import sync_playwright
cases=[]
def case(css,*items):
    cases.append('<div id="box" style="display:flex;width:400px;height:180px;'+css+'">'+''.join(f'<div id="i{i}" style="{s}"></div>' for i,s in enumerate(items))+'</div>')
for d,j in itertools.product(['row','column','row-reverse','column-reverse'],['flex-start','center','flex-end','space-between','space-around','space-evenly']):
    case('gap:10px;align-items:center;flex-direction:'+d+';justify-content:'+j,'width:40px;height:30px;margin:3px 7px 1px 2px','width:60px;height:42px;align-self:flex-end','width:44px;height:18px;align-self:flex-start')
for d,align in itertools.product(['row','column'],['flex-start','flex-end','center','stretch']):
    case('gap:8px;flex-direction:'+d+';align-items:'+align,'flex:1;margin:5px','flex:2;align-self:auto','flex:1 0 20%;align-self:center;width:48px;height:44px')
for w,a in itertools.product(['wrap','wrap-reverse'],['space-around','space-evenly','space-between','stretch','center','flex-end']):
    case('gap:10px 16px;flex-wrap:'+w+';align-content:'+a,*['flex:0 0 144px;height:30px']*5)
for j in ['flex-start','center','flex-end']:
    case('justify-content:'+j,'flex:none;width:300px','flex:none;width:280px')
    case('direction:rtl;justify-content:'+j,'flex:0 0 80px;margin-right:5px','flex:0 0 50px')
    case('justify-content:'+j,'width:70px;margin-left:auto','width:90px;margin-right:auto')
for a,b,c in [
 ('flex:1 100px','flex:2 70px','flex:none;width:30px'),
 ('flex:.2','flex:.3','flex:.1'),
 ('flex:1;max-width:70px','flex:1;min-width:145px','flex:1'),
 ('flex:1;max-width:110px','flex:1;min-width:200px','flex:1'),
 ('flex:1 1 250px;padding:0 30px','flex:1 2 200px','flex:1 1 60px'),
 ('flex:0 0 25%','flex:1 0 0','flex:2 0 0'),
 ('flex:1 1 220px;min-width:200px','flex:1 1 200px','flex:2 1 90px'),
 ('flex:auto;width:100px','flex:auto;width:40px','flex:0 0 20px'),
 ('flex:1;order:2','flex:1;order:-1','flex:1'),
 ('flex:1;max-height:70px','flex:1;align-self:center;height:35px','flex:1;margin-top:auto;height:60px')]:
    case('gap:6px',a,b,c)
with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=os.getenv('CHROME','/usr/bin/chromium'),args=['--no-sandbox'])
    page=browser.new_page(viewport={'width':800,'height':600})
    data=[]
    for markup in cases:
        page.set_content('<!doctype html><style>body{margin:0}</style>'+markup)
        data.append([markup,page.eval_on_selector_all('#box>div','els=>els.map(e=>{let {x,y,width,height}=e.getBoundingClientRect();return [x,y,width,height]})')])
    print(browser.version,len(data))
    pathlib.Path(__file__).with_name('flex-chromium.json').write_text(json.dumps(data,indent=1))
    browser.close()
