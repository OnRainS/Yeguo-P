(function(full){
  if(location.protocol!=='https:' ||
     (location.hostname!=='www.picatown.com' && location.hostname!=='picatown.com') ||
     !/^\/info\/?$/i.test(location.pathname)) return 'unsupported';
  var key='yeguo-game-only-style', root=document.documentElement;
  var old=document.getElementById(key);
  if(full){
    if(old && old.parentNode) old.parentNode.removeChild(old);
    root.removeAttribute('data-yeguo-game-only');
    return 'website';
  }
  var viewport=document.querySelector('body#home > .head_box > .container > .game.picatown-front-test-shell > #runtimePlayViewport');
  if(!viewport || !viewport.querySelector('#panelFlash') || !viewport.querySelector('#panelH5') ||
     !document.getElementById('pkt-login-mask') || !document.getElementById('pkt-agreement-mask')){
    if(old && old.parentNode) old.parentNode.removeChild(old);
    root.removeAttribute('data-yeguo-game-only');
    return 'layout-not-found';
  }
  if(!old){
    var style=document.createElement('style');
    style.id=key;
    style.textContent=__YG_CSS__;
    (document.head||root).appendChild(style);
  }
  root.setAttribute('data-yeguo-game-only','1');
  window.scrollTo(0,0);
  return 'game-only';
})(__YG_FULL__)