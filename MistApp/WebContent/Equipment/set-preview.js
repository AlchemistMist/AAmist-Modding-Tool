// Author: AAmistAI
(async()=>{
 const $=id=>document.getElementById(id),make=(tag,text)=>{const n=document.createElement(tag);if(text!==undefined)n.textContent=text;return n;};
 const query=new URLSearchParams(location.search),initialRace=(query.get('relatedContext')||'nu_m').split('_')[0];
 let relatedFilter=query.has('relatedCdf')?{cdf:query.get('relatedCdf'),context:query.get('relatedContext'),family:query.get('relatedFamily'),includeDiffuse:query.get('relatedDiffuse')==='true'}:null;
 let relatedFamilies=null,relatedPaths=new Set();
 let iconSize=80;try{const saved=Number(localStorage.getItem('mist.armour.iconSize'));if(saved>=32&&saved<=128)iconSize=Math.round(saved/8)*8;}catch{}
 $('icon-size').value=String(iconSize);$('icon-size-value').textContent=iconSize+' px';
 let {catalogue,names,assetNames={},chrOwners=[],assetPlan=[],revision,pieceImages={},comments={},session={dirty:false,canUndo:false,canRedo:false}}=await fetch('data?view=sorter&race='+encodeURIComponent(initialRace)).then(r=>r.json());
 const slotNames={hm:'Head',ar:'Chest',gv:'Gloves',pt:'Legs',bo:'Feet',cp:'Cape',sh:'Shoulders',ac:'Accessory',eb:'Elbows'},slotKey=p=>p==='bt'?'bo':p;
 for(const [id,name] of Object.entries(slotNames)){const option=make('option',name);option.value=id;$('slot-filter').append(option);}
 for(const race of catalogue.races){const option=make('option',race.name);option.value=race.code;$('race').append(option);}
 $('race').value=initialRace;
 const thumbnails=new MistThumbnailLoader($('piece-scroll'));
 const rowCache=new Map();let plansByToken=new Map(),focusedRow=null,dragged=null,editOperation=null,changeBefore=null,changesLoading=false;
 const normalizeToken=value=>value.split(/[\\/]/).pop().replace(/\.(cdf|chr|cgf)$/i,'').replace(/^(nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_/,'');
 function indexPlans(){plansByToken=new Map(assetPlan.map(p=>[(p.Gender?p.Gender+'|':'')+p.SourceToken,p]));}indexPlans();
 const assetTooltip=make('div');assetTooltip.id='asset-tooltip';assetTooltip.hidden=true;assetTooltip.setAttribute('role','tooltip');document.body.append(assetTooltip);
 let tooltipButton=null,tooltipTimer=null,tooltipPoint=null;
 function hideAssetTooltip(){clearTimeout(tooltipTimer);assetTooltip.hidden=true;tooltipButton=null;}
 function positionAssetTooltip(){
  if(!tooltipButton?.isConnected){hideAssetTooltip();return;}
  const area=$('piece-scroll').getBoundingClientRect(),margin=12;
  const left=Math.max(margin,area.left+margin),right=Math.min(window.innerWidth-margin,area.right-margin);
  assetTooltip.style.maxWidth=Math.max(1,Math.min(900,right-left))+'px';
  assetTooltip.style.maxHeight=Math.max(1,window.innerHeight-margin*2)+'px';
  const rect=assetTooltip.getBoundingClientRect(),point=tooltipPoint||tooltipButton.getBoundingClientRect();
  assetTooltip.style.left=Math.max(left,Math.min(point.x+14,right-rect.width))+'px';
  assetTooltip.style.top=Math.max(margin,Math.min(point.y+18,window.innerHeight-margin-rect.height))+'px';
 }
 function showAssetTooltip(button,event){
  clearTimeout(tooltipTimer);assetTooltip.hidden=true;
  tooltipButton=button;tooltipPoint=event?.clientX!==undefined?{x:event.clientX,y:event.clientY}:null;
  requestModel(button);
  tooltipTimer=setTimeout(()=>{if(tooltipButton!==button||!button.isConnected)return;assetTooltip.textContent=button.hoverText;assetTooltip.hidden=false;positionAssetTooltip();},350);
 }
 function leaveAssetTooltip(){hideAssetTooltip();}
 document.addEventListener('keydown',event=>{if(event.key==='Escape')hideAssetTooltip();});
 $('piece-scroll').addEventListener('scroll',hideAssetTooltip,{passive:true});window.addEventListener('resize',hideAssetTooltip);
 const sharedBanner=make('div');sharedBanner.className='shared-filter';sharedBanner.hidden=!relatedFilter;$('piece-scroll').before(sharedBanner);
 function loadSharedFamilies(){
  if(!relatedFilter)return;
  relatedFamilies=null;sharedBanner.hidden=false;sharedBanner.textContent='Finding families with the same '+(relatedFilter.includeDiffuse?'CHR and diffuse':'CHR')+'...';filter();
  window.chrome.webview.postMessage({kind:'findSharedFamilies',...relatedFilter,revision});
 }
 function showPieceMenu(event,p){showRowMenu(event,{rowId:p.rowId,name:p.family},p.gender,p);}
 const modelRequests=new Map(),assetReplies=new Map();
 const ownershipObserver=new IntersectionObserver(entries=>{for(const entry of entries)if(entry.isIntersecting){ownershipObserver.unobserve(entry.target);requestModel(entry.target);}},{root:$('piece-scroll'),rootMargin:'100px 0px'});
 function applyAssetDetails(button,m){
  button.hoverText=button.modelTitle+'\nCHR: '+m.reference.Chr+'\nDiffuse: '+m.reference.Diffuse+(m.owner?'\nCHR owner (planned): '+m.owner.Family+' / '+m.owner.PlannedFileName:'');
  button.querySelector('.ownership-mark')?.remove();
  if(m.ownership&&button.classList.contains('piece')){
   const chr=!!m.ownership.ChrOwner,diffuse=!!m.ownership.DiffuseOwner;
   if(chr||diffuse){const mark=make('span');mark.className='ownership-mark '+(chr&&diffuse?'both':chr?'chr':'diffuse');const label=chr&&diffuse?'CHR + diffuse owner':chr?'CHR owner only':'Diffuse owner only';mark.title=label;mark.setAttribute('aria-label',label);button.append(mark);button.hoverText+='\n'+label;}
  }
  if(tooltipButton===button&&!assetTooltip.hidden){assetTooltip.textContent=button.hoverText;positionAssetTooltip();}
 }
 function bindAssetTooltip(button,title){button.modelTitle=title;button.hoverText=title+'\nCHR: Reading CDF...';button.removeAttribute('title');button.setAttribute('aria-describedby','asset-tooltip');button.onmouseenter=event=>showAssetTooltip(button,event);button.onmouseleave=leaveAssetTooltip;button.onfocus=()=>showAssetTooltip(button);button.onblur=hideAssetTooltip;if(assetReplies.has(button.piece.cdf))applyAssetDetails(button,assetReplies.get(button.piece.cdf));else ownershipObserver.observe(button);}

 function requestModel(button){
  const cdf=button.piece.cdf;
  if(assetReplies.has(cdf)){applyAssetDetails(button,assetReplies.get(cdf));return;}
  if(modelRequests.has(cdf)){modelRequests.get(cdf).add(button);return;}
  modelRequests.set(cdf,new Set([button]));
  window.chrome.webview.postMessage({kind:'getAssetHoverDetails',cdf,revision});
 }
 const selected=new Map();let assembled=new Map(),families=[],matches=[],loaded=0,columns=[],focused=null,active=null,queuedSet=null,nextId=0,gender='m',autoTimer,queuedFit=false;
 let nativeReady=false,layoutFrame=0,sessionPending=false,commentSubject=null,commentPending=false,reloadNumber=0,editRevision=null,commandNumber=0,pendingRequest=null,editTarget=null;
 let prefixes=[0],pieceHeight=80,rangeKey='',scrollFrame=0,tableGeneration=0,lastWidth=0,stacked=true;
 const context=()=>$('race').value+'_'+gender,pathKey=p=>$('race').value+'_'+(p.gender||gender)+'|'+p.cdf;
 function status(text){$('render-status').textContent=text;$('render-status').title=text;}
 function collect(){
  rowCache.clear();ownershipObserver.disconnect();assetReplies.clear();modelRequests.clear();
  const groups=new Map(),race=$('race').value;
  function decorate(p,sex,availableRace){return {...p,gender:sex,race:availableRace,plan:plansByToken.get(sex+'|'+normalizeToken(p.cdf))||plansByToken.get(normalizeToken(p.cdf)),itemNames:(assetNames[p.cdf.split(/[\\/]/).pop()]||[]).join(' / ')};}
  for(const family of catalogue.families)for(const entry of family.entries){
   const parts=['m','f'].flatMap(sex=>(entry.cells[race+'_'+sex]?.parts||[]).map(p=>decorate(p,sex,race)));
   const available=Object.entries(entry.availability||entry.cells).filter(([ctx])=>race==='da'?ctx.startsWith('da_'):!ctx.startsWith('da_')).flatMap(([ctx,cell])=>(cell.parts||[]).map(p=>decorate(p,ctx.slice(-1),ctx.slice(0,-2))));
   const empty=entry.empty??!Object.values(entry.cells).some(cell=>cell.parts?.length);if(!parts.length&&!available.length&&!empty)continue;
   if(!groups.has(entry.id))groups.set(entry.id,{name:entry.name,rowId:entry.rowId||entry.id,parts:[],available:[]});const row=groups.get(entry.id);
   for(const [items,target] of [[parts,row.parts],[available,row.available]])for(const p of items)if(!target.some(a=>a.cdf===p.cdf))target.push({...p,family:entry.name,rowId:entry.rowId||entry.id});
  }
  families=[...groups.values()].sort((a,b)=>a.name.localeCompare(b.name,undefined,{numeric:true}));
  columns=Object.keys(slotNames).filter(slot=>families.some(row=>[...row.parts,...row.available].some(p=>slotKey(p.part)===slot)));
  $('piece-grid').style.setProperty('--slot-count',Math.max(1,columns.length));
  const head=make('tr'),familyHead=make('th','Family');familyHead.className='family-name';head.append(familyHead);
  for(const sex of ['m','f']){const handle=make('th',sex.toUpperCase());handle.className='gender-head-'+sex;head.append(handle);for(const slot of columns){const cell=make('th',slotNames[slot]);cell.className='gender-head-'+sex;cell.dataset.slotHead=slot;head.append(cell);}}
  const tray=make('tr');tray.id='selected-pieces';$('piece-head').replaceChildren(head,tray);
 }
 function included(p){return assembled.get(slotKey(p.part))===p.cdf;}
 function updateButtons(){
  for(const b of $('piece-list').querySelectorAll('.piece')){
   const p=b.piece,cached=pieceImages[pathKey(p)];
   if(cached&&!cached.imageUnavailable){let image=b.querySelector('img');if(!image){image=make('img');image.alt='';image.loading='lazy';b.prepend(image);}thumbnails.watch(image,cached.image,()=>{image.remove();cached.imageUnavailable=true;});}
   const isSelected=selected.get(slotKey(p.part))?.cdf===p.cdf;
   b.setAttribute('aria-pressed',String(isSelected));b.classList.toggle('pending',isSelected&&!included(p));b.classList.toggle('included',isSelected&&included(p));b.classList.toggle('focused',isSelected&&focused?.cdf===p.cdf);
  }
  $('race').disabled=!!active||!!queuedSet;$('gender-male').disabled=!!active||!!queuedSet;$('gender-female').disabled=!!active||!!queuedSet;$('cancel-render').disabled=!active;
  $('edit-set').disabled=!focusedRow;$('edit-piece').disabled=!focused?.plan;
  for(const b of $('piece-list').querySelectorAll('.piece'))b.draggable=$('organize-mode').checked&&!!b.piece.plan&&!sessionPending;
  for(const cell of $('piece-list').querySelectorAll('.family-gender'))cell.draggable=$('organize-mode').checked&&!sessionPending;
  $('reset-view').disabled=!selected.size||!!active;
  $('session-save').disabled=sessionPending||!session.dirty;$('session-reset').disabled=sessionPending||!session.dirty;$('session-undo').disabled=sessionPending||!session.canUndo;$('session-redo').disabled=sessionPending||!session.canRedo;$('session-state').textContent=sessionPending?'Updating session...':session.dirty?'Unsaved changes':'Saved';
 }
 function selectionChanged(){
  $('selected-pieces').replaceChildren();
  $('selected-pieces').dataset.gender=gender;
  for(const sex of ['m','f'])for(const [index,slot] of columns.entries()){
   const cell=make('td'),p=selected.get(slot);cell.className='selected-'+sex+' selection-cell';cell.dataset.gender=sex;cell.style.setProperty('--column',index+1);$('selected-pieces').append(cell);if(!p||p.gender!==sex)continue;
   const chip=make('div');chip.className='selected-piece '+(included(p)?'included':'pending');chip.dataset.path=p.cdf;chip.title=(p.gender==='f'?'Female':'Male')+' - '+p.family;
   const match=p.family.match(/^(.*?)([0-9]+[a-z]?)$/i),label=make('span');label.className='selected-name';const prefix=make('span',match?match[1]:p.family);prefix.className='name-prefix';label.append(prefix);if(match){const suffix=make('span',match[2]);suffix.className='name-index';label.append(suffix);}chip.append(label);
   const remove=make('button','\u00d7');remove.type='button';remove.setAttribute('aria-label','Remove '+slotNames[slot]);remove.onclick=()=>{selected.delete(slot);selectionChanged();scheduleAutoRefresh();};chip.append(remove);cell.append(chip);
  }
  const changed=[...selected].some(([slot,p])=>assembled.get(slot)!==p.cdf)||selected.size!==assembled.size;
  $('set-label').textContent=changed?'Updating selected pieces...':assembled.size?'Current selected pieces are in this preview.':'Select pieces to view the set.';
  updateButtons();scheduleLayout();
 }
 function scheduleAutoRefresh(){
  clearTimeout(autoTimer);
  if(!selected.size){nativeReady=false;assembled.clear();selectionChanged();}
  // Changes are automatic. Only the latest selection is queued during imports.
  autoTimer=setTimeout(()=>{queuedSet=[...selected.values()];pump();updateButtons();},80);
 }
 function focusPiece(p){
  if(p.gender!==gender){gender=p.gender;selected.clear();assembled.clear();nativeReady=false;$('gender-male').setAttribute('aria-pressed',String(gender==='m'));$('gender-female').setAttribute('aria-pressed',String(gender==='f'));}
  const slot=slotKey(p.part),wasSelected=selected.get(slot)?.cdf===p.cdf;focused=p;focusedRow={rowId:p.rowId,name:p.family,gender:p.gender};if(wasSelected)selected.delete(slot);else selected.set(slot,p);selectionChanged();scheduleAutoRefresh();
 }
 const dragTextPrefix='MistEquipmentDrag/1:';
 function writeDrag(transfer,payload){
  dragged={...payload,version:1,workspace:location.origin,revision};
  const json=JSON.stringify(dragged);transfer.setData(payload.kind==='family'?'application/x-mist-family':'application/x-mist-asset',json);
  // Windows can carry plain text between separate WebView2 instances even if a custom MIME format is stripped.
  transfer.setData('text/plain',dragTextPrefix+json);transfer.effectAllowed='move';
 }
 function isDrag(transfer,kind){return transfer.types.includes(kind==='family'?'application/x-mist-family':'application/x-mist-asset')||transfer.types.includes('text/plain');}
 function readDrag(transfer,kind){
  const custom=transfer.getData(kind==='family'?'application/x-mist-family':'application/x-mist-asset'),plain=transfer.getData('text/plain');
  const data=custom||(plain.startsWith(dragTextPrefix)?plain.slice(dragTextPrefix.length):'');if(!data)throw Error('Drag a piece or family from another sorter window.');
  const payload=JSON.parse(data);if(payload.version!==1||payload.kind!==kind||payload.workspace!==location.origin)throw Error('Use sorter windows from the same Equipment Manager.');
  if(payload.revision!==revision)throw Error('The source or destination changed during this drag. Wait for both windows to update and drag again.');return payload;
 }
 function dragStamp(payload){return {dragRevision:payload.revision,dragWorkspace:payload.workspace};}
 window.addEventListener('blur',()=>{dragged=null;document.querySelectorAll('.drop-target,.drop-before,.drop-after').forEach(n=>n.classList.remove('drop-target','drop-before','drop-after'));});
 document.addEventListener('drop',e=>e.preventDefault());
 $('new-sorter-window').onclick=()=>window.chrome.webview.postMessage({kind:'newSetPreview'});
 $('apply-game-assets').onclick=()=>window.chrome.webview.postMessage({kind:'applyGameAssets'});
 function annotation(kind,id){return comments[kind+':'+id]||{Note:'',Action:''};}
 function commentHint(kind,id){const v=annotation(kind,id);return [v.Note?'Note: '+v.Note:'',v.Action?'Action: '+v.Action:''].filter(Boolean).join('\n');}
 function commentDots(kind,id){const note=annotation(kind,id),dots=make('span');dots.className='comment-dots';dots.title=[note.Note?'Note: '+note.Note:'',note.Action?'Action: '+note.Action:''].filter(Boolean).join('\n');for(const [field,style] of [['Note','note'],['Action','action']])if(note[field]){const dot=make('span');dot.className='comment-dot '+style;dot.setAttribute('aria-label',field+': '+note[field]);dots.append(dot);}return dots;}
 function editComment(kind,id,label){if(sessionPending)return;const value=annotation(kind,id);commentSubject={kind,id,revision,original:JSON.stringify(value)};$('comment-title').textContent=label+' - Note / Action';$('comment-note').value=value.Note;$('comment-action').value=value.Action;$('comment-error').textContent='';$('comment-editor').showModal();}
 function familyActions(cell,row,sex){
  cell.classList.add('family-gender');cell.dataset.gender=sex;cell.title=sex==='both'?'Drag the family name to move both genders. Right-click for row actions and comments.':'Drag '+(sex==='m'?'Male':'Female')+' only.';
  cell.title+='\n'+commentHint('family',row.rowId);cell.onclick=()=>{focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();};
  cell.oncontextmenu=e=>{if(!$('organize-mode').checked)return;showRowMenu(e,row,sex);};
  cell.ondragstart=e=>{if(!$('organize-mode').checked||sessionPending){e.preventDefault();return;}focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};writeDrag(e.dataTransfer,{kind:'family',rowId:row.rowId,gender:sex});};
  cell.ondragend=()=>{dragged=null;document.querySelectorAll('.drop-target').forEach(n=>n.classList.remove('drop-target'));};
  cell.ondragover=e=>{if(!$('organize-mode').checked||sessionPending||!isDrag(e.dataTransfer,'family'))return;if(dragged&&sex!=='both'&&dragged.gender!==sex&&dragged.gender!=='both')return;e.preventDefault();cell.classList.add('drop-target');};cell.ondragleave=()=>cell.classList.remove('drop-target');
  cell.ondrop=e=>{e.preventDefault();e.stopPropagation();cell.classList.remove('drop-target');if(!$('organize-mode').checked||sessionPending)return;try{const moving=readDrag(e.dataTransfer,'family');if(sex!=='both'&&moving.gender!==sex&&moving.gender!=='both')throw Error('Reorder within the same gender.');sendOrganization({...dragStamp(moving),operation:'reorderFamily',rowId:moving.rowId,targetRowId:row.rowId,gender:moving.gender,placement:'at'});}catch(error){status(error.message);}};
 }
 const rowMenu=make('div');rowMenu.className='family-menu';rowMenu.hidden=true;rowMenu.setAttribute('role','menu');document.body.append(rowMenu);
 function showRowMenu(event,row,sex,piece=null){
  event.preventDefault();event.stopPropagation();hideAssetTooltip();rowMenu.replaceChildren();
  focused=piece;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();
  const editable=$('organize-mode').checked&&!sessionPending;
  function action(label,run,enabled=true){
   const button=make('button',label);button.type='button';button.setAttribute('role','menuitem');button.disabled=!enabled;
   button.onclick=()=>{rowMenu.hidden=true;run();};rowMenu.append(button);return button;
  }
  // Snapshot the clicked record before the virtualized row can change.
  const promptFields=[['Page','Armour Asset Manager'],['Race',$('race').value],['Family',row.name],['Family row ID',row.rowId],['Gender',sex]];
  if(piece)promptFields.push(['Slot',slotNames[slotKey(piece.part)]||piece.part],['CDF',piece.cdf],['Game items',piece.itemNames],['Asset ID',piece.plan?.AssetId??''],['Source',piece.plan?.SourceToken??'']);
  action('Copy for Prompt',()=>window.mistPromptContext?.copy(promptFields));
  // Keep the original row actions first for both family and piece right-clicks.
  for(const placement of ['above','below'])action('Insert row '+placement,()=>sendOrganization({operation:'insertRow',rowId:row.rowId,placement}),editable);
  action('Note / Action',()=>piece?.plan?editComment('asset',piece.plan.AssetId,piece.family+' - '+slotNames[slotKey(piece.part)]):editComment('family',row.rowId,row.name),editable);
  if(piece){
   rowMenu.append(make('hr'));
   if(piece.plan){
    const ownership=chrOwners.find(o=>o.OwnerAssetId===piece.plan.AssetId&&o.OwnerCdf===piece.cdf);
    const owner=action(ownership?'CHR owner (planned)':'Make owner',()=>sessionCommand('makeChrOwner',{assetId:piece.plan.AssetId,cdf:piece.cdf}),!sessionPending);
    owner.title='Plan CHR ownership for migration. Files do not move now. Use Save changes to keep the plan.';
   }
   for(const [label,includeDiffuse] of [['Show families with same CHR',false],['Show families with same CHR + diffuse',true]])
    action(label,()=>window.chrome.webview.postMessage({kind:'openSharedFamilies',cdf:piece.cdf,context:$('race').value+'_'+piece.gender,family:piece.family,includeDiffuse}));
  }
  rowMenu.hidden=false;const bounds=rowMenu.getBoundingClientRect();rowMenu.style.left=Math.max(0,Math.min(event.clientX,$('piece-scroll').getBoundingClientRect().right-bounds.width))+'px';rowMenu.style.top=Math.max(0,Math.min(event.clientY,innerHeight-bounds.height))+'px';
 }
 document.addEventListener('click',e=>{if(!rowMenu.contains(e.target))rowMenu.hidden=true;});document.addEventListener('keydown',e=>{if(e.key==='Escape')rowMenu.hidden=true;});$('piece-scroll').addEventListener('scroll',()=>rowMenu.hidden=true,{passive:true});
 function genderBlock(sex,body,column=0){const block=make('div');block.style.setProperty('--column',column);block.className='gender-block';block.classList.toggle('missing-race-slot',body.classList.contains('missing-race-assets'));block.dataset.gender=sex;block.append(body);return block;}
 function appendRow(row,index,fragment){
   const cacheKey=$('race').value+'|'+row.rowId;
   if(rowCache.has(cacheKey)){const cached=rowCache.get(cacheKey);rowCache.delete(cacheKey);rowCache.set(cacheKey,cached);cached.dataset.index=String(index);cached.style.height=(prefixes[index+1]-prefixes[index])+'px';fragment.append(cached);return;}
   const tr=make('tr'),name=make('th');tr.dataset.index=String(index);tr.dataset.rowId=row.rowId;tr.className='family-row';tr.style.height=(prefixes[index+1]-prefixes[index])+'px';name.scope='row';name.className='family-cell';familyActions(name,row,'both');name.append(make('span',row.name),commentDots('family',row.rowId));tr.append(name);
   for(const sex of ['m','f']){const handle=make('button',sex.toUpperCase());handle.type='button';handle.className='gender-handle';handle.setAttribute('aria-label','Move '+(sex==='m'?'Male':'Female')+' group');familyActions(handle,row,sex);tr.append(handle);}
   for(const sex of ['m','f']){const variants=Math.max(1,...columns.map(slot=>row.parts.filter(p=>p.gender===sex&&slotKey(p.part)===slot).length));tr.style.setProperty('--'+sex+'-height',variants*(pieceHeight+2)+'px');}
   for(const slot of columns){const td=make('td'),pair=make('div');pair.className='gender-pair';
    for(const sex of ['m','f']){const assets=make('div');assets.className='gender-assets '+(sex==='m'?'male-assets':'female-assets');wireDrop(assets,row.rowId,slot,sex);
     const checksRace=code=>code!=='da'&&!(code==='fa'&&sex==='m');
     const missingRaces=!checksRace($('race').value)?[]:catalogue.races.filter(r=>checksRace(r.code)&&r.code!==$('race').value&&!row.available.some(p=>p.race===r.code&&p.gender===sex&&slotKey(p.part)===slot));
     if(row.parts.some(p=>p.gender===sex&&slotKey(p.part)===slot)&&missingRaces.length)assets.classList.add('missing-race-assets');
     for(const p of row.parts.filter(p=>p.gender===sex&&slotKey(p.part)===slot)){
      const button=make('button');button.type='button';button.className='piece';button.classList.toggle('shared-match',relatedPaths.has(p.cdf));button.piece=p;button.dataset.path=p.cdf;button.setAttribute('aria-label',slotNames[slot]+': '+p.family+' ('+(sex==='m'?'Male':'Female')+')');button.title=p.family+'\n'+p.itemNames+'\n'+p.cdf.split(/[\\/]/).pop()+(!pieceImages[pathKey(p)]?'\nThumbnail not generated yet. Use Generate pieces.':'');
      if(missingRaces.length)button.title+='\nMissing races ('+(sex==='m'?'Male':'Female')+'): '+missingRaces.map(r=>r.name).join(', ');
      button.title+='\nEdit mode: drag here or to another sorter window to swap. Shift-drop adds a separate variant.';button.title+=(p.plan?'\nSource: '+p.plan.SourceToken+'\nPlanned: '+p.plan.PlannedName:'');if(p.plan){button.title+='\n'+commentHint('asset',p.plan.AssetId);button.append(commentDots('asset',p.plan.AssetId));}button.onclick=()=>focusPiece(p);button.ondragstart=e=>{if(!$('organize-mode').checked||!p.plan||sessionPending){e.preventDefault();return;}writeDrag(e.dataTransfer,{kind:'piece',rowId:p.rowId,assetId:p.plan.AssetId,slot:slotKey(p.part),gender:sex});};button.ondragend=()=>{dragged=null;document.querySelectorAll('.drop-target,.drop-before,.drop-after').forEach(n=>n.classList.remove('drop-target','drop-before','drop-after'));};button.oncontextmenu=e=>showPieceMenu(e,p);bindAssetTooltip(button,button.title);assets.append(button);
     }
     if(!assets.children.length){
      const others=!checksRace($('race').value)?[]:row.available.filter(p=>checksRace(p.race)&&p.gender===sex&&slotKey(p.part)===slot&&p.race!==$('race').value);
      if(others.length){
       const raceName=code=>catalogue.races.find(r=>r.code===code)?.name||code;
       const availableRaces=[...new Set(others.map(p=>raceName(p.race)))];
       const placeholder=make('button','Other races');placeholder.type='button';placeholder.className='missing-piece';placeholder.piece=others[0];assets.classList.add('missing-race-assets');
       const title=slotNames[slot]+' is missing for '+raceName($('race').value)+' ('+(sex==='m'?'Male':'Female')+').\nAvailable races: '+availableRaces.join(', ')+'\n'+others.map(p=>raceName(p.race)+': '+p.cdf+(p.plan?'\nSource: '+p.plan.SourceToken+'\nPlanned: '+p.plan.PlannedName+'\n'+commentHint('asset',p.plan.AssetId):'')).join('\n')+'\nExample details from '+raceName(others[0].race)+':';
       placeholder.setAttribute('aria-label',slotNames[slot]+' missing for '+raceName($('race').value)+' ('+(sex==='m'?'Male':'Female')+'); available: '+availableRaces.join(', '));
       placeholder.onclick=()=>{focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();status(slotNames[slot]+' is missing for '+raceName($('race').value)+'. Available: '+availableRaces.join(', '));};
       bindAssetTooltip(placeholder,title);assets.append(placeholder);
      }
     }
     pair.append(genderBlock(sex,assets,columns.indexOf(slot)+1));
    }td.append(pair);tr.append(td);
   }rowCache.set(cacheKey,tr);fragment.append(tr);
 }
 function sizes(){
  const header=$('piece-head').querySelector('[data-slot-head]');
  stacked=false;$('piece-grid').classList.remove('gender-stacked');
  pieceHeight=Math.max(32,Math.min(iconSize,Math.floor((header?.getBoundingClientRect().width||86)-6)));
  $('piece-grid').style.setProperty('--piece-height',pieceHeight+'px');
  prefixes=[0];
  for(let i=0;i<matches.length;i++){
   const heights=['m','f'].map(sex=>Math.max(1,...columns.map(slot=>matches[i].parts.filter(p=>p.gender===sex&&slotKey(p.part)===slot).length))*(pieceHeight+2)+6);
   prefixes.push(prefixes[i]+(stacked?heights[0]+heights[1]+2:Math.max(...heights)));
  }
 }
 function indexAt(offset){
  let low=0,high=matches.length;
  while(low<high){const middle=(low+high)>>1;if(prefixes[middle+1]<=offset)low=middle+1;else high=middle;}
  return Math.min(low,Math.max(0,matches.length-1));
 }
 function spacer(height){
  const row=make('tr'),cell=make('td');row.className='virtual-spacer';row.setAttribute('aria-hidden','true');cell.colSpan=columns.length+1;cell.style.height=Math.max(0,height)+'px';row.append(cell);return row;
 }
 function renderRows(){
  const scroll=$('piece-scroll'),top=Math.max(0,scroll.scrollTop-$('piece-head').getBoundingClientRect().height),bottom=top+scroll.clientHeight;
  // Reserve the whole filtered list. A thumb jump prepares enough 500-row
  // batches to cover its destination without changing the scrollbar range.
  const required=Math.min(matches.length,indexAt(bottom)+7);
  if(required>loaded)loaded=Math.min(matches.length,Math.ceil(required/500)*500);
  const start=Math.max(0,indexAt(top)-6),end=Math.min(loaded,indexAt(bottom)+7);
  const key=[tableGeneration,loaded,start,end,pieceHeight,stacked].join(':');if(key===rangeKey)return;rangeKey=key;
  // Reparenting a focused button makes Chromium scroll it back into view.
  // Transfer focus before moving cached rows, never refocus a selected piece on scroll.
  if($('piece-list').contains(document.activeElement))scroll.focus({preventScroll:true});
  const fragment=document.createDocumentFragment();fragment.append(spacer(prefixes[start]||0));
  for(let i=start;i<end;i++)appendRow(matches[i],i,fragment);
  fragment.append(spacer((prefixes[matches.length]||0)-(prefixes[end]||0)));
  thumbnails.release($('piece-list'));$('piece-list').replaceChildren(fragment);scroll.dataset.loaded=String(loaded);updateButtons();
  // Retain a bounded window of real row/image nodes rather than recreating
  // decoded images on every scroll tick.
  for(const [key,row] of rowCache){if(rowCache.size<=64)break;if(!row.isConnected&&!row.contains(document.activeElement)){row.querySelectorAll('.piece,.missing-piece').forEach(b=>ownershipObserver.unobserve(b));rowCache.delete(key);}}
 }
 function scheduleRows(){if(scrollFrame)return;scrollFrame=requestAnimationFrame(()=>{scrollFrame=0;renderRows();});}
 function scrollAnchor(){
  const scroll=$('piece-scroll'),index=indexAt(Math.max(0,scroll.scrollTop-$('piece-head').getBoundingClientRect().height));
  return {rowId:matches[index]?.rowId,name:matches[index]?.name,index,within:scroll.scrollTop-$('piece-head').getBoundingClientRect().height-(prefixes[index]||0),left:scroll.scrollLeft,loaded};
 }
 function filter(anchor){
  const words=$('piece-search').value.toLowerCase().trim().split(/\s+/).filter(Boolean),slot=$('slot-filter').value;
  matches=families.filter(row=>(!relatedFilter||relatedFamilies?.has(row.name))&&(!slot||[...row.parts,...row.available].some(p=>slotKey(p.part)===slot))&&words.every(w=>(row.name+' '+[...row.parts,...row.available].map(p=>p.itemNames+' '+p.cdf).join(' ')).toLowerCase().includes(w)));
  const retain=Number.isInteger(anchor?.index);let index=retain?matches.findIndex(row=>row.name===anchor.name):0;
  if(index<0)index=Math.min(anchor.index,Math.max(0,matches.length-1));
  // Keep 500-result preparation batches, with the full height reserved from the start.
  tableGeneration++;rangeKey='';thumbnails.reset();loaded=Math.min(matches.length,retain?Math.max(500,Math.ceil(Math.max(index+1,anchor.loaded)/500)*500):500);if($('piece-list').contains(document.activeElement))$('piece-scroll').focus({preventScroll:true});$('piece-list').replaceChildren();$('piece-scroll').scrollTop=0;$('piece-count').textContent=matches.length+' families';sizes();renderRows();
  if(retain){$('piece-scroll').scrollTop=(prefixes[index]||0)+$('piece-head').getBoundingClientRect().height+Math.min(anchor.within,Math.max(0,(prefixes[index+1]||0)-(prefixes[index]||0)-1));$('piece-scroll').scrollLeft=anchor.left;renderRows();}
 }
 function pump(){
  if(active)return;
  if(!queuedSet){updateButtons();return;}
  active={parts:queuedSet,requestId:String(++nextId),context:context(),fit:queuedFit};queuedSet=null;queuedFit=false;$('render-progress').value=0;
  status('Updating Blender viewport: 0 / 1 processed');updateButtons();
  window.chrome.webview.postMessage({kind:'renderPreview',requestId:active.requestId,context:active.context,single:false,fit:active.fit,parts:active.parts.map(p=>({part:p.part,cdf:p.cdf}))});
 }
 function sessionCommand(kind,message={},expected=revision){if(sessionPending)return;sessionPending=true;pendingRequest={id:String(++commandNumber),kind};updateButtons();window.chrome.webview.postMessage({kind,revision:expected,requestId:pendingRequest.id,...message});status(kind==='saveSession'?'Saving changes...':'Updating session...');}
 function sendOrganization(message,expected=revision){sessionCommand('organize',message,expected);}
 function wireDrop(cell,rowId,slot,sex){
  cell.ondragover=e=>{if($('organize-mode').checked&&!sessionPending&&(!dragged||dragged.slot===slot&&dragged.gender===sex)&&isDrag(e.dataTransfer,'piece')){e.preventDefault();e.dataTransfer.dropEffect='move';cell.classList.add('drop-target');}};
  cell.ondragleave=()=>cell.classList.remove('drop-target');
  cell.ondrop=e=>{e.preventDefault();cell.classList.remove('drop-target','drop-before','drop-after');if(!$('organize-mode').checked||sessionPending)return;try{const source=readDrag(e.dataTransfer,'piece');if(source.slot!==slot||source.gender!==sex)throw Error('Move pieces within the same equipment slot and gender.');sendOrganization({...dragStamp(source),operation:e.shiftKey?'moveVariant':'movePiece',rowId:source.rowId,assetId:source.assetId,targetRowId:rowId,swap:true,gender:sex});}catch(error){status(error.message);}};
 }
 function edit(operation){
  if(operation==='renamePiece'&&!focused?.plan)return;if(operation==='renameSet'&&!focusedRow)return;
  editRevision=revision;editOperation=operation;editTarget={rowId:operation==='renameSet'?focusedRow.rowId:focused?.rowId||'',assetId:focused?.plan?.AssetId,gender:operation==='renameSet'?focusedRow.gender:focused?.gender};const name=operation==='createSet'?'':operation==='renameSet'?focusedRow.name:focused.plan.Family;
  const split=name.match(/^(.*?)([0-9]+[a-z]?)$/i);$('edit-family').value=split?split[1]:name;$('edit-index').value=split?split[2]:'';$('edit-swap').checked=false;
  $('edit-title').textContent=operation==='createSet'?'New family':operation==='renameSet'?'Rename / reindex '+(focusedRow.gender==='both'?'whole':focusedRow.gender==='m'?'Male':'Female')+' set':'Rename / move one piece';
  $('edit-source').textContent=operation==='renamePiece'?'Original: '+focused.plan.SourceToken+' | Current plan: '+focused.plan.PlannedName:operation==='renameSet'?'Current set: '+name:'';
  $('edit-error').textContent='';$('asset-editor').showModal();
 }
 async function refreshOrganization(){
  const reload=++reloadNumber;const response=await fetch('data?view=sorter&race='+encodeURIComponent($('race').value));if(!response.ok)throw Error('Could not reload asset plans.');const data=await response.json(),anchor=scrollAnchor();if(reload!==reloadNumber)return;
  catalogue=data.catalogue;names=data.names;assetNames=data.assetNames||{};chrOwners=data.chrOwners||[];comments=data.comments||{};session=data.session||{dirty:false,canUndo:false,canRedo:false};sessionPending=false;assetPlan=data.assetPlan||[];revision=data.revision;Object.assign(pieceImages,data.pieceImages||{});indexPlans();collect();
  const all=families.flatMap(r=>r.parts);for(const [slot,p] of selected){const current=all.find(n=>n.cdf===p.cdf);if(current)selected.set(slot,current);else selected.delete(slot);}
  if(focused)focused=all.find(p=>p.cdf===focused.cdf)||null;if(focused)focusedRow={rowId:focused.rowId,name:focused.family,gender:focused.gender};else if(focusedRow){const row=families.find(r=>r.rowId===focusedRow.rowId);focusedRow=row?{...focusedRow,name:row.name}:null;}
  selectionChanged();filter(anchor);if(relatedFilter)loadSharedFamilies();if($('asset-editor').open&&editRevision!==revision)$('edit-error').textContent='The session changed. Your draft is kept; cancel and reopen before saving.';if($('comment-editor').open&&commentSubject){if(JSON.stringify(annotation(commentSubject.kind,commentSubject.id))===commentSubject.original)commentSubject.revision=revision;else $('comment-error').textContent='This comment changed in another window. Your draft is kept; cancel and reopen before saving.';}status(session.dirty?'Session updated. Use Save changes to keep these edits.':'Saved checkpoint loaded.');
 }
 function requestChanges(){if(changesLoading)return;changesLoading=true;window.chrome.webview.postMessage({kind:'getChanges',...(changeBefore?{before:changeBefore}:{})});}
 function appendChanges(changes){
  changesLoading=false;
  for(const change of changes){
   const before=JSON.parse(change.Before),after=JSON.parse(change.After),row=make('div');row.className='change-record';
   const label=change.Kind==='asset'?(before?.SourceToken||after?.SourceToken):(before?.Family||after?.Family);
   const sex=after?.Gender||before?.Gender;row.append(make('strong',change.Kind+': '+(sex?(sex==='m'?'Male':'Female')+' - ':'')+label));row.append(make('p',(before?.PlannedName||before?.Family||'(new)')+' -> '+(after?.PlannedName||after?.Family||'(removed)')));
   row.append(make('small',change.CreatedUtc));$('changes-list').append(row);changeBefore=change.Sequence;
  }
  if(!changes.length){changeBefore=0;if(!$('changes-list').children.length)$('changes-list').textContent='No saved changes yet.';}
 }
 $('session-save').onclick=()=>sessionCommand('saveSession');$('session-reset').onclick=()=>sessionCommand('resetSession');$('session-undo').onclick=()=>sessionCommand('undoSession');$('session-redo').onclick=()=>sessionCommand('redoSession');
 $('comment-cancel').onclick=()=>$('comment-editor').close();$('comment-form').onsubmit=e=>{e.preventDefault();if(!commentSubject||sessionPending)return;commentPending=true;sessionCommand('comment',{subjectKind:commentSubject.kind,subjectId:commentSubject.id,note:$('comment-note').value,action:$('comment-action').value},commentSubject.revision);};
 $('organize-mode').onchange=()=>{$('organize-tools').hidden=!$('organize-mode').checked;updateButtons();};
 $('edit-set').onclick=()=>edit('renameSet');$('edit-piece').onclick=()=>edit('renamePiece');$('new-family').onclick=()=>edit('createSet');$('edit-cancel').onclick=()=>$('asset-editor').close();
 $('asset-edit-form').onsubmit=e=>{e.preventDefault();sendOrganization({operation:editOperation,rowId:editTarget.rowId,assetId:editTarget.assetId,gender:editTarget.gender,name:$('edit-family').value.trim()+$('edit-index').value.trim(),swap:$('edit-swap').checked},editRevision);};
 $('show-changes').onclick=()=>{window.chrome.webview.postMessage({kind:'getSessionHistory'});$('changes-list').replaceChildren();$('changes-dialog').showModal();};$('close-changes').onclick=()=>$('changes-dialog').close();
 $('changes-list').onscroll=()=>{const list=$('changes-list');if(changeBefore&&list.scrollTop+list.clientHeight>=list.scrollHeight-100)requestChanges();};
 window.chrome.webview.addEventListener('message',event=>{
  const m=event.data;
  if(m.kind==='sharedFamilies'){
   if(!relatedFilter)return;if(m.revision!==revision){loadSharedFamilies();return;}
   relatedFamilies=new Set(m.matches.Families);relatedPaths=new Set(m.matches.Paths);rowCache.clear();
   sharedBanner.replaceChildren(make('span',(relatedFilter.includeDiffuse?'Same CHR + diffuse: ':'Same CHR: ')+m.matches.Source.Chr+(relatedFilter.includeDiffuse?' / '+m.matches.Source.Diffuse:'')+' - '+relatedFamilies.size+' families, including the source. Matching pieces are outlined.'));
   const clear=make('button','Show all families');clear.onclick=()=>{relatedFilter=null;relatedFamilies=null;relatedPaths.clear();rowCache.clear();sharedBanner.hidden=true;filter();};sharedBanner.append(clear);filter();return;
  }
  if(m.kind==='sharedFamiliesError'){sharedBanner.textContent=m.message;status(m.message);return;}
  if(m.kind==='assetHoverDetails'){
   if(m.revision&&m.revision!==revision)return;
   const buttons=modelRequests.get(m.cdf);modelRequests.delete(m.cdf);if(assetReplies.size>=2000)assetReplies.delete(assetReplies.keys().next().value);assetReplies.set(m.cdf,m);
   if(buttons)for(const button of buttons)if(button.isConnected)applyAssetDetails(button,m);
   return;
  }
  if(m.kind==='sessionCommandAccepted'&&pendingRequest?.id===m.requestId){if(m.command==='comment'){$('comment-editor').close();commentPending=false;}if(m.command==='organize'&&$('asset-editor').open)$('asset-editor').close();pendingRequest=null;return;}
  if(m.kind==='organizationUpdated'){refreshOrganization().catch(error=>status(error.message));return;}
  if(m.kind==='organizationError'){sessionPending=false;commentPending=false;pendingRequest=null;updateButtons();$('edit-error').textContent=m.message;$('comment-error').textContent=m.message;status(m.message);return;}
  if(m.kind==='sessionHistory'){$('changes-list').replaceChildren();for(const entry of m.entries){const row=make('div');row.className='change-record';row.append(make('strong',entry.Description),make('small',new Date(entry.CreatedUtc).toLocaleString()));$('changes-list').append(row);}if(!m.entries.length)$('changes-list').textContent='No edits since the last save point.';return;}
  if(m.kind==='changes'){appendChanges(m.changes);return;}
  if(m.kind==='pieceCacheUpdated'){fetch('piece-images').then(r=>r.json()).then(index=>{Object.assign(pieceImages,index);updateButtons();}).catch(()=>status('Could not refresh the piece thumbnail list.'));return;}
  if(!active||(m.requestId&&m.requestId!==active.requestId))return;
  if(m.kind==='previewProgress'){$('render-progress').max=Math.max(1,m.total);$('render-progress').value=m.processed;status(m.processed+' / '+m.total+' processed');return;}
  if(m.kind!=='previewReady'&&m.kind!=='previewError')return;
  const finished=active;active=null;
  if(m.kind==='previewReady'){
   // An empty selection has no assembled preview, even if a previous render
   // was already running when the last piece was removed.
   if(selected.size){
    assembled=new Map(m.hasGeometry===false?[]:finished.parts.map(p=>[slotKey(p.part),p.cdf]));nativeReady=m.hasGeometry!==false&&finished.parts.length>0;$('viewport-empty').textContent=m.hasGeometry===false?'No previewable geometry. Check the asset warnings below.':'Select pieces to view the set.';selectionChanged();
   }
   status(m.warnings?.length?'Preview with warnings: '+m.warnings.join(' '):'Preview ready.');
  }else status(m.message);
  updateButtons();pump();scheduleLayout();
 });
 // Only layout crosses the bridge. Mouse input and drawing stay in Blender.
 function scheduleLayout(){
  if(layoutFrame)return;
  layoutFrame=requestAnimationFrame(()=>{
   layoutFrame=0;const rect=$('native-viewport').getBoundingClientRect();
   const visible=nativeReady&&selected.size>0&&!document.querySelector('dialog[open]')&&!document.hidden;
   $('viewport-empty').hidden=visible;
   window.chrome.webview.postMessage({kind:'viewportLayout',x:rect.x,y:rect.y,width:rect.width,height:rect.height,pageWidth:window.innerWidth,visible:!!visible});
  });
 }
 const viewportObserver=new ResizeObserver(scheduleLayout);viewportObserver.observe($('native-viewport'));
 const dialogObserver=new MutationObserver(scheduleLayout);for(const dialog of document.querySelectorAll('dialog'))dialogObserver.observe(dialog,{attributes:true,attributeFilter:['open']});
 window.addEventListener('resize',scheduleLayout);document.addEventListener('visibilitychange',scheduleLayout);
 function changeContext(){
  const anchor=scrollAnchor();clearTimeout(autoTimer);selected.clear();assembled.clear();nativeReady=false;focused=null;queuedSet=null;collect();selectionChanged();filter(anchor);if(relatedFilter)loadSharedFamilies();scheduleAutoRefresh();
 }
 $('race').onchange=()=>{clearTimeout(autoTimer);selected.clear();assembled.clear();nativeReady=false;focused=null;queuedSet=null;refreshOrganization().then(()=>scheduleAutoRefresh()).catch(error=>status(error.message));};
 for(const [id,value] of [['gender-male','m'],['gender-female','f']])$(id).onclick=()=>{
  if(value===gender)return;gender=value;$('gender-male').setAttribute('aria-pressed',String(gender==='m'));$('gender-female').setAttribute('aria-pressed',String(gender==='f'));changeContext();
 };
 let timer;$('piece-search').oninput=()=>{clearTimeout(timer);$('clear-pieces').hidden=!$('piece-search').value;timer=setTimeout(filter,150);};
 $('clear-pieces').onclick=()=>{clearTimeout(timer);$('piece-search').value='';$('clear-pieces').hidden=true;filter();$('piece-search').focus();};
 $('slot-filter').onchange=filter;
 $('icon-size').oninput=()=>{const anchor=scrollAnchor();iconSize=Number($('icon-size').value);$('icon-size-value').textContent=iconSize+' px';try{localStorage.setItem('mist.armour.iconSize',String(iconSize));}catch{}ownershipObserver.disconnect();rowCache.clear();filter(anchor);scheduleLayout();};
 $('piece-scroll').addEventListener('scroll',scheduleRows,{passive:true});
 const sizeObserver=new ResizeObserver(()=>{
  const width=$('piece-scroll').clientWidth;if(Math.abs(width-lastWidth)<1){scheduleRows();return;}lastWidth=width;
  const scroll=$('piece-scroll'),anchor=indexAt(scroll.scrollTop),within=scroll.scrollTop-(prefixes[anchor]||0);
  ownershipObserver.disconnect();rowCache.clear();sizes();rangeKey='';scroll.scrollTop=(prefixes[anchor]||0)+Math.min(within,(prefixes[anchor+1]||0)-(prefixes[anchor]||0));scheduleRows();
 });sizeObserver.observe($('piece-scroll'));
 $('reset-view').onclick=()=>{clearTimeout(autoTimer);if(selected.size){queuedFit=true;queuedSet=[...selected.values()];pump();updateButtons();}};
 $('clear-set').onclick=()=>{clearTimeout(autoTimer);queuedSet=null;selected.clear();assembled.clear();nativeReady=false;selectionChanged();scheduleAutoRefresh();};
 $('cancel-render').onclick=()=>{clearTimeout(autoTimer);queuedSet=null;nativeReady=false;scheduleLayout();window.chrome.webview.postMessage({kind:'cancelPreview'});};
 collect();filter();selectionChanged();
 if(relatedFilter)loadSharedFamilies();
})().catch(error=>{document.getElementById('render-status').textContent='Could not load pieces: '+error.message;});
