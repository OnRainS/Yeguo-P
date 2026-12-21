// Invoked only on the top-level document. Do not navigate, remove, clone or inspect native frames.
(function partnerViewport(win, doc, href) {
    'use strict';
    if (win.top !== win.self) return;
    const addr = new URL(href);
    if (!/^https?:$/.test(addr.protocol)) return;
    const host = addr.hostname.toLowerCase(), path = addr.pathname.replace(/\/+$/, '');
    let channel;
    if ((host === 'www.7k7k.com' || host === '7k7k.com') && path === '/special/pikatang') channel = '7k7k';
    else if (host === 'news.7k7k.com' && (path === '/pkt' || path === '/pkt/index.html')) channel = '7k7k';
    else if (host === 'web.2144.cn' && (path === '/pkt' || /^\/gateway\/enter\/gid\/12\/sid\/\d+$/.test(path))) channel = '2144';
    else if (host === 'game.qzone.qq.com' && path === '/1105053800') channel = 'qq';
    else return; // Login, consent, verification, unrelated games and external pages stay native.
    const documentKey = addr.origin + addr.pathname;
    if (win.__ygPartnerViewport && win.__ygPartnerViewport.documentKey === documentKey) return;
    if (win.__ygPartnerViewport && typeof win.__ygPartnerViewport.dispose === 'function') win.__ygPartnerViewport.dispose();

    const rootAttr = 'data-yg-partner', trail = 'data-yg-p-trail', surface = 'data-yg-p-surface', trim = 'data-yg-p-chrome';
    // The 2144 /pkt page is laid out by the response-level stylesheet, just
    // like the official channel. No second JS stylesheet may move its iframe.
    const pregame2144 = channel === '2144' && path === '/pkt';
    // Tencent portal bootstraps its game inside nested positioned wrappers.  Apply
    // the *same* final surface/trail attributes as soon as the provider iframe
    // is inserted, before waiting for measurable geometry or rAF.
    let qqBootCss = null;
    function ensureQqBootCss() {
        if (channel !== 'qq') return;
        if (!qqBootCss) {
            qqBootCss = doc.createElement('style');
            qqBootCss.textContent =
                'html['+rootAttr+'],html['+rootAttr+'] body{margin:0!important;padding:0!important;min-width:0!important;min-height:0!important;background:#222230!important;overflow:hidden!important;}'+
                'html['+rootAttr+'] ['+trail+']{position:static!important;left:auto!important;top:auto!important;right:auto!important;bottom:auto!important;transform:none!important;filter:none!important;perspective:none!important;contain:none!important;overflow:visible!important;min-width:0!important;width:auto!important;height:auto!important;margin:0!important;padding:0!important;border:0!important;background:transparent!important;}'+
                'html['+rootAttr+'] ['+surface+']{position:fixed!important;left:50%!important;top:50%!important;right:auto!important;bottom:auto!important;width:950px!important;height:562px!important;max-width:none!important;max-height:none!important;min-width:0!important;min-height:0!important;box-sizing:border-box!important;margin:0!important;padding:0!important;border:0!important;transform:translate(-50%,-50%)!important;transform-origin:center!important;}'+
                // Known QQ portal chrome must not survive until the later geometry pass.
                'html['+rootAttr+'] .qz-topbar,html['+rootAttr+'] .qz-top-bar,html['+rootAttr+'] .qz_topbar,html['+rootAttr+'] #qz-topbar,html['+rootAttr+'] #qz_topbar,html['+rootAttr+'] .qzone-topbar,html['+rootAttr+'] .qzone-top-bar,html['+rootAttr+'] .qzone_topbar,html['+rootAttr+'] #qzone-topbar,html['+rootAttr+'] #qzone_topbar,html['+rootAttr+'] #top_toolbar,html['+rootAttr+'] #qz_head,html['+rootAttr+'] #qz_footer,html['+rootAttr+'] #qzone_header,html['+rootAttr+'] #qzoneHeader,html['+rootAttr+'] #qzone_top,html['+rootAttr+'] #app_sidebar,html['+rootAttr+'] .app-sidebar,html['+rootAttr+'] .game-recommend,html['+rootAttr+'] .qz-ad{display:none!important;}'+
                'html['+rootAttr+'] ['+trim+']{display:none!important;}'+
                'html['+rootAttr+'] iframe[src*="webpage.qidian.qq.com/qidian/chatv3/"]{display:none!important;visibility:hidden!important;}';
        }
        if (!qqBootCss.isConnected && (doc.head || doc.documentElement)) (doc.head || doc.documentElement).appendChild(qqBootCss);
    }
    function qqProviderFrame(n) {
        if (!n || n.nodeType !== 1 || n.tagName !== 'IFRAME') return null;
        const raw=n.getAttribute('src'); if(!raw) return null;
        try { const u=new URL(raw,href); return /(^|\\.)picatown\\.com$/i.test(u.hostname) ? n : null; } catch(_){ return null; }
    }
    function primeQqChrome() {
        if (channel !== 'qq' || !doc.documentElement) return;
        // User-verified QZone shell: full-width 24-76px top bar and the compact
        // right-side launcher.  Mark their shell nodes directly, independent of
        // unstable QQ class names. Never mark a node containing the game frame.
        for (const n of doc.querySelectorAll('body *')) {
            if (!n.getClientRects().length || n.querySelector('iframe[src*="picatown.com"],object,embed,canvas,form,input')) continue;
            const b=n.getBoundingClientRect();
            const top=b.top>=-6&&b.top<=12&&b.left<=24&&b.width>=win.innerWidth*.78&&b.height>=24&&b.height<=76;
            const rail=b.left>=win.innerWidth*.72&&b.right<=win.innerWidth+4&&b.width>=35&&b.width<=125&&b.top>=win.innerHeight*.35&&b.top<=win.innerHeight*.72&&b.height>=90&&b.height<=win.innerHeight*.58;
            if (top || rail) n.setAttribute(trim,'');
        }
    }
    function primeQqSurface(root) {
        if (channel !== 'qq' || !doc.documentElement) return;
        let f=qqProviderFrame(root);
        if(!f && root && root.querySelector) f=Array.from(root.querySelectorAll('iframe[src]')).find(qqProviderFrame)||null;
        if(!f) return;
        ensureQqBootCss();
        doc.documentElement.setAttribute(rootAttr,channel);
        for(let n=f.parentElement;n&&n!==doc.body;n=n.parentElement) n.setAttribute(trail,'');
        f.setAttribute(surface,'');
        primeQqChrome();
    }
    const news7 = host === 'news.7k7k.com';
    const chrome = {
        '7k7k': news7 ? '.content_box_main > .content_box_left,.top > .top_img,.top > .top_nav,.content_box_right > .content,.content_box_right > #foot' : 'body > .tit,body > .con,body > .copyright',
        '2144': '.w960 > .m_eyes,.w960 > .logo,.w960 > .inf,.w960 > .m_adoth,body > .second,body > .m_script',
        'qq': '.qz-topbar,.qz-top-bar,.qz_topbar,#qz-topbar,#qz_topbar,.qzone-topbar,.qzone-top-bar,.qzone_topbar,#qzone-topbar,#qzone_topbar,' +
              '.qz-guide,#top_toolbar,#qz_head,#qz_footer,#qzone_header,#qzoneHeader,#qzone_top,#app_sidebar,.app-sidebar,.game-recommend,.qz-ad'
    };
    const qqLabelSelector = 'a,button,[role="button"],img[alt],[title],[aria-label]';
    const qqLabel = /^(?:QQ空间|空间首页|QQ空间首页|游戏中心|游戏大厅|应用中心|游戏推荐|收藏游戏|分享到QQ空间|QQ空间分享|返回顶部)$/i;
    const qqBannerLabel = /^(?:QQ空间|空间首页|QQ空间首页)$/i;
    function qqWords(n) {
        const text = [n.getAttribute('aria-label'), n.getAttribute('title'), n.getAttribute('alt')];
        if (n.childElementCount <= 3) text.push((n.textContent || '').trim().slice(0,32));
        return text.filter(Boolean).map(s=>s.replace(/\s+/g,''));
    }
    const qqLauncherLabel = /^(?:首页|快捷方式|立即玩)$/;
    const qqNavLabel = /^(?:个人中心|主页|好友|游戏|装扮)$/;
    const qqShortConsult = /^(?:咨询|客服)$/;
    const qqLauncherCluster = 'data-yg-qz-rail';
    const qqBannerCandidate = 'data-yg-qz-banner';
    const qqWidget = 'data-yg-qz-widget';
    const qqWidgetBoxes = new WeakMap();
    function exactRailRect(b) {
        const width=win.innerWidth,height=win.innerHeight;
        return width>=660 && height>=400 && b.width>=width*.035 && b.width<=width*.098 &&
            width-b.right>=width*.04 && width-b.right<=width*.11 && b.top>=height*.38 &&
            b.top<=height*.72 && b.bottom>=height*.85 && b.bottom<=height*1.03 &&
            b.height>=height*.31 && b.height<=height*.58;
    }
    function qqAuthOrGameNode(n) {
        return n.matches('form,dialog,[role="dialog"],[aria-modal="true"],input,canvas,video,object,embed') ||
            !!n.querySelector('form,dialog,[role="dialog"],[aria-modal="true"],input,canvas,video,object,embed');
    }
    function independentLayer(n) {
        for(let el=n,step=0;el&&el!==doc.body&&step<5;el=el.parentElement,step++) {
            const pos=win.getComputedStyle(el).position;
            if(pos==='fixed'||pos==='absolute')return true;
        }
        return false;
    }
    function safeWidgetFrame(n) {
        const u=targetUrl(n);
        return !!u && !auth.test(u.hostname+u.pathname) &&
            /(?:^|\.)(?:qq\.com|gtimg\.cn|qzoneapp\.com)$/i.test(u.hostname);
    }
    function lightRound(c) {
        const rgb=(c.backgroundColor.match(/\d+(?:\.\d+)?/g)||[]).map(Number);
        return rgb.length>=3&&rgb[0]>=225&&rgb[1]>=225&&rgb[2]>=225&&(rgb.length===3||rgb[3]>.5) &&
            parseFloat(c.borderTopLeftRadius)>=12 && parseFloat(c.borderBottomLeftRadius)>=12;
    }
    function qqVisibleWidgets(game) {
        const matches=[];
        // Second QQ portal renderer: fixed visual capsule can be one iframe or an icon-only block.
        // The observed capsule is inset from the right edge, unlike the game's native edge buttons.
        for (const n of doc.querySelectorAll('iframe,div[class],div[id],div[style],aside,section')) {
            if (game && (n===game||n.contains(game)||game.contains(n))) continue;
            if (qqAuthOrGameNode(n) || !independentLayer(n)) continue;
            const actual=n.getBoundingClientRect();
            if (actual.width>1&&actual.height>1)qqWidgetBoxes.set(n,actual);
            const rect=actual.width>1&&actual.height>1?actual:n.hasAttribute(qqWidget)?qqWidgetBoxes.get(n):null;
            if (!rect||!exactRailRect(rect)) continue;
            const framed=n.tagName==='IFRAME', children=framed?[n]:Array.from(n.querySelectorAll('iframe'));
            if (children.some(f=>!safeWidgetFrame(f))) continue;
            if (!framed && !lightRound(win.getComputedStyle(n)) &&
                !(children.length===1 && n.children.length<=2)) continue;
            if (!framed && children.length===0 && n.querySelectorAll('a,button,img,svg,[role="button"]').length<2) continue;
            matches.push(n);
        }
        return matches.filter(n=>!matches.some(parent=>parent!==n&&parent.contains(n)));
    }
    function qqHeaderBox(n) {
        const b=n.getBoundingClientRect();
        return b.top >= -6 && b.top <= 12 && b.left <= 24 && b.width >= win.innerWidth*.78 &&
            b.height >= 24 && b.height <= 76;
    }
    const qqRailBoxes = new WeakMap();
    function qqChromeCandidates(frame) {
        const result = new Set(doc.querySelectorAll(chrome.qq));
        const railHints = new Map(), navHints = new Map(), consultation = [];
        function note(map, p, label) {
            let hits=map.get(p);
            if (!hits) { hits=new Set(); map.set(p,hits); }
            hits.add(label);
        }
        function isChromeShell(n) { return !n.querySelector('iframe,object,embed,canvas,video,form,input,[role="dialog"]'); }
        // Identifiable shell elements can be trimmed even when the game frame is unrecognized.
        // Do not inspect other text, inner frame content, or game surfaces.
        for (const n of doc.querySelectorAll(qqLabelSelector)) {
            const words = qqWords(n);
            if (n.querySelector('canvas,object,embed,video,iframe,form')) continue;
            const b = n.getBoundingClientRect();
            const rail = words.find(s=>qqLauncherLabel.test(s));
            if (rail) {
                // The observed QZone right-hand capsule contains all three labels. Never trim
                // a lone "首页" or "立即玩" because a game can have a similarly named button.
                for (let p=n.parentElement,count=0;p&&p!==doc.body&&count<9;p=p.parentElement,count++) {
                    const pb=p.getBoundingClientRect();
                    if (!p.hasAttribute(qqLauncherCluster) && (pb.left < win.innerWidth*.65 ||
                        pb.right > win.innerWidth+8 || pb.width < 22 || pb.width > 145 ||
                        pb.height < 90 || pb.height > win.innerHeight*.8)) continue;
                    if (isChromeShell(p)) note(railHints,p,rail);
                }
            }
            if (words.some(s=>qqShortConsult.test(s))) consultation.push(n);
            const navText=words.find(s=>qqNavLabel.test(s));
            if (navText) {
                for (let p=n.parentElement,count=0;p&&p!==doc.body&&count<8;p=p.parentElement,count++) {
                    if ((qqHeaderBox(p) || p.hasAttribute(qqBannerCandidate)) && isChromeShell(p))
                        note(navHints,p,navText);
                }
            }
            if (!words.some(s=>qqLabel.test(s))) continue;
            const interactive = n.tagName === 'A' || n.tagName === 'BUTTON' || n.getAttribute('role') === 'button';
            if (!interactive && !/^(?:IMG|SPAN|DIV)$/.test(n.tagName)) continue;
            if (!interactive && n.childElementCount > 2) continue;
            if (b.width>320 || b.height>140) continue;
            const candidate = n.closest('a,button,[role="button"]') || n;
            result.add(candidate);
            if (!words.some(s=>qqBannerLabel.test(s))) continue;
            for (let p=candidate.parentElement,count=0;p&&p!==doc.body&&count<4;p=p.parentElement,count++) {
                const pBox=p.getBoundingClientRect();
                const ident=(p.id||'')+' '+(typeof p.className==='string'?p.className:'');
                if (pBox.top > 130 || pBox.height > 155) break;
                const nav = /^(HEADER|NAV)$/.test(p.tagName)||/(?:top.?bar|head|banner|toolbar|navigation|qzone)/i.test(ident)||/(?:^|\W)(?:nav|top)(?:\W|$)/i.test(ident);
                const shellWords = (p.textContent||'').slice(0,120).replace(/\s+/g,'');
                const grouped = ['个人中心','主页','好友','游戏','装扮'].filter(s=>shellWords.includes(s)).length>=3;
                if ((nav || (grouped && (qqHeaderBox(p)||p.hasAttribute(qqBannerCandidate)))) &&
                    !p.querySelector('iframe,object,embed,canvas,video,form,input,[role="dialog"]') &&
                    !(frame && (p.contains(frame)||frame.contains(p)))) {
                    result.add(p);
                    if (qqHeaderBox(p)) p.setAttribute(qqBannerCandidate,'');
                }
            }
        }
        for (const [n,hits] of navHints) {
            if (hits.size>=4) { n.setAttribute(qqBannerCandidate,''); result.add(n); }
        }
        const completeRails = Array.from(railHints).filter(([,hits])=>hits.size===3).map(([n])=>n);
        for (const n of completeRails) {
            if (completeRails.some(parent=>parent!==n&&parent.contains(n))) continue;
            n.setAttribute(qqLauncherCluster,'');
            result.add(n);
            const measured=n.getBoundingClientRect();
            if(measured.width>1) qqRailBoxes.set(n,measured);
            const railRect=qqRailBoxes.get(n)||measured;
            // "咨询" without "在线" is ambiguous. Only pair it with the verified capsule above/alongside it.
            for(const c of consultation) {
                const cBox=c.getBoundingClientRect();
                if ((cBox.width>1 && cBox.height>1 && cBox.width<=145 && cBox.height<=120 &&
                    cBox.left>=Math.max(win.innerWidth*.72,railRect.left-28) && cBox.left<=railRect.right+28 &&
                    cBox.top>=railRect.top-120 && cBox.top<=railRect.top+45) || c.hasAttribute('data-yg-qz-consult')) {
                    const button=c.closest('a,button,[role="button"]')||c;
                    if (isChromeShell(button)) {
                        c.setAttribute('data-yg-qz-consult','');
                        result.add(button);
                    }
                }
            }
        }
        // Standalone QQ consultation tile remains after the portal header/rail is
        // removed. Identify it by its exact visible label and right-edge position,
        // without requiring the launcher rail to exist at the same time.
        for (const n of doc.querySelectorAll('a,button,span,div,[title],[aria-label]')) {
            const words = qqWords(n);
            if (!words.some(w => /^(?:在线咨询|在线客服)$/.test(w))) continue;
            if (n.querySelector('iframe,object,embed,canvas,video,form,input')) continue;
            for (let p=n,k=0; p && p!==doc.body && k<5; p=p.parentElement,k++) {
                if (!isChromeShell(p)) continue;
                const b=p.getBoundingClientRect();
                if (b.width>=38 && b.width<=140 && b.height>=35 && b.height<=145 &&
                    b.left>=win.innerWidth*.72 && b.top>=win.innerHeight*.16 &&
                    b.bottom<=win.innerHeight*.92) {result.add(p);break;}
            }
        }
        for(const n of qqVisibleWidgets(frame)) {n.setAttribute(qqWidget,'');result.add(n);}
        // Header/nav/footer are decorative only once the game layer is independently recognized.
        if(frame) for (const n of doc.querySelectorAll('body > header,body > nav,body > footer')) result.add(n);
        return result;
    }
    const auth = /(?:^|[.\/_-])(?:xlogin|login|logon|qlogin|ptlogin\d*|connect|oauth2?|sso|verify|captcha|consent|passport)(?:[.\/_-]|$)/i;
    function targetUrl(el) {
        try {
            const raw = el.getAttribute(el.tagName === 'OBJECT' ? 'data' : 'src');
            if (!raw) return null;
            const u = new URL(raw, href);
            return /^https?:$/.test(u.protocol) ? u : null;
        } catch (_) { return null; }
    }
    function visible(el) {
        if (!el || !el.isConnected || !el.getClientRects().length) return false;
        const css = win.getComputedStyle(el), box = el.getBoundingClientRect();
        return css.visibility !== 'hidden' && css.visibility !== 'collapse' && box.width > 2 && box.height > 2;
    }
    function pick() {
        let frames;
        if (channel === '7k7k') frames = doc.querySelectorAll(news7 ? '.top_video > iframe.ifm,.top_video1024 > iframe.ifm' : '.player .game > iframe');
        else if (channel === '2144') frames = doc.querySelectorAll('.m_online iframe#mainiframe,iframe#mainiframe,iframe[src*="/gateway/index/gid/12"],iframe[src*="partner.picatown.com/pktgame/"]');
        else frames = doc.querySelectorAll('iframe,object,embed,canvas');
        const found = [];
        for (const f of frames) {
            const u = targetUrl(f);
            if (!u || auth.test(u.hostname + u.pathname)) continue;
            // Tencent's provider URL is an exact game identity. Accept it as
            // soon as the iframe exists, before QQ's wrapper gives it a usable
            // measured size. Other channels retain visibility gating.
            const qqProvider = channel === 'qq' && /(^|\.)picatown\.com$/.test(u.hostname);
            if (!qqProvider && !visible(f)) continue;
            if (channel === '7k7k') {
                if (news7) {
                    if (u.hostname !== 'web.7k7k.com' || !/^\/games\/pkt\/\d+\/[\d-]+\.html$/.test(u.pathname)) continue;
                } else if (!/^(www\.)?picatown\.com$/.test(u.hostname) || u.pathname !== '/ad/7k7k/game.php') continue;
            } else if (channel === '2144') {
                const pregame = u.hostname === 'web.2144.cn' && /^\/gateway\/index\/gid\/12\/?$/.test(u.pathname);
                const ingame = u.hostname === 'partner.picatown.com' && /^\/pktgame\/index\.html$/.test(u.pathname);
                if (!pregame && !ingame) continue;
            } else {
                // Stable app/game frame on this game's own wrapper only; never guess from iframe size alone.
                const identity = (f.id || '') + ' ' + (f.getAttribute('name') || '');
                const named = /(?:^|\s)(?:app[_-]?canvas[_-]?frame|app[_-]?iframe|game[_-]?(?:i?frame|flash)|canvas[_-]?frame)(?:$|\s)/i.test(identity);
                const provider = /(^|\.)picatown\.com$/.test(u.hostname);
                if (!provider && !(named && (u.hostname === 'qq.com' || u.hostname.endsWith('.qq.com')))) continue;
                if (!provider && (f.offsetWidth < 400 || f.offsetHeight < 250)) continue;
            }
            found.push(f);
        }
        // Nested Flash fallback <embed> is part of its <object>, not a second game.
        const outer = found.filter(f => !found.some(other => other !== f && other.contains(f)));
        if (outer.length === 1) return outer[0];
        if (outer.length > 1 || channel !== 'qq') return null;
        if (current && current.hasAttribute(surface) && visible(current)) return current;
        const shell = qqChromeCandidates(null);
        const hasFullHeader=Array.from(shell).some(n=>qqHeaderBox(n)||n.hasAttribute(qqBannerCandidate));
        const hasCapsule=Array.from(shell).some(n=>n.hasAttribute(qqLauncherCluster)||n.hasAttribute(qqWidget));
        if (!hasFullHeader&&!hasCapsule) return null;
        // Wrapper margins/absolute top offsets can persist after the navbar is hidden. Identify a unique
        // near-full-size media element (including canvas and an iframe with delayed src) by layout.
        const near = Array.from(frames).filter(n=>{
            if (!visible(n)||n.hasAttribute(qqWidget)) return false;
            const u=targetUrl(n); if (u && auth.test(u.hostname+u.pathname)) return false;
            const b=n.getBoundingClientRect(), a=b.width/b.height;
            return b.top>=-12 && b.top<=Math.min(150,win.innerHeight*.27) &&
                b.left>=-36 && b.left<win.innerWidth*.17 && b.right>=win.innerWidth*.86 &&
                b.width>=win.innerWidth*.78 && b.width<=win.innerWidth*1.36 &&
                b.height>=win.innerHeight*.69 && b.height<=win.innerHeight*1.36 && a>=1.19 && a<=2.6;
        });
        const widgets=near.filter(n=>!near.some(other=>other!==n&&other.contains(n)));
        return widgets.length===1 ? widgets[0] : null;
    }
    // A dialog or sign-in outside the game takes priority. Never inspect child documents or form values.
    function hasNativeOverlay(frame) {
        for (const n of doc.querySelectorAll("dialog[open],[role='dialog'],[aria-modal='true'],input[type='password'],iframe[src]")) {
            if ((frame && (n === frame || frame.contains(n))) || !visible(n)) continue;
            if (n.tagName !== 'IFRAME') return true;
            const u = targetUrl(n);
            if (u && auth.test(u.hostname + u.pathname)) return true;
        }
        return false;
    }

    let enabled = true, current = null, marked = [], css = null, queued = false, naturalW = 0, naturalH = 0;
    const guard = 'html[' + rootAttr + '] ';
    function reset() {
        if (doc.documentElement) doc.documentElement.removeAttribute(rootAttr);
        for (const p of marked) p[0].removeAttribute(p[1]);
        marked = []; current = null;
        if (css) { css.remove(); css = null; }
    }
    function mark(el, attr) { el.setAttribute(attr, ''); marked.push([el, attr]); }
    function dimension(el, name, fallback) {
        const val = (el.getAttribute(name) || '').trim();
        if (/^\d+(?:px)?$/i.test(val) && parseInt(val,10) > 32) return parseInt(val,10);
        return Math.max(32, fallback);
    }
    function render() {
        queued = false;
        // 2144 /pkt: the actual server selector is the 565x413 .div2 inside
        // iframe#mainiframe (verified in the live DOM), not the 1200px portal.
        if (pregame2144) return;
        // 2144 gateway/enter uses a 35px .wph-header above .iframeWrap.
        // Its HTML is not consistently passed through the response filter, so
        // apply the exact verified DOM layout here, without moving game content.
        if (channel === '2144' && /^\/gateway\/enter\/gid\/12\/sid\/\d+$/.test(addr.pathname)) {
            if (!doc.documentElement) return;
            let layout = doc.getElementById('yg-2144-enter-layout');
            if (!layout) {
                layout = doc.createElement('style');
                layout.id = 'yg-2144-enter-layout';
                layout.textContent = 'html,body{margin:0!important;padding:0!important;width:100%!important;height:100%!important;overflow:hidden!important}'+
                    '.wph-header{display:none!important}'+
                    '.iframeWrap{position:fixed!important;left:0!important;top:0!important;width:950px!important;height:562px!important;margin:0!important;padding:0!important;overflow:hidden!important}'+
                    '.iframeWrap iframe#frame-body{display:block!important;position:absolute!important;left:0!important;top:0!important;width:950px!important;height:562px!important;margin:0!important;padding:0!important;border:0!important}';
                (doc.head || doc.documentElement).appendChild(layout);
            }
            return;
        }
        if (!doc.body || !enabled) { if (css) reset(); return; }
        // If decorative chrome is repurposed to show a game surface or login, reveal it first.
        const nativeSelector = "form,dialog,[role='dialog'],[aria-modal='true'],input[type='password']," +
            (channel === 'qq' ? "input,canvas,video,object,embed,iframe" : news7 ? "iframe:not(#comment)" : "iframe");
        function protectedNode(el) {
            if (channel==='qq' && el.hasAttribute(qqWidget) && !qqAuthOrGameNode(el)) {
                const f=el.tagName==='IFRAME'?[el]:Array.from(el.querySelectorAll('iframe'));
                if(f.every(safeWidgetFrame)) return false;
            }
            return el.matches(nativeSelector) || !!el.querySelector(nativeSelector);
        }
        for (let i = marked.length - 1; i >= 0; --i) {
            const pair = marked[i], el = pair[0];
            if (pair[1] === trim && (!el.isConnected || protectedNode(el))) {
                el.removeAttribute(trim); marked.splice(i,1);
            }
        }
        let f = pick();
        if ((channel !== 'qq' && !f) || (channel !== 'qq' && hasNativeOverlay(f))) { if (css) reset(); return; }
        if (css && current !== f) {
            reset(); // Restore old layout before taking the incoming surface's natural dimensions.
            f = pick();
            if ((channel !== 'qq' && !f) || (channel !== 'qq' && hasNativeOverlay(f))) return;
        }
        if (channel === 'qq' && hasNativeOverlay(f)) {
            if (css) reset();
            return;
        }
        const candidates = channel === 'qq' ? qqChromeCandidates(f) : new Set(doc.querySelectorAll(chrome[channel]));
        if (channel === '2144' && f && /^\/gateway\/enter\/gid\/12\/sid\/\d+$/.test(addr.pathname)) {
            // Find the topmost toolbar via hit-testing, even if nested in a wrapper.
            // Never move a game surface or any ancestor containing it.
            const hit = doc.elementFromPoint(Math.min(win.innerWidth - 20, 475), 16);
            for (let n=hit; n && n !== doc.body; n=n.parentElement) {
                if (n === f || n.contains(f) || f.contains(n)) break;
                const r=n.getBoundingClientRect();
                if (r.top>=-3 && r.top<=5 && r.height>=28 && r.height<=48 && r.width>=win.innerWidth*.8) {
                    n.setAttribute('data-yg-2144-toolbar','1');
                    break;
                }
            }
        }
        if (channel === 'qq') {
            for(const n of doc.querySelectorAll('['+qqLauncherCluster+'],['+qqBannerCandidate+'],['+qqWidget+']')) {
                if (!candidates.has(n)) { n.removeAttribute(qqLauncherCluster); n.removeAttribute(qqBannerCandidate); n.removeAttribute(qqWidget); }
            }
            for(const n of doc.querySelectorAll('[data-yg-qz-consult]')) {
                const button=n.closest('a,button,[role="button"]')||n;
                if(!candidates.has(button)) n.removeAttribute('data-yg-qz-consult');
            }
        }
        function mayTrim(n) { return !protectedNode(n) && (!f || (!n.contains(f) && !f.contains(n))); }
        for (let i = marked.length - 1; i >= 0; --i) {
            const pair = marked[i];
            if (pair[1] === trim && (!candidates.has(pair[0]) || !mayTrim(pair[0]))) {
                pair[0].removeAttribute(trim); marked.splice(i,1);
            }
        }
        let trimmed = 0;
        for (const n of candidates) {
            if (!mayTrim(n)) continue;
            if (!n.hasAttribute(trim)) mark(n,trim);
            trimmed++;
        }
        if (!f && !trimmed) { if (css) reset(); return; }
        if (!css) {
            if (f) {
                naturalW = dimension(f, 'width', f.offsetWidth);
                naturalH = dimension(f, 'height', f.offsetHeight);
                if (channel === '2144') {
                    // The outer #mainiframe keeps its gateway URL even after the nested
                    // partner.picatown frame loads. Determine phase from the main document.
                    const inGame2144 = /^\/gateway\/enter\/gid\/12\/sid\/\d+$/.test(addr.pathname);
                    naturalW = inGame2144 ? 950 : 560;
                    naturalH = inGame2144 ? 562 : 372;
                }
                if (channel === 'qq') {
                    // Verified Tencent game canvas: 950 x 562, centered in the
                    // 950 x 562 browser content area (below the 34px titlebar).
                    // Use this as the default instead of inferring dimensions
                    // from the portal's temporary gutter and responsive wrapper.
                    naturalW = 950;
                    naturalH = 562;
                }

                for (let n = f.parentElement; n && n !== doc.body; n = n.parentElement) mark(n, trail);
                mark(f, surface);

            }
            current = f;
            css = doc.createElement('style');
            (doc.head || doc.documentElement).appendChild(css);
            doc.documentElement.setAttribute(rootAttr,channel);
        }
        const hide = guard+'['+trim+']{display:none!important;}';
        // With no verified game surface, keep the page's native coordinates/overflow.
        if (!f) { if (css.textContent !== hide) css.textContent=hide; return; }
        const scale = Math.min(1, win.innerWidth / naturalW, win.innerHeight / naturalH);
        if (!(scale > 0)) return;
        const inGame2144 = channel === '2144' && /^\/gateway\/enter\/gid\/12\/sid\/\d+$/.test(addr.pathname);
        const move2144 = inGame2144 ? guard+'[data-yg-2144-toolbar]{position:fixed!important;left:0!important;top:100vh!important;right:auto!important;bottom:auto!important;z-index:0!important;}' : '';
        const surfaceRule = inGame2144
            ? guard+'['+surface+']{position:fixed!important;left:0!important;top:0!important;right:auto!important;bottom:auto!important;width:950px!important;height:562px!important;max-width:none!important;max-height:none!important;min-width:0!important;min-height:0!important;box-sizing:border-box!important;margin:0!important;padding:0!important;border:0!important;transform:none!important;transform-origin:0 0!important;}'
            : guard+'['+surface+']{position:fixed!important;left:50%!important;top:50%!important;right:auto!important;bottom:auto!important;width:'+naturalW+'px!important;height:'+naturalH+'px!important;max-width:none!important;max-height:none!important;min-width:0!important;min-height:0!important;box-sizing:border-box!important;margin:0!important;padding:0!important;border:0!important;transform:translate(-50%,-50%) scale('+scale+')!important;transform-origin:center!important;}';
        const sheet = hide+move2144+(inGame2144 ? 'html,body{overflow:hidden!important}html::-webkit-scrollbar,body::-webkit-scrollbar{display:none!important}' : '')+
            'html['+rootAttr+'],'+guard+'body{margin:0!important;padding:0!important;min-width:0!important;min-height:0!important;background:#222230!important;overflow:hidden!important;}'+
            guard+'['+trail+']{position:static!important;transform:none!important;filter:none!important;perspective:none!important;contain:none!important;overflow:visible!important;min-width:0!important;width:auto!important;height:auto!important;margin:0!important;padding:0!important;border:0!important;background:transparent!important;}'+
            surfaceRule;
        if (css.textContent !== sheet) css.textContent = sheet;
    }
    function schedule() {
        if (!queued) { queued = true; win.requestAnimationFrame(render); }
    }
    function setEnabled(value) { enabled=value; if (!enabled) reset(); else schedule(); }
    let observer = null;
    win.__ygPartnerViewport = { documentKey: documentKey, setEnabled, toggle: function () { setEnabled(!enabled); }, dispose: function () { try { if (observer) observer.disconnect(); } catch (_) {} reset(); } };
    observer = new MutationObserver(records => {
        if (channel === 'qq') {
            for (const r of records) {
                if (r.type === 'childList') for (const n of r.addedNodes) primeQqSurface(n);
                else if (r.type === 'attributes') primeQqSurface(r.target);
            }
            if (doc.documentElement.hasAttribute(rootAttr)) primeQqChrome();
        }
        schedule();
    });
    if (channel === 'qq') { ensureQqBootCss(); primeQqSurface(doc.documentElement); }
    observer.observe(doc, {subtree:true, childList:true, attributes:true, characterData:channel==='qq',
        attributeFilter:['src','data','id','name','class','style','hidden','open','role','aria-modal','aria-label','title','alt','type','width','height']});
    win.addEventListener('resize', schedule);
    doc.addEventListener('DOMContentLoaded', schedule);
    schedule();
})
