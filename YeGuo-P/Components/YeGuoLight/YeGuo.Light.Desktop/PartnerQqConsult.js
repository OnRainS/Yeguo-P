// QQ's small support overlay is presentation chrome, not the game's edge controls.
(function qqConsultChrome(win, doc, href, mainDocument) {
    'use strict';
    if (win.__ygQqConsultChrome) return;
    const u = new URL(href), host=u.hostname.toLowerCase();
    const permitted = /(^|\.)(?:qq\.com|qzoneapp\.com|picatown\.com)$/.test(host);
    // Tencent embeds the actual game in tencent.picatown.com; allow that frame,
    // but only when launched from the QQ portal (the host is already scoped by CEF).
    const protectedRoute = /(?:^|[./_-])(?:login|xlogin|ptlogin\d*|passport|oauth2?|sso|verify|captcha|consent|connect)(?:[./_-]|$)/i;
    if (!/^https?:$/.test(u.protocol) || !permitted || protectedRoute.test(host+u.pathname)) return;
    if (mainDocument && (host!=='game.qzone.qq.com' || u.pathname.replace(/\/+$/,'')!=='/1105053800')) return;

    const marked = 'data-yg-qq-consult-chrome', support=/^(?:在线咨询|在线客服|腾讯客服|联系客服)$/;
    const supportPath=/(?:online[_-]?(?:help|chat|service|consult)|kefu|qqkf|minikf|customer[_-]?service|consult|bizapp|wpa)/i;
    // Observed Tencent support iframe: webpage.qidian.qq.com/qidian/chatv3/pc.html.
    // It is not the game frame (tencent.picatown.com) and should never render over it.
    const qidianSupport = a => a.hostname === 'webpage.qidian.qq.com' &&
        /^\/qidian\/chatv3\/(?:pc|statusManager\/index)\.html$/i.test(a.pathname);

    const disallow='form,input,textarea,dialog,[role="dialog"],[aria-modal="true"],canvas,video,object,embed';
    const authFrame = 'input[type="password"],dialog[open],[aria-modal="true"]';
    // The QQ chat provider is a known non-game frame. Hide it at the DOM
    // styling layer, independent of whether the provider draws a label.
    // This applies to QQ portal and its Tencent game child, not login routes.
    const serviceStyle = doc.createElement('style');
    serviceStyle.textContent =
        'iframe[src*="webpage.qidian.qq.com/qidian/chatv3/pc.html"],' +
        'iframe[src*="webpage.qidian.qq.com/qidian/chatv3/statusManager/index.html"]' +
        '{display:none!important;visibility:hidden!important}';
    (doc.head || doc.documentElement).appendChild(serviceStyle);
    const boxes=new WeakMap(), active=new Set();
    let enabled=true, scheduled=false, style=null;
    function square(b) {
        const w=win.innerWidth,h=win.innerHeight;
        return w>=620 && h>=400 && b.width>=43 && b.width<=113 && b.height>=42 && b.height<=115 &&
            w-b.right>=-3 && w-b.right<=Math.max(90,w*.12) && b.top>=h*.20 && b.top<=h*.75;
    }
    function placed(n) {
        for(let p=n,k=0;p&&p!==doc.body&&k<6;p=p.parentElement,k++) {
            const pos=win.getComputedStyle(p).position;
            if(pos==='fixed'||pos==='absolute') return true;
        }
        return false;
    }
    function at(n) {
        const rect=n.getBoundingClientRect();
        if(rect.width>1&&rect.height>1) { boxes.set(n,rect); return rect; }
        return boxes.get(n)||rect;
    }
    function source(el) {
        try {
            const raw=el.getAttribute('src')||el.getAttribute('href');
            if(!raw)return null;
            const a=new URL(raw,href);
            return /^https?:$/.test(a.protocol)&&!protectedRoute.test(a.hostname+a.pathname)?a:null;
        } catch(_) { return null; }
    }
    function matchesSource(el) {
        const a=source(el);
        return a && (qidianSupport(a) || (/(^|\.)(?:qq\.com|qzoneapp\.com|picatown\.com|gtimg\.cn)$/.test(a.hostname) && (supportPath.test(a.hostname+a.pathname)||a.hostname==='kf.qq.com')));
    }
    function textOf(n, max) {
        return n.childElementCount<5 ? (n.textContent||'').slice(0,max).replace(/\s+/g,'') : '';
    }
    function hasLabel(n) {
        return [n.getAttribute('alt'),n.getAttribute('title'),n.getAttribute('aria-label'),textOf(n,24)]
            .filter(Boolean).some(s=>support.test(s.replace(/\s+/g,'')));
    }
    function eligible(n) {
        return n && n!==doc.body && n!==doc.documentElement && !n.matches(disallow) && !n.querySelector(disallow) &&
            placed(n) && square(at(n)) && Array.from(n.querySelectorAll('iframe')).every(matchesSource);
    }
    function authShowing() {
        for (const n of doc.querySelectorAll(authFrame)) {
            if (n.getClientRects().length && win.getComputedStyle(n).visibility!=='hidden') return true;
        }
        return false;
    }
    function scan() {
        scheduled=false;
        const keep=new Set();
        // This iframe is the verified QQ support service, never the game.
        // Its existence must not be gated by unrelated hidden login inputs.
        if (enabled && mainDocument) {
            for (const frame of doc.querySelectorAll('iframe[src]')) {
                const url = source(frame);
                if (!url || !qidianSupport(url)) continue;
                keep.add(frame);
                // Some portal builds draw the white consultation tile on the
                // iframe wrapper. Hide only a compact right-edge wrapper.
                const p = frame.parentElement;
                if (p && p !== doc.body && !p.querySelector('object,embed,canvas,video,form,input')) {
                    const b = p.getBoundingClientRect();
                    if (b.width >= 40 && b.width <= 145 && b.height >= 35 && b.height <= 150 &&
                        b.left >= win.innerWidth * .72) keep.add(p);
                }
            }
        }

        // Tencent's standalone white consultation tile is positioned over the game loading screen.
        // Require the exact support label and a compact right-side floating box; never hide game canvas.
        for (const n of (enabled && !authShowing() ? doc.querySelectorAll('a,button,div,span') : [])) {
            if (!hasLabel(n)) continue;
            for (let p=n,k=0;p&&p!==doc.body&&k<5;p=p.parentElement,k++) {
                const b=at(p);
                if (placed(p) && b.width>=45 && b.width<=125 && b.height>=45 && b.height<=125 &&
                    b.left>=win.innerWidth*.78 && b.top>=win.innerHeight*.18 && b.bottom<=win.innerHeight*.84 &&
                    !p.querySelector(disallow)) {keep.add(p);break;}
            }
        }
        if(enabled && !authShowing()) {
            for(const n of doc.querySelectorAll('a,button,span,img,iframe,div[title],div[aria-label],[id*="kefu"],[class*="kefu"]')) {
                const classId=(n.id||'')+' '+(typeof n.className==='string'?n.className:'');
                if((!hasLabel(n)&&!matchesSource(n)&&!supportPath.test(classId)) ||
                    (n.tagName==='IFRAME'&&!matchesSource(n))) continue;
                for(let p=n,k=0;p&&p!==doc.body&&k<7;p=p.parentElement,k++) {
                    if(eligible(p)) { keep.add(p); break; }
                }
            }
        }
        // A labelled support tile is part of the portal chrome regardless of whether the
        // surrounding launcher rail has finished rendering. Never touch Flash or game frames.
        if (enabled && !authShowing()) {
            for (const n of doc.querySelectorAll('a,button,div,span,[role="button"]')) {
                if (!hasLabel(n) || n.querySelector('canvas,object,embed,video,form,input')) continue;
                let tile = n;
                for (let p=n, depth=0; p && p!==doc.body && depth<5; p=p.parentElement,depth++) {
                    const r=p.getBoundingClientRect();
                    if (r.width>=42 && r.width<=135 && r.height>=38 && r.height<=135 &&
                        r.left>=win.innerWidth*.76 && r.top>=win.innerHeight*.16 &&
                        !p.querySelector('canvas,object,embed,video,form,input')) { tile=p; break; }
                }
                const r=tile.getBoundingClientRect();
                if (r.width>=42 && r.width<=135 && r.left>=win.innerWidth*.76 &&
                    r.top>=win.innerHeight*.16 && r.bottom<=win.innerHeight*.90 &&
                    placed(tile)) keep.add(tile);
            }
        }
        // Once a node is positively identified as QQ consultation chrome, keep it hidden for
        // this document lifetime. Tencent recreates/moves the launcher asynchronously and
        // transient geometry changes must not make an already verified support tile reappear.
        for(const n of active) if(!n.isConnected) active.delete(n);
        for(const n of keep) if(!active.has(n)) { n.setAttribute(marked,''); active.add(n); }
        if(keep.size&&!style) {
            style=doc.createElement('style');
            style.textContent='['+marked+']{display:none!important}';
            (doc.head||doc.documentElement).appendChild(style);
        }
    }
    function schedule(){if(!scheduled){scheduled=true;win.requestAnimationFrame(scan);}}
    win.__ygQqConsultChrome={ setEnabled:function(value){enabled=value;schedule();} };
    new MutationObserver(schedule).observe(doc,{subtree:true,childList:true,characterData:true,attributes:true,
        attributeFilter:['href','src','id','class','style','hidden','open','role','aria-modal','title','alt','aria-label','type']});
    win.addEventListener('resize',schedule);
    doc.addEventListener('DOMContentLoaded',schedule);
    schedule();
})

