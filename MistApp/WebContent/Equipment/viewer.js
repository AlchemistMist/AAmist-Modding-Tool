// Author: AAmistAI
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);
(async()=>{
window.mistWebText?.apply();
// Asset tiles get the same deterministic page menu as the armour sorter.
window.mistPromptContext?.usePageMenu(t("EquipmentViewer.AssetContextMenu","Asset context"));
const {catalogue:data,names}=await fetch('data').then(r=>r.json());
const $=id=>document.getElementById(id), make=(tag,text)=>{const e=document.createElement(tag);if(text!==undefined)e.textContent=text;return e;};
const thumbnails=new MistThumbnailLoader();
const imageDialog=new MistAssetImageDialog();
const selected=new Set(), hiddenGroups=new Set(), groupButtons=new Map();let matches=[],loaded=0,expandEntries=true,loading=false,generation=0;
const groups=new Map();
for(const f of data.families){const group=f.id.split('__')[0];if(!groups.has(group))groups.set(group,[]);groups.get(group).push(f);}
for(const [name,families] of groups){
 const group=make('details'),summary=make('summary',name),toggle=make('button',t("EquipmentViewer.HideGroup","Hide"));
 group.dataset.group=name;toggle.type='button';toggle.dataset.category=name;
 toggle.setAttribute('aria-label',t("EquipmentViewer.HideGroupAccessible","Hide {0} entries" ,name));toggle.setAttribute('aria-pressed','true');
 toggle.onclick=event=>{event.preventDefault();event.stopPropagation();hiddenGroups.has(name)?hiddenGroups.delete(name):hiddenGroups.add(name);filter();};
 group.append(summary,toggle);groupButtons.set(name,toggle);
 for(const f of families){const b=make('button',f.name);b.dataset.family=f.id;b.onclick=()=>{hiddenGroups.delete(name);selected.has(f.id)?selected.delete(f.id):selected.add(f.id);filter();};window.mistPromptContext?.provide(b,add=>{add('Family',f.id);add('Family name',f.name);});group.append(b);}
 $('filters').append(group);
}
function grid(entry){const wrap=make('div');wrap.className='grid';const table=make('table'),head=make('tr');for(const r of data.races)head.append(make('th',r.name));table.append(head);for(const [code,gender] of [['m',t("CommonWeb.Male","Male")],['f',t("CommonWeb.Female","Female")]]){const tr=make('tr');data.races.forEach((race,index)=>{const td=make('td'),cell=entry.cells[race.code+'_'+code];if(cell?.image){const img=make('img');thumbnails.watch(img,cell.image);img.alt=race.name+' '+gender;img.tabIndex=0;img.onclick=()=>imageDialog.open(entry,race,code,cell,img);img.onkeydown=event=>{if(event.key==='Enter'||event.key===' '){event.preventDefault();imageDialog.open(entry,race,code,cell,img);}};td.append(img);}else{const missing=make('div',cell?t("EquipmentViewer.PreviewUnavailable","Preview unavailable"):t("EquipmentViewer.MissingCdf","No CDF"));missing.className='missing';missing.title=(cell?.warnings||[]).join('\n');td.append(missing);if(cell?.warnings?.length)td.append(make('small',cell.warnings.join(' ')));}if(index===0){const label=make('span',gender);label.className='gender';td.append(label);}tr.append(td);});table.append(tr);}wrap.append(table);return wrap;}
// Keep geometry-heavy preview work off the initial list build. Only nearby open
// entries need a grid; one grid is built per frame so input and scrolling can run.
const previewQueue=[], states=new Map();let previewScheduled=false;
// Reserve the complete result range immediately, even while lightweight entry
// shells are still being prepared in 500-result batches.
const entrySpace=make('div');entrySpace.id='entry-space';entrySpace.setAttribute('aria-hidden','true');
function reserveRange(){entrySpace.style.height=Math.max(0,matches.length-loaded)*(expandEntries?524:34)+'px';}
const previewObserver=new IntersectionObserver(entries=>{
 for(const entry of entries){const state=states.get(entry.target);if(!state)continue;state.near=entry.isIntersecting;if(state.near&&state.details.open)queuePreview(state);else if(!state.near)releasePreview(state);}
},{rootMargin:'600px 0px'});
function queuePreview(state){
 if(state.built||state.queued||!state.details.open||!state.near)return;
 state.queued=true;previewQueue.push(state);schedulePreview();
}
function schedulePreview(){
 if(previewScheduled||!previewQueue.length)return;
 previewScheduled=true;
 requestAnimationFrame(()=>setTimeout(()=>{
  previewScheduled=false;
  let state;
  while(previewQueue.length){
   const candidate=previewQueue.shift();candidate.queued=false;
   if(candidate.generation===generation&&candidate.details.isConnected&&candidate.details.open&&candidate.near&&!candidate.built){state=candidate;break;}
  }
  if(state){state.preview.replaceChildren(grid(state.entry));state.preview.classList.remove('preview-pending');state.preview.style.minHeight='';state.built=true;previewSizes.observe(state.preview);}
  schedulePreview();
 },0));
}
const previewSizes=new ResizeObserver(entries=>{
 for(const entry of entries){const state=entry.target.previewState;if(state&&state.built&&entry.contentRect.height>0)state.height=entry.contentRect.height;}
});
function releasePreview(state){
 if(!state.built||state.preview.contains(document.activeElement))return;
 previewSizes.unobserve(state.preview);thumbnails.release(state.preview);state.preview.replaceChildren(t("EquipmentViewer.PreviewLoading","Loading preview..."));
 state.preview.classList.add('preview-pending');state.preview.style.minHeight=Math.max(490,state.height||490)+'px';state.built=false;
}
function addEntry(e,f){
 const details=make('details'),title=make('summary',e.name),items=make('span',(names[e.id]||[]).join(' / '));
 window.mistPromptContext?.provide(details,add=>{add('Family',f.id);add('Entry',e.id);add('Asset name',e.name);});
 details.dataset.entry=e.id;items.className='items';title.append(items);details.append(title);
 if(e.warnings?.length)details.append(make('p',e.warnings.join(' ')));
 const preview=make('div',t("EquipmentViewer.PreviewLoading","Loading preview..."));preview.className='entry-preview preview-pending';details.append(preview);
 const state={details,preview,entry:e,generation,built:false,queued:false,near:false};states.set(details,state);
 preview.previewState=state;
 details.ontoggle=()=>{if(details.open)queuePreview(state);else releasePreview(state);};
 details.open=expandEntries;$('families').insertBefore(details,entrySpace);previewObserver.observe(details);
}
function more(){
 if(loading||loaded>=matches.length)return;
 loading=true;const current=generation,end=Math.min(loaded+500,matches.length);
 $('sentinel').hidden=false;$('sentinel').textContent=t("EquipmentViewer.PreparingEntryFrames","Preparing entry frames...");
 function step(){
  if(current!==generation)return;
  const start=performance.now();let count=0;
  while(loaded<end&&count<12&&performance.now()-start<8){const {e,f}=matches[loaded++];addEntry(e,f);count++;}
  reserveRange();
  if(loaded<end){setTimeout(step,0);return;}
  loading=false;$('sentinel').hidden=loaded>=matches.length;
  if(loaded<matches.length)setTimeout(more,0);
 }
 setTimeout(step,0);
}
function setExpanded(expanded){
 expandEntries=expanded;
 $('show-entries').setAttribute('aria-pressed',String(expanded));
 $('collapse-entries').setAttribute('aria-pressed',String(!expanded));
 for(const state of states.values()){state.details.open=expanded;if(expanded)queuePreview(state);}
 reserveRange();
}
function filter(){generation++;loading=false;thumbnails.reset();previewSizes.disconnect();previewObserver.disconnect();previewQueue.length=0;states.clear();const q=$('search').value.toLowerCase().trim().split(/\s+/).filter(Boolean);matches=[];for(const f of data.families)if(!hiddenGroups.has(f.id.split('__')[0])&&(!selected.size||selected.has(f.id)))for(const e of f.entries){const text=[f.name,e.name,...(names[e.id]||[]),...Object.values(e.cells).flatMap(c=>(c.parts||[]).map(p=>p.cdf))].join(' ').toLowerCase();if(q.every(w=>text.includes(w)))matches.push({f,e});}loaded=0;$('families').replaceChildren(entrySpace);reserveRange();$('sentinel').hidden=matches.length===0;$('count').textContent=t("EquipmentViewer.EntryCount","{0} entries" ,matches.length);document.querySelectorAll('[data-family]').forEach(b=>b.setAttribute('aria-pressed',selected.has(b.dataset.family)));for(const [name,button] of groupButtons){const visible=!hiddenGroups.has(name);button.textContent=visible?t("EquipmentViewer.HideGroup","Hide"):t("EquipmentViewer.ShowGroup","Show");button.setAttribute('aria-label',visible?t("EquipmentViewer.HideGroupAccessible","Hide {0} entries" ,name):t("EquipmentViewer.ShowGroupAccessible","Show {0} entries" ,name));button.setAttribute('aria-pressed',String(visible));}more();}
$('all').onclick=()=>{selected.clear();hiddenGroups.clear();filter();};
$('show-entries').onclick=()=>setExpanded(true);
$('collapse-entries').onclick=()=>setExpanded(false);
let timer;
$('search').oninput=()=>{clearTimeout(timer);$('clear-search').hidden=!$('search').value;timer=setTimeout(filter,150);};
$('clear-search').onclick=()=>{clearTimeout(timer);$('search').value='';$('clear-search').hidden=true;filter();$('search').focus();};
setExpanded(true);filter();
})().catch(e=>document.body.append(t("EquipmentViewer.CatalogueLoadFailed","Could not load catalogue: {0}" ,e.message)));
