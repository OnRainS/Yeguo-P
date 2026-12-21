"""Offline partner viewport regression. Uses real Chromium layout; no login, cookies or remote requests."""
import argparse, html, json, os, re, subprocess, tempfile
from pathlib import Path

APP = Path(__file__).resolve().parents[1]
DESKTOP = APP / 'Components/YeGuoLight/YeGuo.Light.Desktop'
ap = argparse.ArgumentParser()
ap.add_argument('--browser', type=Path)
args = ap.parse_args()
browser = args.browser or next((p for p in [
    Path(os.environ.get('ProgramFiles', '')) / 'Google/Chrome/Application/chrome.exe',
    Path(os.environ.get('ProgramFiles(x86)', '')) / 'Microsoft/Edge/Application/msedge.exe',
    Path('/usr/bin/chromium'), Path('/usr/bin/google-chrome')] if p.is_file()), None)
if not browser:
    raise SystemExit('Chrome/Edge required for real DOM layout tests')
script = (DESKTOP/'PartnerGameViewport.js').read_text('utf-8-sig')
consult = (DESKTOP/'PartnerQqConsult.js').read_text('utf-8-sig')
main = (DESKTOP/'MainWindow.cs').read_text('utf-8-sig')
assert re.findall(r'new\[\] \{ "[^"]+", "([^"]+)",', main) == ['official','qq','4399','7k7k','2144'], 'five chooser entries'
assert 'PartnerGameViewport.Matches(e.Url)' in main and 'if (Channel4399Viewport.Matches(e.Url))' in main
assert 'PartnerGameViewport.Matches(frame.Url)' in (DESKTOP/'Flash/ChromiumWebBrowserEx.cs').read_text('utf-8-sig')
assert 'LogicalName="YeGuo.Light.PartnerViewport.js"' in (DESKTOP/'YeGuo.Light.Desktop.csproj').read_text('utf-8-sig')
page = r'''<!doctype html><meta charset=utf-8><style>body{margin:0}#host{width:950px;height:562px;border:0}</style>
<title>Partner viewport regression</title><pre id="result">PENDING</pre><script>
const install=__SCRIPT__, supportInstall=__CONSULT__, passed=[];
const A=(v,label)=>{if(!v)throw Error(label);passed.push(label)};
const eq=(v,expected,label)=>A(v===expected,label+' ['+expected+']');
const k='https://www.7k7k.com/special/pikatang/', j='https://web.2144.cn/pkt', q='https://game.qzone.qq.com/1105053800';
const kBody='<div class="tit">heading</div><div class="player"><div class="game"><iframe width="904" height="747" style="margin-left:-27px" src="http://www.picatown.com/ad/7k7k/game.php?from=7k7k"></iframe></div></div><div class="con">promo</div><div class="copyright">footer</div>';
const jBody='<div class="head"><div class="w960"><div class="m_eyes"><object id="abcdef" width="402" height="292"></object></div><div class="m_online"><iframe id="mainiframe" width="960px" height="583px" src="//web.2144.cn/gateway/index/gid/12"></iframe></div><div class="inf">news</div></div></div><div class="second">actions</div>';
const kn='https://news.7k7k.com/pkt/',knBody='<div class="content_box_main"><div class="content_box_left"></div><div class="content_box_right"><div class="top"><div class="top_video" style="width:1140px;height:650px"><iframe class="ifm" style="width:100%;height:100%" src="//web.7k7k.com/games/pkt/31/31-599.html"></iframe></div><div class="top_nav"></div></div><div class="content">news</div><div class="content"><iframe id="comment"></iframe></div><div id="foot">footer</div></div></div>';
const qBody='<header>menu</header><div id="app_wrapper"><iframe id="app_canvas_frame" width="950" height="562" src="https://game.qq.com/app/1105053800"></iframe></div>';
async function fixture(body,url='about:blank',supportMode=null) {
  const host=document.createElement('iframe');host.id='host';document.body.appendChild(host);
  const w=host.contentWindow,d=host.contentDocument;d.open();d.write('<!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src '+ "'none'; style-src 'unsafe-inline'; frame-src 'none'; object-src 'none'" +'"><body>'+body);d.close();
  const tasks=[];const proxy={top:1,self:1, getComputedStyle:n=>w.getComputedStyle(n), get innerWidth(){return w.innerWidth},get innerHeight(){return w.innerHeight},requestAnimationFrame:f=>tasks.push(f),addEventListener:(name,cb)=>w.addEventListener(name,cb)};
  const settle=async()=>{for(let i=0;i<8;i++){await Promise.resolve();const batch=tasks.splice(0);batch.forEach(f=>f());}};
  install(proxy,d,url);if(supportMode!==null)supportInstall(proxy,d,url,supportMode);await settle();return {d,w,proxy,host,settle,active:()=>d.documentElement.getAttribute('data-yg-partner'),dispose:()=>host.remove()};
}
async function run(){
 for (const [label,url,body,chrome] of [['7k7k',k,kBody,'.con'],['7k7k',kn,knBody,'.top_nav'],['2144',j,jBody,'.m_eyes'],['qq',q,qBody,'header']]){
  const f=await fixture(body,url), e=f.d.querySelector('iframe'), ref=e, src=e.getAttribute('src');
  eq(f.active(),label,label+' recognized');eq(f.w.getComputedStyle(f.d.querySelector(chrome)).display,'none',label+' trims native portal chrome');
  let r=e.getBoundingClientRect();A(r.width>350&&r.height>200&&Math.abs(r.left+r.width/2-475)<1&&Math.abs(r.top+r.height/2-281)<1&&r.width<=951&&r.height<=563,label+' fits native viewport');
  A(Math.abs(r.width/r.height-e.offsetWidth/e.offsetHeight)<.01,label+' preserves aspect ratio');
  f.host.style.width='600px';f.host.style.height='440px';f.w.dispatchEvent(new Event('resize'));await f.settle();
  r=e.getBoundingClientRect();A(r.left>=-1&&r.top>=-1&&r.right<=601&&r.bottom<=441,label+' rescales after resize');
  eq(e.getAttribute('src'),src,label+' preserves source');A(e===ref&&e===f.d.querySelector('iframe'),label+' preserves native frame and handlers');
  f.proxy.__ygPartnerViewport.toggle();await f.settle();eq(f.active(),null,label+' original view');A(f.w.getComputedStyle(f.d.querySelector(chrome)).display!=='none',label+' original chrome visible');
  f.proxy.__ygPartnerViewport.toggle();await f.settle();eq(f.active(),label,label+' compact view restored');
  if(url===kn)eq(f.w.getComputedStyle(f.d.querySelector('#comment').parentElement).display,'none','7k7k comments hidden');
  const panel=f.d.createElement('div');panel.setAttribute('role','dialog');panel.textContent='native dialog';f.d.body.appendChild(panel);await f.settle();eq(f.active(),null,label+' native modal takes priority');panel.remove();await f.settle();eq(f.active(),label,label+' modal close restores crop');
  const cover=f.d.querySelector(chrome);cover.innerHTML='<form><input type="password"></form>';await f.settle();eq(f.active(),null,label+' form added inside hidden chrome is visible');cover.innerHTML='navigation';await f.settle();eq(f.active(),label,label+' crop resumes after protected form is removed');
  e.style.display='none';await f.settle();eq(f.active(),null,label+' hidden frame restores full page');e.style.display='';await f.settle();eq(f.active(),label,label+' visible frame restores crop');
  e.remove();await f.settle();eq(f.active(),null,label+' missing frame restores page');f.dispose();
 }
 for(const u of ['https://xui.ptlogin2.qq.com/cgi-bin/xlogin','https://my.4399.com/yxpkt/','https://www.picatown.com/info/','https://game.qzone.qq.com/other','https://web.2144.cn/other','https://web.2144.cn.evil.invalid/pkt','https://www.7k7k.com/other']){
  const f=await fixture(qBody,u);eq(f.active(),null,'untouched route '+u);A(!f.proxy.__ygPartnerViewport,'no listener on '+u);f.dispose();
 }
 for(const [label,url,b] of [
   ['QQ ambiguous',q,qBody.replace('</header>','</header><iframe id="gameFrame" src="https://game.qq.com/x" width="950" height="562"></iframe>')],
   ['QQ login iframe only',q,'<iframe id="app_canvas_frame" width="950" height="562" src="https://xui.ptlogin2.qq.com/cgi-bin/xlogin"></iframe>'],
   ['QQ unrelated large frame',q,'<iframe width="950" height="562" src="https://example.invalid/ad"></iframe>'],
   ['7k7k unrelated game',k,kBody.replace('ad/7k7k/game.php','unrelated/game.php')],
   ['7k7k current portal wrong game',kn,knBody.replace('/games/pkt/','/games/other/')],
   ['2144 wrong game',j,jBody.replace('/gid/12','/gid/123')],
   ['2144 promotional object only',j,'<object id="abcdef" width="402" height="292"></object>']
 ]){
  const f=await fixture(b,url);eq(f.active(),null,label);f.dispose();
 }
 const qqLiveShape='<div class="qzone_topbar" style="height:20px">QQ空间<img title="QQ空间首页"></div><div id="actual-app"><iframe width="835" height="490" id="actual" src="https://game.qq.com/layer/surface"></iframe></div><div class="floating"><a title="在线咨询" href="#help" style="position:fixed;left:870px;top:246px;width:70px;height:70px"><img alt="在线咨询"></a><button aria-label="游戏中心">More</button><button id="unknown">继续</button></div>';
 const qq=await fixture(qqLiveShape,q,true), game=qq.d.getElementById('actual');
 eq(qq.active(),'qq','QQ known shell trims even when game iframe ID is unfamiliar');
 eq(qq.w.getComputedStyle(qq.d.querySelector('.qzone_topbar')).display,'none','QQ Space banner gone');
 eq(qq.w.getComputedStyle(qq.d.querySelector('a[title]')).display,'none','online consultation icon gone');
 eq(qq.w.getComputedStyle(qq.d.querySelector('button[aria-label]')).display,'none','game center icon gone');
 eq(qq.w.getComputedStyle(game).position,'static','unverified iframe positions unchanged');
 A(qq.w.getComputedStyle(qq.d.querySelector('#unknown')).display!=='none','unknown/native next button stays');
 const inserted=qq.d.createElement('a');inserted.textContent='返回顶部';qq.d.body.appendChild(inserted);await qq.settle();
 eq(qq.w.getComputedStyle(inserted).display,'none','late portal icon hidden');
 inserted.textContent='继续游戏';await qq.settle();A(qq.w.getComputedStyle(inserted).display!=='none','repurposed element revealed');
 const signin=qq.d.createElement('div');signin.innerHTML='<iframe width="550" height="350" src="https://xui.ptlogin2.qq.com/cgi-bin/xlogin"></iframe>';qq.d.body.appendChild(signin);await qq.settle();
 eq(qq.active(),null,'QQ native sign-in restored with unknown game surface');signin.remove();await qq.settle();
 eq(qq.active(),'qq','QQ shell cleanup resumes after sign-in');
 const wrapper=qq.d.getElementById('actual-app');wrapper.className='qzone_topbar';await qq.settle();
 A(qq.w.getComputedStyle(wrapper).display!=='none','surface ancestor not hidden even if banner-named');
 const nav=qq.d.createElement('div');nav.className='portal-header';nav.innerHTML='<a>QQ空间</a><button>1</button>';qq.d.body.prepend(nav);await qq.settle();
 eq(qq.w.getComputedStyle(nav).display,'none','semantic banner container hidden, including attached icons');
 qq.proxy.__ygPartnerViewport.toggle();await qq.settle();A(qq.w.getComputedStyle(nav).display!=='none','manual fallback restores full native page');qq.dispose();
 const observed='<style>body{margin:0}#realNav{position:fixed;top:0;left:0;width:100%;height:41px;background:#222}#realGame{display:block;position:absolute;top:41px;left:8px;width:934px;height:562px;border:0}#rail{position:fixed;top:281px;left:848px;width:54px;height:256px}#shortHelp{position:fixed;top:246px;left:861px;width:70px;height:70px}</style><div id="realNav"><a>个人中心</a><a>主页</a><a>好友</a><a>游戏</a><a>装扮</a></div><iframe id="realGame" src="https://game.qq.com/game/play"></iframe><a id="shortHelp">咨询</a><div id="rail"><a>首页</a><a>快捷方式</a><a>立即玩</a></div><button id="sameLabel">立即玩</button>';
 const seen=await fixture(observed,q), d=seen.d, w=seen.w;
 eq(w.getComputedStyle(d.getElementById('realNav')).display,'none','observed 41px QZone bar entirely gone without branding text');
 eq(w.getComputedStyle(d.getElementById('rail')).display,'none','observed 54px QZone capsule entirely gone');
 eq(w.getComputedStyle(d.getElementById('shortHelp')).display,'none','observed nearby 咨询 hidden as part of QZone peripheral chrome');
 const gameRect=d.getElementById('realGame').getBoundingClientRect();A(gameRect.top<1&&gameRect.height>=561,'unique actual-size game starts at viewport top and fills it');
 A(w.getComputedStyle(d.getElementById('sameLabel')).display!=='none','same label in unrelated native control stays');
 seen.proxy.__ygPartnerViewport.toggle();await seen.settle();
 eq(Math.round(d.getElementById('realGame').getBoundingClientRect().top),41,'fallback restores original geometry');
 A(w.getComputedStyle(d.getElementById('rail')).display!=='none','fallback restores right rail');
 seen.proxy.__ygPartnerViewport.toggle();await seen.settle();eq(w.getComputedStyle(d.getElementById('shortHelp')).display,'none','after fallback restores geo-based QZone trim');
 d.getElementById('rail').lastElementChild.textContent='开始游戏';await seen.settle();
 A(w.getComputedStyle(d.getElementById('rail')).display!=='none','no longer all three QZone rail labels shows the rail');
 A(w.getComputedStyle(d.getElementById('shortHelp')).display!=='none','unpaired generic 咨询 is preserved');
 seen.dispose();
 const thin='<style>body{margin:8px;padding:12px 0}#realfocus{display:block;margin:40px 0 0;width:934px;height:522px}#overlay-iframe{position:fixed;top:281px;left:848px;width:52px;height:257px;border:0}#gameedge{position:fixed;right:8px;top:280px;width:22px;height:250px;background:white;border-radius:13px}</style><canvas id="realfocus"></canvas><iframe id="overlay-iframe" src="https://game.qq.com/widget/launch"></iframe><aside id="gameedge"><a>游戏内侧功能</a><button>打开</button></aside>';
 const actual=await fixture(thin,q),ad=actual.d,aw=actual.w;
 eq(aw.getComputedStyle(ad.getElementById('overlay-iframe')).display,'none','observed narrow right overlay iframe without labels goes away');
 const af=ad.getElementById('realfocus').getBoundingClientRect();
 A(Math.abs(af.left)<1&&Math.abs(af.top)<1&&af.right>=949&&af.bottom>=561,'observed canvas fills 950 by 562 without clipping its native right edge');
 A(aw.getComputedStyle(ad.getElementById('gameedge')).display!=='none','narrow buttons at true game edge are left alone');
 ad.getElementById('overlay-iframe').src='https://xui.ptlogin2.qq.com/cgi-bin/xlogin';await actual.settle();
 A(aw.getComputedStyle(ad.getElementById('overlay-iframe')).display!=='none','same geometry cannot hide native sign-in iframe');
 eq(actual.active(),null,'around auth restore whole page');
 actual.dispose();
 const icons=await fixture(thin.replace(/<iframe[^>]+><\/iframe>/,'<div id="overlay-iframe" style="background:#fff;border-radius:26px"><a><img alt=""></a><button><svg></svg></button></div>'),q);
 eq(icons.w.getComputedStyle(icons.d.getElementById('overlay-iframe')).display,'none','icon-only round shell capsule hidden with screenshot footprint');icons.dispose();
 const mystery=await fixture(thin.replace('https://game.qq.com/widget/launch','https://example.invalid/custom'),q);
 A(mystery.w.getComputedStyle(mystery.d.getElementById('overlay-iframe')).display!=='none','unknown iframe source and positioning alone cannot cause hiding');mystery.dispose();
 const pSupport=await fixture(thin,q,true), pd=pSupport.d,pw=pSupport.w;
 eq(pSupport.active(),'qq','game viewport already installed before delayed consultation appears');
 const card=pd.createElement('div');card.id='unidentified-support';card.style.cssText='position:fixed;left:870px;top:246px;width:70px;height:70px;background:white';
 card.innerHTML='<a><img alt=""><span>在线<br>咨询</span></a>';pd.body.appendChild(card);await pSupport.settle();
 eq(pw.getComputedStyle(card).display,'none','delayed standalone consultation hidden after the whole game became visible');
 const dGame=pd.createElement('button');dGame.style.cssText='position:absolute;left:922px;top:248px;width:21px;height:26px';dGame.textContent='在线咨询';pd.body.appendChild(dGame);await pSupport.settle();
 A(pw.getComputedStyle(dGame).display!=='none','small native edge icon with same label stays intact');
 pSupport.proxy.__ygQqConsultChrome.setEnabled(false);await pSupport.settle();A(pw.getComputedStyle(card).display!=='none','original view restores consultation');
 pSupport.proxy.__ygQqConsultChrome.setEnabled(true);await pSupport.settle();eq(pw.getComputedStyle(card).display,'none','re-enable exact consultation trim');
 pSupport.dispose();
 const nested=await fixture('<canvas width="950" height="562"></canvas>','https://www.picatown.com/play/native',false);
 const box=nested.d.createElement('iframe');box.style.cssText='position:fixed;left:870px;top:246px;width:70px;height:70px';
 box.src='https://kf.qq.com/consult';nested.d.body.appendChild(box);await nested.settle();
 eq(nested.w.getComputedStyle(box).display,'none','trusted delayed support iframe in embedded game page hidden');
 box.src='https://xui.ptlogin2.qq.com/cgi-bin/xlogin';await nested.settle();
 A(nested.w.getComputedStyle(box).display!=='none','repurposed embedded sign-in frame never hidden');nested.dispose();
 for (const link of ['https://xui.ptlogin2.qq.com/cgi-bin/xlogin','https://accounts.picatown.com/login','https://outside.invalid/support']){
     const f=await fixture('<a style="position:fixed;left:870px;top:246px;width:70px;height:70px">在线咨询</a>',link,false);
     A(!f.proxy.__ygQqConsultChrome,'no support script installed for '+link);f.dispose();
 }
 const f=await fixture('<div id="later"></div>',k);eq(f.active(),null,'async starting state');f.d.getElementById('later').outerHTML=kBody;await f.settle();eq(f.active(),'7k7k','late frame detected');f.dispose();
 return passed;
}
run().then(r=>document.getElementById('result').textContent='PARTNER_TEST='+JSON.stringify({pass:r.length,cases:r})).catch(e=>document.getElementById('result').textContent='PARTNER_FAIL='+e.stack);
</script>'''
with tempfile.TemporaryDirectory(prefix='yeguo-viewport-') as tmp:
    work=Path(tmp); f=work/'suite.html'; f.write_text(page.replace('__SCRIPT__',script).replace('__CONSULT__',consult),'utf-8')
    p=subprocess.run([str(browser),'--headless','--disable-gpu','--disable-background-networking','--disable-sync',
                      '--no-first-run','--no-default-browser-check','--user-data-dir='+str(work/'profile'),
                      '--virtual-time-budget=5000','--dump-dom',f.as_uri()],capture_output=True,timeout=65)
    output=p.stdout.decode('utf-8',errors='replace')
    m=re.search(r'<pre id="result">([^<]+)</pre>',output)
    result=html.unescape(m.group(1)) if m else 'no result (exit '+str(p.returncode)+')'
    if not result.startswith('PARTNER_TEST='): raise SystemExit(result)
    data=json.loads(result[len('PARTNER_TEST='):])
    print('PASS',data['pass'],'browser assertions; five channels and compiled bindings are intact.')
