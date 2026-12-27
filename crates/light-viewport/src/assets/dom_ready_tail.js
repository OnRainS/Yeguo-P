;if(result!=='unsupported'){
                    var header=document.querySelector('.header'), game=document.getElementById('runtimePlayViewport');
                    console.info('[YeGuoViewport] '+result+' header='+(header?getComputedStyle(header).display:'missing')+
                        ' game='+(game?game.getBoundingClientRect().width+'x'+game.getBoundingClientRect().height:'missing'));
                }}catch(e){console.info('[YeGuoViewport] early script error');}}
                if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',apply,{once:true});else apply();})()