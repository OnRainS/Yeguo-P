(async()=>{
const call=window.__TAURI_INTERNALS__.invoke;
const mods=await call('backend_plugins');
const toggle=(id,enabled)=>call('set_backend_plugin',{id,enabled});
const assert=(ok,msg)=>{if(!ok)throw Error(msg)};
const blocked=async(cmd,id,args={})=>{
 try {await call(cmd,args)} catch(e){assert(String(e).includes('plugin disabled: '+id),String(e));return}
 throw Error('allowed '+cmd)
};
const info={plugins:mods.length,blocked:0,previews:0};
assert(mods.length===9,'manifest');
const sets=mods.find(m=>m.id==='sets');
if(PHASE===1){
 assert(mods.every(m=>m.enabled),'unexpected initial state');
 await toggle('sets',false);
 await blocked('list_related_outfits','sets');
 return 'sets disabled';
}
if(PHASE===3){
 assert(mods.every(m=>m.enabled),'restore after restart');
 return 'all enabled after second restart';
}
assert(!sets.enabled&&sets.configured,'state lost on restart');
await blocked('list_related_outfits','sets');
await toggle('sets',true);
const routes={'preview.set':'set/1','preview.wardrobe':'wardrobe/test','preview.template':'template-preview/test','preview.project':'project-preview'};
for(const m of mods){
 try {
  await toggle(m.id,false);
  for(const cap of m.capabilities){
   if(routes[cap]){
    const r=await fetch('http://yeguo.localhost/'+routes[cap],{cache:'no-store'});
    assert(r.status===403,cap+' '+r.status);info.previews++;
   }else{await blocked(cap,m.id);info.blocked++}
  }
  if(m.id==='favorites')await blocked('filter_catalog',m.id,{filter:{favoritesOnly:true,sex:'all',order:'idDesc'}});
  await call('get_snapshot');
  if(m.id!=='wardrobe')await call('list_wardrobe');
 }finally{await toggle(m.id,true)}
}
info.catalog=(await call('filter_catalog',{filter:{favoritesOnly:false,sex:'all',order:'idDesc'}})).length;
info.sets=(await call('list_related_outfits',{showAll:true,search:null})).length;
for(const cmd of ['list_wardrobe','list_diy','list_studio_projects','list_external_themes'])info[cmd]=(await call(cmd)).length;
await call('get_resource_summary');
assert(info.blocked===45&&info.previews===4&&info.catalog>0&&info.sets>0,'coverage');
return info;
})()
