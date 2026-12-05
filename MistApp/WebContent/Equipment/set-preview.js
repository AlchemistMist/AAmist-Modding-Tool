// Author: AAmistAI
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);
(async()=>{
 window.mistWebText?.apply();
 const $=id=>document.getElementById(id),make=(tag,text)=>{const n=document.createElement(tag);if(text!==undefined)n.textContent=text;return n;};
 const query=new URLSearchParams(location.search),initialRace=(query.get('relatedContext')||'nu_m').split('_')[0];
 let relatedFilter=query.has('relatedCdf')?{cdf:query.get('relatedCdf'),context:query.get('relatedContext'),family:query.get('relatedFamily'),includeDiffuse:query.get('relatedDiffuse')==='true'}:null;
 let relatedFamilies=null,relatedPaths=new Set();
 let iconSize=80;try{const saved=Number(localStorage.getItem('mist.armour.iconSize'));if(saved>=32&&saved<=128)iconSize=Math.round(saved/8)*8;}catch{}
 $('icon-size').value=String(iconSize);$('icon-size-value').textContent=iconSize+' px';
 let {liveFiles=false,catalogue,names,assetNames={},chrOwners=[],assetPlan=[],revision,pieceImages={},comments={},session={dirty:false,canUndo:false,canRedo:false}}=await fetch('data?view=sorter&race='+encodeURIComponent(initialRace)).then(r=>{
  if(!r.ok)throw Error(t("ArmourWeb.CatalogueReadFailed","Could not read the wearable catalogue."));
  return r.json();
 });
 if(liveFiles){
  window.mistPromptContext?.usePageMenu(t("ArmourWeb.ArmourContextMenu","Armour context"));
  document.body.classList.add('live-armour-layout');
  $('wearable-sidebar').hidden=false;
  $('texture-preview').hidden=false;
  $('texture-divider').hidden=false;
  $('wearable-filters').append(document.querySelector('.search-box'),$('race-filter-label'),$('slot-filter'),$('piece-count'));
  $('preview-feedback').append($('render-progress'),$('render-status'));
  document.querySelector('footer')?.remove();
  iconSize=80;
  $('live-file-tools').hidden=false;
  $('edit-mode-label').hidden=true;
  $('organize-mode').disabled=true;
  $('session-tools').hidden=true;
 }
 const sectionNames={sets:t("ArmourWeb.SetsFolder","Sets"),cosplay:t("ArmourWeb.CosplayFolder","Cosplay"),capes:t("ArmourWeb.CapesFolder","Capes"),loose:t("ArmourWeb.LooseFolder","Loose"),unsorted:t("ArmourWeb.UnsortedFolder","Unsorted")};
 let selectedFolder='';
 const folderButtons=new Map(),folderBranches=new Map();
 function rowFolders(row){
  const locations=new Set(['']),prefix='objects/characters/wearables/';
  for(const piece of row.available.concat(row.parts)){
   const cdf=piece.cdf.replaceAll('\\','/').toLowerCase();
   let path=(cdf.startsWith(prefix)?cdf.slice(prefix.length,cdf.lastIndexOf('/')):'')||row.folderId||'';
   while(path){locations.add(path);const end=path.lastIndexOf('/');path=end<0?'':path.slice(0,end);}
  }
  return locations;
 }
 function rebuildTree(){
  if(!liveFiles)return;
  const expanded=new Set([...folderBranches].filter(([,branch])=>branch.open).map(([path])=>path));
  folderButtons.clear();folderBranches.clear();
  const paths=new Set(families.flatMap(row=>[...row.folders]));
  if(!paths.has(selectedFolder))selectedFolder='';
  const children=new Map();
  for(const path of [...paths].sort((a,b)=>a.localeCompare(b,undefined,{numeric:true}))){
   if(!path)continue;
   const split=path.lastIndexOf('/'),parent=split<0?'':path.slice(0,split);
   if(!children.has(parent))children.set(parent,[]);
   children.get(parent).push(path);
  }
  function button(path){
   const control=make('button',path?(sectionNames[path]||path.split('/').pop()):t("ArmourWeb.WearablesRoot","Wearables"));
   control.type='button';control.className='folder-choice';control.title=path||t("ArmourWeb.AllWearableFolders","All wearable folders");
   control.onclick=e=>{e.preventDefault();selectedFolder=path;if(folderBranches.has(path))folderBranches.get(path).open=true;filter();};
   folderButtons.set(path,control);
   return control;
  }
  function draw(parent){
   const list=make('ul');
   for(const path of children.get(parent)||[]){
    const item=make('li'),control=button(path);
    if(children.has(path)){
     const branch=make('details'),summary=make('summary');summary.append(control);branch.append(summary,draw(path));item.append(branch);
     branch.open=expanded.has(path);folderBranches.set(path,branch);
    }else item.append(control);
    list.append(item);
   }
   return list;
  }
  $('wearable-folders').replaceChildren(button(''),draw(''));
 }
 function updateFolderMatches(rows,searching){
  if(!liveFiles)return;
  const counts=new Map();
  for(const row of rows)for(const path of row.folders)counts.set(path,(counts.get(path)||0)+1);
  for(const [path,button] of folderButtons){
   const count=counts.get(path)||0;
   button.classList.toggle('folder-no-matches',!count);
   button.setAttribute('aria-pressed',String(path===selectedFolder));
   button.setAttribute('aria-label',t("ArmourWeb.MatchingFamiliesInFolder","{0} ({1} matching families)",button.textContent,count));
   if(searching&&count&&folderBranches.has(path))folderBranches.get(path).open=true;
  }
 }
 const slotNames={hm:t("ArmourWeb.HeadSlot","Head"),ar:t("ArmourWeb.ChestSlot","Chest"),gv:t("ArmourWeb.GlovesSlot","Gloves"),pt:t("ArmourWeb.LegsSlot","Legs"),bo:t("ArmourWeb.FeetSlot","Feet"),cp:t("ArmourWeb.CapeSlot","Cape"),sh:t("ArmourWeb.ShouldersSlot","Shoulders"),ac:t("ArmourWeb.AccessorySlot","Accessory"),eb:t("ArmourWeb.ElbowsSlot","Elbows")},slotKey=p=>p==='bt'?'bo':p;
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
  relatedFamilies=null;sharedBanner.hidden=false;sharedBanner.textContent=relatedFilter.includeDiffuse?t("ArmourWeb.FindingSharedChrAndDiffuse","Finding families with the same CHR and diffuse..."):t("ArmourWeb.FindingSharedChr","Finding families with the same CHR...");filter();
  window.chrome.webview.postMessage({kind:'findSharedFamilies',...relatedFilter,revision});
 }
 const modelRequests=new Map(),assetReplies=new Map();
 const ownershipObserver=new IntersectionObserver(entries=>{for(const entry of entries)if(entry.isIntersecting){ownershipObserver.unobserve(entry.target);requestModel(entry.target);}},{root:$('piece-scroll'),rootMargin:'100px 0px'});
 const compactStatuses={
  "linked":t("ArmourWeb.CompactStatusLinked","linked"),
  "needs review":t("ArmourWeb.CompactStatusNeedsReview","needs review"),
  "unlinked":t("ArmourWeb.CompactStatusUnlinked","unlinked"),
  "unavailable":t("ArmourWeb.CompactStatusUnavailable","unavailable")
 };
 const compactStatus=code=>Object.hasOwn(compactStatuses,code)?compactStatuses[code]:code;
 const genderBadge=sex=>sex==='m'?t("ArmourWeb.MaleBadge","M"):t("ArmourWeb.FemaleBadge","F");
 function applyAssetDetails(button,m){
  button.hoverText=button.modelTitle+(button.piece.blank?'\n'+t("ArmourWeb.BlankCdfTooltip","Blank CDF: no model or thumbnail."):'\n'+t("ArmourWeb.ModelLinksTooltip","CHR: {0}\nDiffuse: {1}",m.reference.Chr,m.reference.Diffuse))+(m.owner?'\n'+t("ArmourWeb.PlanOwnerTooltip","CHR owner (planned): {0} / {1}",m.owner.Family,m.owner.PlannedFileName):'');
  if(m.compact){
   const primary=m.compact.PrimaryId;
   const others=(primary==null?m.compact.Rows?.map(row=>row.Id):m.compact.SecondaryIds)||[];
   const statusText=compactStatus(m.compact.Status);
   const link=primary==null?statusText+(others.length?' ('+others.join(', ')+')':''):primary+(others.length?t("ArmourWeb.CompactSecondaryTooltip"," (secondary: {0})",others.join(', ')):'')+(m.compact.Status!=='linked'?' - '+statusText:'');
   button.hoverText+='\n'+t("ArmourWeb.CompactTooltipLine","Compact: {0}",link);
  }
  button.querySelector('.ownership-mark')?.remove();
  if(m.ownership&&button.classList.contains('piece')){
   const chr=!!m.ownership.ChrOwner,diffuse=!!m.ownership.DiffuseOwner;
   if(chr||diffuse){const mark=make('span');mark.className='ownership-mark '+(chr&&diffuse?'both':chr?'chr':'diffuse');const label=chr&&diffuse?t("ArmourWeb.ChrAndDiffuseOwner","CHR + diffuse owner"):chr?t("ArmourWeb.ChrOnlyOwner","CHR owner only"):t("ArmourWeb.DiffuseOnlyOwner","Diffuse owner only");mark.title=label;mark.setAttribute('aria-label',label);button.append(mark);button.hoverText+='\n'+label;}
  }
  if(tooltipButton===button&&!assetTooltip.hidden){assetTooltip.textContent=button.hoverText;positionAssetTooltip();}
 }
 function bindAssetTooltip(button,title){button.modelTitle=title;button.hoverText=title+'\n'+t("ArmourWeb.ReadingCdfTooltip","CHR: Reading CDF...");button.removeAttribute('title');button.setAttribute('aria-describedby','asset-tooltip');button.onmouseenter=event=>showAssetTooltip(button,event);button.onmouseleave=leaveAssetTooltip;button.onfocus=()=>showAssetTooltip(button);button.onblur=hideAssetTooltip;if(assetReplies.has(button.piece.cdf)){const details=assetReplies.get(button.piece.cdf);applyAssetDetails(button,details);if(liveFiles&&details.thumbnail&&button.classList.contains('piece'))pieceImages[pathKey(button.piece)]=details.thumbnail;}else ownershipObserver.observe(button);}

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
 let stagedPaths=new Map(),gridDraftPending=false,reindexIntent=null,catalogueRace=initialRace,draftPreviewTicket=0;
 async function showDraftPiece(cdf){
  const race=cdf.split(/[\\/]/).at(-1)?.match(/^([a-z]{2})_[mf]_/i)?.[1]?.toLowerCase().replace(/^wb$/,'wa');
  if(!catalogue.races.some(entry=>entry.code===race)){status(t("ArmourWeb.DraftRaceUnknown","This draft CDF has no recognised race."));return;}
  const ticket=++draftPreviewTicket;
  clearTimeout(autoTimer);queuedSet=null;queuedFit=false;selected.clear();assembled.clear();nativeReady=false;
  focused=null;focusedRow=null;
  $('race').value=race;
  selectionChanged();
  try{
   if(catalogueRace!==race)await refreshOrganization();
   if(ticket!==draftPreviewTicket)return;
   const piece=families.flatMap(row=>row.parts).find(p=>p.cdf.toLowerCase()===cdf.toLowerCase());
   if(!piece){status(t("ArmourWeb.DraftSourceNoLongerListed","This draft source is no longer in the wearable list. Refresh files and check the draft."));return;}
   queuedFit=!piece.blank;
   focusPiece(piece);
  }catch(error){if(ticket===draftPreviewTicket)status(t("ArmourWeb.DraftPreviewFailed","Could not preview draft source: {0}",error.message));}
 }
 const gridDrags=()=>liveFiles&&$('draft-grid-mode').checked&&!gridDraftPending;
 const rowPiece=row=>row.parts[0]||row.available[0];
 function plannedOrderName(row){
  const paths=new Set([...row.parts,...row.available].map(piece=>piece.cdf));
  if(!paths.size)return row.name;
  const names=new Set();
  for(const path of paths){
   const target=stagedPaths.get(path);
   if(!target||target.slice(0,target.lastIndexOf('/'))!==path.slice(0,path.lastIndexOf('/')))return row.name;
   const name=target.split('/').at(-1)?.match(/^[a-z]{2}_[mf]_[a-z]{2}_(.+)\.cdf$/i)?.[1];
   if(!name)return row.name;
   names.add(name);
  }
  return names.size===1?[...names][0]:row.name;
 }
 function stageGrid(kind,sourceCdf,targetCdf,expected=revision){
  if(gridDraftPending||!sourceCdf||!targetCdf||sourceCdf===targetCdf)return;
  if(expected!==revision){status(t("ArmourWeb.WearableListChanged","The wearable list changed. Try the edit again."));return;}
  gridDraftPending=true;updateButtons();
  status(t("ArmourWeb.StagingDraftMoves","Staging draft moves..."));
  window.chrome.webview.postMessage({kind,sourceCdf,targetCdf,revision:expected});
 }
 function openReindex(row){
  if(gridDraftPending)return;
  const number=/(.*?)[0-9]+[a-z]?$/i,prefix=row.name.match(number)?.[1]?.toLowerCase();
  const choices=prefix==null?[]:families.filter(r=>r.rowId!==row.rowId&&r.folderId===row.folderId&&
    r.name.match(number)?.[1]?.toLowerCase()===prefix&&rowPiece(r));
  const source=rowPiece(row);
  if(!source||!choices.length){status(t("ArmourWeb.NoOtherNumberedSet","No other numbered set in this family can be reordered."));return;}
  reindexIntent={cdf:source.cdf,revision};
  $('live-reindex-source').textContent=row.name+' ('+row.folderName+')';
  $('live-reindex-target').replaceChildren(...choices.map(r=>new Option(r.name,rowPiece(r).cdf)));
  $('live-reindex-dialog').showModal();
 }
 let textureCdf=null,textureSequence=0,mapsRequest=0,imageRequest=0,uvRequest=0,maps=[],textureBitmap=null,uvEdges=[];
 function drawTexture(){
  const canvas=$('texture-canvas');
  canvas.hidden=!textureBitmap;
  if(!textureBitmap)return;
  canvas.width=textureBitmap.naturalWidth;canvas.height=textureBitmap.naturalHeight;
  const draw=canvas.getContext('2d');draw.drawImage(textureBitmap,0,0);
  if(!$('texture-uv').checked||!uvEdges.length)return;
  draw.strokeStyle=getComputedStyle(document.documentElement).getPropertyValue('--Accent').trim();draw.lineWidth=Math.max(1,canvas.width/1024);
  draw.beginPath();
  for(const [start,end] of uvEdges){
   draw.moveTo(start[0]*canvas.width,(1-start[1])*canvas.height);
   draw.lineTo(end[0]*canvas.width,(1-end[1])*canvas.height);
  }
  draw.stroke();
 }
 function updatePieceInfo(){
  if(!liveFiles)return;
  const rows=$('piece-info-rows');rows.replaceChildren();
  const add=(label,value)=>{if(value==null||value==='')return;const row=make('tr');const key=make('th',label);key.scope='row';row.append(key,make('td',String(value)));rows.append(row);};
  if(!focused){add(t("ArmourWeb.PieceInformationField","Piece"),t("ArmourWeb.SelectPieceForInformation","Select a wearable piece."));return;}
  const details=assetReplies.get(focused.cdf);
  add(t("ArmourWeb.FamilyInformationField","Family"),focused.family);add(t("ArmourWeb.GenderInformationField","Gender"),focused.gender==='f'?t("CommonWeb.Female","Female"):t("CommonWeb.Male","Male"));add(t("ArmourWeb.SlotInformationField","Slot"),slotNames[slotKey(focused.part)]);
  add('CDF',focused.cdf);add(t("ArmourWeb.PrimaryCompactIdentifierField","Primary Compact ID"),focused.compact?.primaryId);add(t("ArmourWeb.SecondaryCompactIdentifiersField","Secondary Compact IDs"),focused.compact?.secondaryIds?.join(', '));add(t("ArmourWeb.CompactLinkStatusField","Link status"),compactStatus(focused.compact?.status));
  add(t("ArmourWeb.DraftDestinationField","Draft destination"),stagedPaths.get(focused.cdf));
  add('CHR',details?.reference?.Chr);add(t("ArmourWeb.DiffuseMapField","Diffuse"),details?.reference?.Diffuse);add(t("ArmourWeb.ThumbnailField","Thumbnail"),details?.thumbnail?.image);
  if(maps.length)add(t("ArmourWeb.TextureBindingsField","Texture bindings"),maps.length);
 }
 function updateTexturePiece(force=false){
  if(!liveFiles)return;
  const cdf=focused?.blank?null:focused?.cdf||null;
  if(force||cdf!==textureCdf){
   textureCdf=cdf;maps=[];textureBitmap=null;uvEdges=[];mapsRequest=++textureSequence;imageRequest=uvRequest=0;
   $('texture-map').replaceChildren();$('texture-map').disabled=$('texture-uv').disabled=true;drawTexture();
   $('texture-status').textContent=cdf?t("ArmourWeb.ReadingTextureBindings","Reading texture bindings..."):focused?.blank?t("ArmourWeb.BlankCdfHasNoTextures","Blank CDF has no textures."):t("ArmourWeb.SelectPieceForTexture","Select a wearable piece to see its textures.");
   if(cdf)window.chrome.webview.postMessage({kind:'textureMaps',requestId:mapsRequest,cdf});
  }
  updatePieceInfo();
 }
 function requestTextureImage(){
  const map=maps[$('texture-map').selectedIndex];if(!map||!textureCdf)return;
  textureBitmap=null;uvEdges=[];uvRequest=0;imageRequest=++textureSequence;$('texture-uv').disabled=true;drawTexture();
  $('texture-status').textContent=t("ArmourWeb.ReadingTexture","Reading texture...");
  window.chrome.webview.postMessage({kind:'textureImage',requestId:imageRequest,cdf:textureCdf,path:map.Path});
 }
 function requestUv(){
  const map=maps[$('texture-map').selectedIndex];
  uvRequest=0;uvEdges=[];drawTexture();
  if(!$('texture-uv').checked||!textureBitmap||!map)return;
  uvRequest=++textureSequence;$('texture-status').textContent=t("ArmourWeb.ReadingModelUvs","Reading model UVs...");
  window.chrome.webview.postMessage({kind:'textureUv',requestId:uvRequest,cdf:textureCdf,path:map.Path});
 }
 function textureReply(m){
  if(m.kind==='textureMaps'&&m.requestId===mapsRequest){
   if(m.error){$('texture-status').textContent=m.error;return;}
   maps=m.maps||[];
   $('texture-map').replaceChildren(...maps.map((map,i)=>new Option(map.Slot+' - '+map.Path.split('/').pop(),i)));
   $('texture-map').disabled=!maps.length;
   updatePieceInfo();
   if(maps.length)requestTextureImage();else $('texture-status').textContent=t("ArmourWeb.NoResolvedTextureMaps","No resolved texture maps for this piece.");
  }else if(m.kind==='textureImage'&&m.requestId===imageRequest){
   if(m.error){$('texture-status').textContent=m.error;return;}
   const image=new Image();
   image.onload=()=>{if(m.requestId!==imageRequest)return;textureBitmap=image;drawTexture();$('texture-status').textContent='';$('texture-uv').disabled=false;requestUv();};
   image.onerror=()=>{if(m.requestId===imageRequest)$('texture-status').textContent=t("ArmourWeb.TextureDisplayFailed","Could not display this texture.");};
   image.src=m.image;
  }else if(m.kind==='textureUv'&&m.requestId===uvRequest){
   if(m.error){$('texture-status').textContent=m.error;return;}
   uvEdges=m.edges||[];drawTexture();$('texture-status').textContent=uvEdges.length?'':t("ArmourWeb.NoUvEdges","No UV edges found for this map.");
  }
 }
 function status(text){
  $('render-status').textContent=text;$('render-status').title=text;
  if(liveFiles){
   const feedback=$('preview-feedback');
   feedback.hidden=/^(Ready[.]|Preview ready[.]|Live wearable files loaded[.])/.test(text);
   $('render-progress').hidden=!active;
  }
 }
 function collect(){
  rowCache.clear();ownershipObserver.disconnect();assetReplies.clear();modelRequests.clear();
  const groups=new Map(),race=$('race').value;
  function decorate(p,sex,availableRace){return {...p,gender:sex,race:availableRace,plan:plansByToken.get(sex+'|'+normalizeToken(p.cdf))||plansByToken.get(normalizeToken(p.cdf)),itemNames:(assetNames[p.cdf.split(/[\\/]/).pop()]||[]).join(' / ')};}
  for(const family of catalogue.families)for(const entry of family.entries){
   const parts=['m','f'].flatMap(sex=>(entry.cells[race+'_'+sex]?.parts||[]).map(p=>decorate(p,sex,race)));
   const available=Object.entries(entry.availability||entry.cells).filter(([ctx])=>race==='da'?ctx.startsWith('da_'):!ctx.startsWith('da_')).flatMap(([ctx,cell])=>(cell.parts||[]).map(p=>decorate(p,ctx.slice(-1),ctx.slice(0,-2))));
   const empty=entry.empty??!Object.values(entry.cells).some(cell=>cell.parts?.length);if(!parts.length&&!available.length&&!empty)continue;
   if(!groups.has(entry.id))groups.set(entry.id,{name:entry.name,rowId:entry.rowId||entry.id,folderId:family.id,folderName:family.name,section:family.section,parts:[],available:[]});const row=groups.get(entry.id);
   for(const [items,target] of [[parts,row.parts],[available,row.available]])for(const p of items)if(!target.some(a=>a.cdf===p.cdf))target.push({...p,family:entry.name,rowId:entry.rowId||entry.id});
  }
  const byName=(a,b)=>a.localeCompare(b,undefined,{numeric:true});
  families=[...groups.values()].sort((a,b)=>(liveFiles?
   Object.keys(sectionNames).indexOf(a.section)-Object.keys(sectionNames).indexOf(b.section)||byName(a.folderName,b.folderName):0)||byName(a.name,b.name));
  if(liveFiles){for(const row of families)row.folders=rowFolders(row);rebuildTree();}
  columns=Object.keys(slotNames).filter(slot=>families.some(row=>[...row.parts,...row.available].some(p=>slotKey(p.part)===slot)));
  $('piece-grid').style.setProperty('--slot-count',Math.max(1,columns.length));
  const head=make('tr'),familyHead=make('th',t("ArmourWeb.FamilyInformationField","Family"));familyHead.className='family-name';head.append(familyHead);
  for(const sex of ['m','f']){const handle=make('th',genderBadge(sex));handle.className='gender-head-'+sex;head.append(handle);for(const slot of columns){const cell=make('th',slotNames[slot]);cell.className='gender-head-'+sex;cell.dataset.slotHead=slot;head.append(cell);}}
  const tray=make('tr');tray.id='selected-pieces';$('piece-head').replaceChildren(head,tray);
 }
 function included(p){return assembled.get(slotKey(p.part))===p.cdf;}
 function updateButtons(){
  for(const b of $('piece-list').querySelectorAll('.piece')){
   const p=b.piece,cached=pieceImages[pathKey(p)];
   if(cached&&!cached.imageUnavailable){let image=b.querySelector('img');if(!image){image=make('img');image.alt='';image.loading='lazy';b.prepend(image);}thumbnails.watch(image,cached.image,()=>{image.remove();cached.imageUnavailable=true;});}
   else if(liveFiles)b.querySelector('img')?.remove();
   const isSelected=selected.get(slotKey(p.part))?.cdf===p.cdf;
   b.classList.toggle('drafted-piece',stagedPaths.has(p.cdf));
   b.setAttribute('aria-pressed',String(isSelected));b.classList.toggle('pending',isSelected&&!included(p));b.classList.toggle('included',isSelected&&included(p));b.classList.toggle('focused',isSelected&&focused?.cdf===p.cdf);
  }
  $('race').disabled=!!active||!!queuedSet;$('gender-male').disabled=!!active||!!queuedSet;$('gender-female').disabled=!!active||!!queuedSet;$('cancel-render').disabled=!active;
  $('refresh-live-files').disabled=!!active||!!queuedSet;
  $('edit-set').disabled=!focusedRow;$('edit-piece').disabled=!focused?.plan;
  for(const b of $('piece-list').querySelectorAll('.piece'))b.draggable=liveFiles?gridDrags():$('organize-mode').checked&&!!b.piece.plan&&!sessionPending;
  for(const cell of $('piece-list').querySelectorAll('.family-gender'))cell.draggable=$('organize-mode').checked&&!sessionPending;
  $('reset-view').disabled=!selected.size||!!active;
  $('session-save').disabled=sessionPending||!session.dirty;$('session-reset').disabled=sessionPending||!session.dirty;$('session-undo').disabled=sessionPending||!session.canUndo;$('session-redo').disabled=sessionPending||!session.canRedo;$('session-state').textContent=sessionPending?t("ArmourWeb.SessionUpdating","Updating session..."):session.dirty?t("CommonWeb.UnsavedChanges","Unsaved changes"):t("ArmourWeb.SessionSaved","Saved");
 }
 function selectionChanged(){
  updateTexturePiece();
  $('selected-pieces').replaceChildren();
  $('selected-pieces').dataset.gender=gender;
  for(const sex of ['m','f'])for(const [index,slot] of columns.entries()){
   const cell=make('td'),p=selected.get(slot);cell.className='selected-'+sex+' selection-cell';cell.dataset.gender=sex;cell.style.setProperty('--column',index+1);$('selected-pieces').append(cell);if(!p||p.gender!==sex)continue;
   const chip=make('div');chip.className='selected-piece '+(included(p)?'included':'pending');chip.dataset.path=p.cdf;chip.title=(p.gender==='f'?t("CommonWeb.Female","Female"):t("CommonWeb.Male","Male"))+' - '+p.family;
   const match=p.family.match(/^(.*?)([0-9]+[a-z]?)$/i),label=make('span');label.className='selected-name';const prefix=make('span',match?match[1]:p.family);prefix.className='name-prefix';label.append(prefix);if(match){const suffix=make('span',match[2]);suffix.className='name-index';label.append(suffix);}chip.append(label);
   const remove=make('button','\u00d7');remove.type='button';remove.setAttribute('aria-label',t("ArmourWeb.RemoveSelectedSlot","Remove {0}",slotNames[slot]));remove.onclick=()=>{selected.delete(slot);selectionChanged();scheduleAutoRefresh();};chip.append(remove);cell.append(chip);
  }
  const changed=[...selected].some(([slot,p])=>assembled.get(slot)!==p.cdf)||selected.size!==assembled.size;
  $('set-label').textContent=changed?t("ArmourWeb.UpdatingSelectedPieces","Updating selected pieces..."):assembled.size?t("ArmourWeb.PreviewMatchesSelection","Current selected pieces are in this preview."):t("ArmourWeb.SelectPiecesToViewSet","Select pieces to view the set.");
  updateButtons();scheduleLayout();
 }
 function scheduleAutoRefresh(){
  clearTimeout(autoTimer);
  if(!selected.size){nativeReady=false;assembled.clear();selectionChanged();}
  // Changes are automatic. Only the latest selection is queued during imports.
  autoTimer=setTimeout(()=>{queuedSet=[...selected.values()];pump();updateButtons();},80);
 }
 function focusPiece(p){
  if(p.blank){focused=p;focusedRow={rowId:p.rowId,name:p.family,gender:p.gender};updateTexturePiece();updateButtons();status(t("ArmourWeb.BlankCdfReviewHint","Blank CDF. Use Inspect dependencies or Compact link review."));return;}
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
  const data=custom||(plain.startsWith(dragTextPrefix)?plain.slice(dragTextPrefix.length):'');if(!data)throw Error(t("ArmourWeb.CrossWindowDragRequired","Drag a piece or family from another sorter window."));
  const payload=JSON.parse(data);if(payload.version!==1||payload.kind!==kind||payload.workspace!==location.origin)throw Error(t("ArmourWeb.CrossManagerDragNotAllowed","Use sorter windows from the same Equipment Manager."));
  if(payload.revision!==revision)throw Error(t("ArmourWeb.StaleDragRevision","The source or destination changed during this drag. Wait for both windows to update and drag again."));return payload;
 }
 function dragStamp(payload){return {dragRevision:payload.revision,dragWorkspace:payload.workspace};}
 window.addEventListener('blur',()=>{dragged=null;document.querySelectorAll('.drop-target,.drop-before,.drop-after').forEach(n=>n.classList.remove('drop-target','drop-before','drop-after'));});
 document.addEventListener('drop',e=>e.preventDefault());
 $('new-sorter-window').onclick=()=>window.chrome.webview.postMessage({kind:'newSetPreview'});
 $('apply-game-assets').onclick=()=>window.chrome.webview.postMessage({kind:'applyGameAssets'});
 function annotation(kind,id){return comments[kind+':'+id]||{Note:'',Action:''};}
 function commentHint(kind,id){const v=annotation(kind,id);return [v.Note?t("ArmourWeb.CommentNoteLine","Note: {0}",v.Note):'',v.Action?t("ArmourWeb.CommentActionLine","Action: {0}",v.Action):''].filter(Boolean).join('\n');}
 function commentDots(kind,id){const note=annotation(kind,id),dots=make('span');dots.className='comment-dots';dots.title=[note.Note?t("ArmourWeb.CommentNoteLine","Note: {0}",note.Note):'',note.Action?t("ArmourWeb.CommentActionLine","Action: {0}",note.Action):''].filter(Boolean).join('\n');for(const [field,style] of [['Note','note'],['Action','action']])if(note[field]){const dot=make('span');dot.className='comment-dot '+style;dot.setAttribute('aria-label',field==='Note'?t("ArmourWeb.CommentNoteLine","Note: {0}",note[field]):t("ArmourWeb.CommentActionLine","Action: {0}",note[field]));dots.append(dot);}return dots;}
 function editComment(kind,id,label){if(sessionPending)return;const value=annotation(kind,id);commentSubject={kind,id,revision,original:JSON.stringify(value)};$('comment-title').textContent=t("ArmourWeb.CommentDialogTitle","{0} - Note / Action",label);$('comment-note').value=value.Note;$('comment-action').value=value.Action;$('comment-error').textContent='';$('comment-editor').showModal();}
 function familyActions(cell,row,sex){
  cell.classList.add('family-gender');cell.dataset.gender=sex;cell.title=sex==='both'?t("ArmourWeb.DragBothGendersHint","Drag the family name to move both genders. Right-click for row actions and comments."):t("ArmourWeb.DragOneGenderHint","Drag {0} only.",sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"));
  cell.title+='\n'+commentHint('family',row.rowId);cell.onclick=()=>{focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();};
  provideAssetContext(cell,row,sex);
  cell.ondragstart=e=>{if(!$('organize-mode').checked||sessionPending){e.preventDefault();return;}focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};writeDrag(e.dataTransfer,{kind:'family',rowId:row.rowId,gender:sex});};
  cell.ondragend=()=>{dragged=null;document.querySelectorAll('.drop-target').forEach(n=>n.classList.remove('drop-target'));};
  cell.ondragover=e=>{if(!$('organize-mode').checked||sessionPending||!isDrag(e.dataTransfer,'family'))return;if(dragged&&sex!=='both'&&dragged.gender!==sex&&dragged.gender!=='both')return;e.preventDefault();cell.classList.add('drop-target');};cell.ondragleave=()=>cell.classList.remove('drop-target');
  cell.ondrop=e=>{e.preventDefault();e.stopPropagation();cell.classList.remove('drop-target');if(!$('organize-mode').checked||sessionPending)return;try{const moving=readDrag(e.dataTransfer,'family');if(sex!=='both'&&moving.gender!==sex&&moving.gender!=='both')throw Error(t("ArmourWeb.ReorderWithinSameGender","Reorder within the same gender."));sendOrganization({...dragStamp(moving),operation:'reorderFamily',rowId:moving.rowId,targetRowId:row.rowId,gender:moving.gender,placement:'at'});}catch(error){status(error.message);}};
 }
 function provideAssetContext(element,row,sex,piece=null){
  window.mistPromptContext?.provide(element,(add,menu)=>{
   const race=$('race').value, expected=revision;
   add('Race',race);add('Family',row.name);add('Family row ID',row.rowId);
   add('Folder',row.folderName);
   add('Gender',sex==='both'?'Both':sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"));
   if(piece){
    add('Slot',slotNames[slotKey(piece.part)]||piece.part);
    add('CDF',piece.cdf);
    if(liveFiles){
     const current=assetReplies.get(piece.cdf);
     const link=piece.compact;
     add('Primary Compact asset ID',link?.primaryId);
     add('Secondary Compact asset IDs',link?.secondaryIds?.join(', '));
     add('Compact link status',link?.status);
     add('Blank CDF',piece.blank?true:undefined);
     add('CHR',current?.reference?.Chr);
     add('Diffuse',current?.reference?.Diffuse);
     add('Thumbnail',current?.thumbnail?.image);
    }
    add('Game items',piece.itemNames);
    add('Asset ID',piece.plan?.AssetId);
    add('Source',piece.plan?.SourceToken);
    add('Planned name',piece.plan?.PlannedName);
   }
   const editing=$('organize-mode').checked;
   const editable=editing&&!sessionPending;
   function action(label,run,enabled=true,requiresCurrent=false){
    menu(label,()=>{
     if(requiresCurrent&&(revision!==expected||sessionPending)){
      status(t("ArmourWeb.StaleAssetContext","The asset list changed. Open the menu again."));return;
     }
     hideAssetTooltip();focused=piece;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();
     run();
    },enabled);
   }
   if(editing||piece){
    for(const placement of ['above','below'])
     action(placement==='above'?t("ArmourWeb.InsertRowAbove","Insert row above"):t("ArmourWeb.InsertRowBelow","Insert row below"),()=>sendOrganization({operation:'insertRow',rowId:row.rowId,placement},expected),editable,true);
    action(t("ArmourWeb.NoteAndAction","Note / Action"),()=>piece?.plan?editComment('asset',piece.plan.AssetId,piece.family+' - '+slotNames[slotKey(piece.part)]):editComment('family',row.rowId,row.name),editable,true);
   }
   if(liveFiles){
    const source=piece||row.parts.find(p=>sex==='both'||p.gender===sex)||row.available[0];
    if(source) action(piece?t("ArmourWeb.DraftMoveForPiece","Draft move for this piece"):t("ArmourWeb.DraftMoveForSet","Draft move for this set"),
     ()=>window.chrome.webview.postMessage({kind:'openFamilyDraft',cdf:source.cdf,scope:piece?'Piece':'Set'}));
   }
   if(!piece)return;
   if(liveFiles){
    action(t("ArmourWeb.InspectDependencies","Inspect dependencies"),()=>window.chrome.webview.postMessage({kind:'inspectWearable',cdf:piece.cdf}));
    action(t("ArmourWeb.ReviewCompactLinksMenu","Review Compact links"),()=>window.chrome.webview.postMessage({kind:'reviewCompact',cdf:piece.cdf}));
   }
   if(piece.plan){
    const owner=chrOwners.some(o=>o.OwnerAssetId===piece.plan.AssetId&&o.OwnerCdf===piece.cdf);
    action(owner?t("ArmourWeb.PlannedChrOwnerMenu","CHR owner (planned)"):t("ArmourWeb.MakeChrOwnerMenu","Make owner"),()=>sessionCommand('makeChrOwner',{assetId:piece.plan.AssetId,cdf:piece.cdf},expected),!sessionPending,true);
   }
   for(const [label,includeDiffuse] of [[t("ArmourWeb.SharedChrMenu","Show families with same CHR"),false],[t("ArmourWeb.SharedChrAndDiffuseMenu","Show families with same CHR + diffuse"),true]])
    action(label,()=>window.chrome.webview.postMessage({kind:'openSharedFamilies',cdf:piece.cdf,context:race+'_'+piece.gender,family:piece.family,includeDiffuse}));
  });
 }
 function genderBlock(sex,body,column=0){const block=make('div');block.style.setProperty('--column',column);block.className='gender-block';block.classList.toggle('missing-race-slot',body.classList.contains('missing-race-assets'));block.dataset.gender=sex;block.append(body);return block;}
 function appendRow(row,index,fragment){
   const cacheKey=$('race').value+'|'+row.rowId;
   if(rowCache.has(cacheKey)){const cached=rowCache.get(cacheKey);rowCache.delete(cacheKey);rowCache.set(cacheKey,cached);cached.dataset.index=String(index);cached.style.height=(prefixes[index+1]-prefixes[index])+'px';fragment.append(cached);return;}
   const tr=make('tr'),name=make('th');tr.dataset.index=String(index);tr.dataset.rowId=row.rowId;tr.className='family-row';tr.style.height=(prefixes[index+1]-prefixes[index])+'px';name.scope='row';name.className='family-cell';familyActions(name,row,'both');if(liveFiles){
    const label=make('button',row.name),folder=make('small',row.section==='unsorted'?t("ArmourWeb.UnsortedFolder","Unsorted"):sectionNames[row.section]+' / '+row.folderName);
    label.type='button';label.className='live-family-order';label.title=t("ArmourWeb.ReorderFamilyTooltip","Click to change order within this family");
    label.onclick=e=>{e.stopPropagation();openReindex(row);};
    const proposed=plannedOrderName(row);
    if(proposed!==row.name)label.append(make('small',t("ArmourWeb.DraftNameTooltip","Draft: {0}",proposed)));
    folder.className='family-folder-label';label.append(folder);name.append(label);
   }else name.append(make('span',row.name),commentDots('family',row.rowId));tr.append(name);
   for(const sex of ['m','f']){const handle=make('button',genderBadge(sex));handle.type='button';handle.className='gender-handle';handle.setAttribute('aria-label',t("ArmourWeb.MoveGenderGroupAccessible","Move {0} group",sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female")));familyActions(handle,row,sex);tr.append(handle);}
   for(const sex of ['m','f']){const variants=Math.max(1,...columns.map(slot=>row.parts.filter(p=>p.gender===sex&&slotKey(p.part)===slot).length));tr.style.setProperty('--'+sex+'-height',variants*(pieceHeight+2)+'px');}
   for(const slot of columns){const td=make('td'),pair=make('div');pair.className='gender-pair';
    for(const sex of ['m','f']){const assets=make('div');assets.className='gender-assets '+(sex==='m'?'male-assets':'female-assets');wireDrop(assets,row.rowId,slot,sex);
     const checksRace=code=>code!=='da'&&!(code==='fa'&&sex==='m');
     const missingRaces=!checksRace($('race').value)?[]:catalogue.races.filter(r=>checksRace(r.code)&&r.code!==$('race').value&&!row.available.some(p=>p.race===r.code&&p.gender===sex&&slotKey(p.part)===slot));
     if(row.parts.some(p=>p.gender===sex&&slotKey(p.part)===slot)&&missingRaces.length)assets.classList.add('missing-race-assets');
     for(const p of row.parts.filter(p=>p.gender===sex&&slotKey(p.part)===slot)){
      const button=make('button');button.type='button';button.className='piece';button.classList.toggle('shared-match',relatedPaths.has(p.cdf));button.piece=p;button.dataset.path=p.cdf;button.setAttribute('aria-label',slotNames[slot]+': '+p.family+' ('+(sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"))+')');button.title=p.family+'\n'+p.itemNames+'\n'+p.cdf.split(/[\\/]/).pop()+(!liveFiles&&!pieceImages[pathKey(p)]?'\n'+t("ArmourWeb.ThumbnailNotGeneratedTooltip","Thumbnail not generated yet. Use Generate armour thumbnails."):'');
      if(missingRaces.length)button.title+='\n'+t("ArmourWeb.MissingRacesTooltip","Missing races ({0}): {1}",sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"),missingRaces.map(r=>r.name).join(', '));
      if(p.blank){button.classList.add('blank-cdf');button.append(make('span',t("ArmourWeb.BlankCdfBadge","Blank CDF")));}if(!liveFiles)button.title+='\n'+t("ArmourWeb.EditModeDragTooltip","Edit mode: drag here or to another sorter window to swap. Shift-drop adds a separate variant.");button.title+=(p.plan?'\n'+t("ArmourWeb.SourceAssetTooltip","Source: {0}",p.plan.SourceToken)+'\n'+t("ArmourWeb.PlannedAssetTooltip","Planned: {0}",p.plan.PlannedName):'');if(p.plan){button.title+='\n'+commentHint('asset',p.plan.AssetId);button.append(commentDots('asset',p.plan.AssetId));}button.onclick=()=>focusPiece(p);button.ondragstart=e=>{if(liveFiles){if(!gridDrags()){e.preventDefault();return;}
       writeDrag(e.dataTransfer,{kind:'piece',rowId:p.rowId,cdf:p.cdf,race:p.race,slot:slotKey(p.part),gender:sex});return;}
       if(!$('organize-mode').checked||!p.plan||sessionPending){e.preventDefault();return;}writeDrag(e.dataTransfer,{kind:'piece',rowId:p.rowId,assetId:p.plan.AssetId,slot:slotKey(p.part),gender:sex});};button.ondragend=()=>{dragged=null;document.querySelectorAll('.drop-target,.drop-before,.drop-after').forEach(n=>n.classList.remove('drop-target','drop-before','drop-after'));};provideAssetContext(button,row,p.gender,p);bindAssetTooltip(button,button.title);assets.append(button);
     }
     if(!assets.children.length){
      const others=!checksRace($('race').value)?[]:row.available.filter(p=>checksRace(p.race)&&p.gender===sex&&slotKey(p.part)===slot&&p.race!==$('race').value);
      if(others.length){
       const raceName=code=>catalogue.races.find(r=>r.code===code)?.name||code;
       const availableRaces=[...new Set(others.map(p=>raceName(p.race)))];
       const placeholder=make('button',t("ArmourWeb.OtherRacesBadge","Other races"));placeholder.type='button';placeholder.className='missing-piece';placeholder.piece=others[0];assets.classList.add('missing-race-assets');
       const title=t("ArmourWeb.MissingForRaceTooltip","{0} is missing for {1} ({2}).",slotNames[slot],raceName($('race').value),sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"))+'\n'+t("ArmourWeb.AvailableRacesTooltip","Available races: {0}",availableRaces.join(', '))+'\n'+others.map(p=>raceName(p.race)+': '+p.cdf+(p.plan?'\n'+t("ArmourWeb.SourceAssetTooltip","Source: {0}",p.plan.SourceToken)+'\n'+t("ArmourWeb.PlannedAssetTooltip","Planned: {0}",p.plan.PlannedName)+'\n'+commentHint('asset',p.plan.AssetId):'')).join('\n')+'\n'+t("ArmourWeb.ExampleRaceTooltip","Example details from {0}:",raceName(others[0].race));
       placeholder.setAttribute('aria-label',t("ArmourWeb.MissingRaceSlotAccessible","{0} missing for {1} ({2}); available: {3}",slotNames[slot],raceName($('race').value),sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"),availableRaces.join(', ')));
       window.mistPromptContext?.provide(placeholder,add=>{
        add('Family',row.name);add('Family row ID',row.rowId);add('Folder',row.folderName);
        add('Slot',slotNames[slot]);add('Race with missing asset',raceName($('race').value));
        add('Available races',availableRaces.join(', '));
        add('Example CDF ('+raceName(others[0].race)+')',others[0].cdf);
       });
       placeholder.onclick=()=>{focused=null;focusedRow={rowId:row.rowId,name:row.name,gender:sex};updateButtons();status(t("ArmourWeb.MissingRaceSlotStatus","{0} is missing for {1}. Available: {2}",slotNames[slot],raceName($('race').value),availableRaces.join(', ')));};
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
  const eligible=families.filter(row=>{
   const pieces=[...row.parts,...row.available];
   return (!relatedFilter||(liveFiles?pieces.some(p=>relatedPaths.has(p.cdf)):relatedFamilies?.has(row.name)))
    &&(!slot||pieces.some(p=>slotKey(p.part)===slot))
    &&words.every(w=>(row.name+' '+(liveFiles?row.folderName+' ':'')+pieces.map(p=>p.itemNames+' '+p.cdf).join(' ')).toLowerCase().includes(w));
  });
  matches=liveFiles&&selectedFolder?eligible.filter(row=>row.folders.has(selectedFolder)):eligible;
  if(liveFiles&&stagedPaths.size){
   const nextNames=new Map(matches.map(row=>[row.rowId,plannedOrderName(row)]));
   matches.sort((a,b)=>Object.keys(sectionNames).indexOf(a.section)-Object.keys(sectionNames).indexOf(b.section)||
    a.folderName.localeCompare(b.folderName,undefined,{numeric:true})||
    nextNames.get(a.rowId).localeCompare(nextNames.get(b.rowId),undefined,{numeric:true}));
  }
  updateFolderMatches(eligible,words.length>0);
  const retain=Number.isInteger(anchor?.index);let index=retain?matches.findIndex(row=>liveFiles?row.rowId===anchor.rowId:row.name===anchor.name):0;
  if(index<0)index=Math.min(anchor.index,Math.max(0,matches.length-1));
  // Keep 500-result preparation batches, with the full height reserved from the start.
  tableGeneration++;rangeKey='';thumbnails.reset();loaded=Math.min(matches.length,retain?Math.max(500,Math.ceil(Math.max(index+1,anchor.loaded)/500)*500):500);if($('piece-list').contains(document.activeElement))$('piece-scroll').focus({preventScroll:true});$('piece-list').replaceChildren();$('piece-scroll').scrollTop=0;$('piece-count').textContent=t("ArmourWeb.FamilyResultCount","{0} families",matches.length);sizes();renderRows();
  if(retain){$('piece-scroll').scrollTop=(prefixes[index]||0)+$('piece-head').getBoundingClientRect().height+Math.min(anchor.within,Math.max(0,(prefixes[index+1]||0)-(prefixes[index]||0)-1));$('piece-scroll').scrollLeft=anchor.left;renderRows();}
 }
 function pump(){
  if(active)return;
  if(!queuedSet){updateButtons();return;}
  active={parts:queuedSet,requestId:String(++nextId),context:context(),fit:queuedFit,draftPreviewTicket};queuedSet=null;queuedFit=false;$('render-progress').value=0;
  status(t("ArmourWeb.UpdatingBlenderViewport","Updating Blender viewport: 0 / 1 processed"));updateButtons();
  window.chrome.webview.postMessage({kind:'renderPreview',requestId:active.requestId,context:active.context,single:false,fit:active.fit,parts:active.parts.map(p=>({part:p.part,cdf:p.cdf}))});
 }
 function sessionCommand(kind,message={},expected=revision){if(sessionPending)return;sessionPending=true;pendingRequest={id:String(++commandNumber),kind};updateButtons();window.chrome.webview.postMessage({kind,revision:expected,requestId:pendingRequest.id,...message});status(kind==='saveSession'?t("ArmourWeb.SessionSaving","Saving changes..."):t("ArmourWeb.SessionUpdating","Updating session..."));}
 function sendOrganization(message,expected=revision){sessionCommand('organize',message,expected);}
 function wireDrop(cell,rowId,slot,sex){
  if(liveFiles){
   const allowed=source=>source?.cdf&&source.slot===slot&&source.gender===sex&&source.race===$('race').value&&source.rowId!==rowId;
   cell.ondragover=e=>{
    if(!gridDrags()||!isDrag(e.dataTransfer,'piece')||(dragged&&!allowed(dragged)))return;
    e.preventDefault();e.dataTransfer.dropEffect='move';cell.classList.add('drop-target');
   };
   cell.ondragleave=e=>{if(!cell.contains(e.relatedTarget))cell.classList.remove('drop-target');};
   cell.ondrop=e=>{
    cell.classList.remove('drop-target');
    if(!gridDrags())return;
    e.preventDefault();e.stopPropagation();
    try{
     const source=readDrag(e.dataTransfer,'piece'),target=families.find(row=>row.rowId===rowId);
     if(!allowed(source))throw Error(t("ArmourWeb.DropMatchingSlotAndGender","Drop onto the same slot and gender of another set."));
     stageGrid('stageSlotDraft',source.cdf,target&&rowPiece(target)?.cdf,source.revision);
    }catch(error){status(error.message);}
   };
   return;
  }
  cell.ondragover=e=>{if($('organize-mode').checked&&!sessionPending&&(!dragged||dragged.slot===slot&&dragged.gender===sex)&&isDrag(e.dataTransfer,'piece')){e.preventDefault();e.dataTransfer.dropEffect='move';cell.classList.add('drop-target');}};
  cell.ondragleave=()=>cell.classList.remove('drop-target');
  cell.ondrop=e=>{e.preventDefault();cell.classList.remove('drop-target','drop-before','drop-after');if(!$('organize-mode').checked||sessionPending)return;try{const source=readDrag(e.dataTransfer,'piece');if(source.slot!==slot||source.gender!==sex)throw Error(t("ArmourWeb.MoveMatchingSlotAndGender","Move pieces within the same equipment slot and gender."));sendOrganization({...dragStamp(source),operation:e.shiftKey?'moveVariant':'movePiece',rowId:source.rowId,assetId:source.assetId,targetRowId:rowId,swap:true,gender:sex});}catch(error){status(error.message);}};
 }
 function edit(operation){
  if(operation==='renamePiece'&&!focused?.plan)return;if(operation==='renameSet'&&!focusedRow)return;
  editRevision=revision;editOperation=operation;editTarget={rowId:operation==='renameSet'?focusedRow.rowId:focused?.rowId||'',assetId:focused?.plan?.AssetId,gender:operation==='renameSet'?focusedRow.gender:focused?.gender};const name=operation==='createSet'?'':operation==='renameSet'?focusedRow.name:focused.plan.Family;
  const split=name.match(/^(.*?)([0-9]+[a-z]?)$/i);$('edit-family').value=split?split[1]:name;$('edit-index').value=split?split[2]:'';$('edit-swap').checked=false;
  $('edit-title').textContent=operation==='createSet'?t("ArmourWeb.NewFamily","New family"):operation==='renameSet'?(focusedRow.gender==='both'?t("ArmourWeb.RenameWholeSetDialog","Rename / reindex whole set"):focusedRow.gender==='m'?t("ArmourWeb.RenameMaleSetDialog","Rename / reindex Male set"):t("ArmourWeb.RenameFemaleSetDialog","Rename / reindex Female set")):t("ArmourWeb.RenamePieceDialog","Rename / move one piece");
  $('edit-source').textContent=operation==='renamePiece'?t("ArmourWeb.AssetEditorOriginalAndPlan","Original: {0} | Current plan: {1}",focused.plan.SourceToken,focused.plan.PlannedName):operation==='renameSet'?t("ArmourWeb.AssetEditorCurrentSet","Current set: {0}",name):'';
  $('edit-error').textContent='';$('asset-editor').showModal();
 }
 async function refreshOrganization(){
  const race=$('race').value,reload=++reloadNumber;const response=await fetch('data?view=sorter&race='+encodeURIComponent(race));if(!response.ok)throw Error(t("ArmourWeb.ReloadAssetPlansFailed","Could not reload asset plans."));const data=await response.json(),anchor=scrollAnchor();if(reload!==reloadNumber||race!==$('race').value)return;
  catalogueRace=race;
  catalogue=data.catalogue;names=data.names;assetNames=data.assetNames||{};chrOwners=data.chrOwners||[];comments=data.comments||{};session=data.session||{dirty:false,canUndo:false,canRedo:false};sessionPending=false;assetPlan=data.assetPlan||[];const filesChanged=liveFiles&&revision!==data.revision;if(filesChanged)pieceImages={};revision=data.revision;Object.assign(pieceImages,data.pieceImages||{});indexPlans();collect();
  const all=families.flatMap(r=>r.parts);for(const [slot,p] of selected){const current=all.find(n=>n.cdf===p.cdf);if(current)selected.set(slot,current);else selected.delete(slot);}
  if(focused)focused=all.find(p=>p.cdf===focused.cdf)||null;if(focused)focusedRow={rowId:focused.rowId,name:focused.family,gender:focused.gender};else if(focusedRow){const row=families.find(r=>r.rowId===focusedRow.rowId);focusedRow=row?{...focusedRow,name:row.name}:null;}
  if(filesChanged){assembled.clear();nativeReady=false;updateTexturePiece(true);if(selected.size)scheduleAutoRefresh();}
  selectionChanged();filter(anchor);if(relatedFilter)loadSharedFamilies();if($('asset-editor').open&&editRevision!==revision)$('edit-error').textContent=t("ArmourWeb.StaleEditorRevision","The session changed. Your draft is kept; cancel and reopen before saving.");if($('comment-editor').open&&commentSubject){if(JSON.stringify(annotation(commentSubject.kind,commentSubject.id))===commentSubject.original)commentSubject.revision=revision;else $('comment-error').textContent=t("ArmourWeb.StaleCommentRevision","This comment changed in another window. Your draft is kept; cancel and reopen before saving.");}status(session.dirty?t("ArmourWeb.SessionUpdatedStatus","Session updated. Use Save changes to keep these edits."):(liveFiles?t("ArmourWeb.LiveWearablesLoaded","Live wearable files loaded."):t("ArmourWeb.SavedCheckpointLoaded","Saved checkpoint loaded.")));
 }
 function requestChanges(){if(changesLoading)return;changesLoading=true;window.chrome.webview.postMessage({kind:'getChanges',...(changeBefore?{before:changeBefore}:{})});}
 function appendChanges(changes){
  changesLoading=false;
  for(const change of changes){
   const before=JSON.parse(change.Before),after=JSON.parse(change.After),row=make('div');row.className='change-record';
   const label=change.Kind==='asset'?(before?.SourceToken||after?.SourceToken):(before?.Family||after?.Family);
   const sex=after?.Gender||before?.Gender;row.append(make('strong',change.Kind+': '+(sex?(sex==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"))+' - ':'')+label));row.append(make('p',(before?.PlannedName||before?.Family||t("ArmourWeb.HistoryNewValue","(new)"))+' -> '+(after?.PlannedName||after?.Family||t("ArmourWeb.HistoryRemovedValue","(removed)"))));
   row.append(make('small',change.CreatedUtc));$('changes-list').append(row);changeBefore=change.Sequence;
  }
  if(!changes.length){changeBefore=0;if(!$('changes-list').children.length)$('changes-list').textContent=t("ArmourWeb.NoSavedChanges","No saved changes yet.");}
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
  if(m.kind==='previewDraftPiece'&&liveFiles){void showDraftPiece(m.cdf);return;}
  if(m.kind==='familyDraftState'){
   const anchor=scrollAnchor();
   gridDraftPending=false;stagedPaths=new Map(m.moves.map(move=>[move.Source,move.Target]));
   $('open-family-draft').textContent=stagedPaths.size?t("ArmourWeb.FamilyDraftCount","Family draft ({0})",stagedPaths.size):t("ArmourWeb.OpenFamilyDraft","Family draft");
   ownershipObserver.disconnect();rowCache.clear();
   filter(anchor);updatePieceInfo();
   if(m.note)status(m.note);
   return;
  }
  if(['textureMaps','textureImage','textureUv'].includes(m.kind)){textureReply(m);return;}
  if(m.kind==='sharedFamilies'){
   if(!relatedFilter)return;if(m.revision!==revision){loadSharedFamilies();return;}
   relatedFamilies=new Set(m.matches.Families);relatedPaths=new Set(m.matches.Paths);rowCache.clear();
   sharedBanner.replaceChildren(make('span',relatedFilter.includeDiffuse?t("ArmourWeb.SharedChrAndDiffuseResults","Same CHR + diffuse: {0} / {1} - {2} families, including the source. Matching pieces are outlined.",m.matches.Source.Chr,m.matches.Source.Diffuse,relatedFamilies.size):t("ArmourWeb.SharedChrResults","Same CHR: {0} - {1} families, including the source. Matching pieces are outlined.",m.matches.Source.Chr,relatedFamilies.size)));
   const clear=make('button',t("ArmourWeb.ShowAllFamilies","Show all families"));clear.onclick=()=>{relatedFilter=null;relatedFamilies=null;relatedPaths.clear();rowCache.clear();sharedBanner.hidden=true;filter();};sharedBanner.append(clear);filter();return;
  }
  if(m.kind==='sharedFamiliesError'){sharedBanner.textContent=m.message;status(m.message);return;}
  if(m.kind==='assetHoverDetails'){
   if(m.revision&&m.revision!==revision)return;
   const buttons=modelRequests.get(m.cdf);modelRequests.delete(m.cdf);if(assetReplies.size>=2000)assetReplies.delete(assetReplies.keys().next().value);assetReplies.set(m.cdf,m);
   if(buttons)for(const button of buttons)if(button.isConnected){
    applyAssetDetails(button,m);
    if(liveFiles&&m.thumbnail&&button.classList.contains('piece'))pieceImages[pathKey(button.piece)]=m.thumbnail;
   }
   if(liveFiles&&m.thumbnail)updateButtons();
   if(focused?.cdf===m.cdf)updatePieceInfo();
   return;
  }
  if(m.kind==='sessionCommandAccepted'&&pendingRequest?.id===m.requestId){if(m.command==='comment'){$('comment-editor').close();commentPending=false;}if(m.command==='organize'&&$('asset-editor').open)$('asset-editor').close();pendingRequest=null;return;}
  if(m.kind==='organizationUpdated'){refreshOrganization().catch(error=>status(error.message));return;}
  if(m.kind==='organizationError'){sessionPending=false;commentPending=false;pendingRequest=null;updateButtons();$('edit-error').textContent=m.message;$('comment-error').textContent=m.message;status(m.message);return;}
  if(m.kind==='sessionHistory'){$('changes-list').replaceChildren();for(const entry of m.entries){const row=make('div');row.className='change-record';row.append(make('strong',entry.Description),make('small',new Date(entry.CreatedUtc).toLocaleString()));$('changes-list').append(row);}if(!m.entries.length)$('changes-list').textContent=t("ArmourWeb.NoSessionChanges","No edits since the last save point.");return;}
  if(m.kind==='changes'){appendChanges(m.changes);return;}
  if(m.kind==='pieceCacheUpdated'&&liveFiles){pieceImages={};const anchor=scrollAnchor();collect();selectionChanged();filter(anchor);return;}
  if(m.kind==='pieceCacheUpdated'){fetch('piece-images').then(r=>r.json()).then(index=>{Object.assign(pieceImages,index);updateButtons();}).catch(()=>status(t("ArmourWeb.RefreshThumbnailListFailed","Could not refresh the piece thumbnail list.")));return;}
  if(!active||(m.requestId&&m.requestId!==active.requestId))return;
  if(m.kind==='previewProgress'){$('render-progress').max=Math.max(1,m.total);$('render-progress').value=m.processed;status(t("ArmourWeb.PreviewProcessingProgress","{0} / {1} processed",m.processed,m.total));return;}
  if(m.kind!=='previewReady'&&m.kind!=='previewError')return;
  const finished=active;active=null;
  if(finished.draftPreviewTicket!==draftPreviewTicket){updateButtons();pump();scheduleLayout();return;}
  if(m.kind==='previewReady'){
   // An empty selection has no assembled preview, even if a previous render
   // was already running when the last piece was removed.
   if(selected.size){
    assembled=new Map(m.hasGeometry===false?[]:finished.parts.map(p=>[slotKey(p.part),p.cdf]));nativeReady=m.hasGeometry!==false&&finished.parts.length>0;$('viewport-empty').textContent=m.hasGeometry===false?t("ArmourWeb.NoPreviewGeometry","No previewable geometry. Check the asset warnings below."):t("ArmourWeb.SelectPiecesToViewSet","Select pieces to view the set.");selectionChanged();
   }
   status(m.warnings?.length?t("ArmourWeb.PreviewWithWarnings","Preview with warnings: {0}",m.warnings.join(' ')):t("ArmourWeb.PreviewReady","Preview ready."));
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
 $('race').onchange=()=>{draftPreviewTicket++;clearTimeout(autoTimer);selected.clear();assembled.clear();nativeReady=false;focused=null;queuedSet=null;refreshOrganization().then(()=>scheduleAutoRefresh()).catch(error=>status(error.message));};
 for(const [id,value] of [['gender-male','m'],['gender-female','f']])$(id).onclick=()=>{
  if(value===gender)return;gender=value;$('gender-male').setAttribute('aria-pressed',String(gender==='m'));$('gender-female').setAttribute('aria-pressed',String(gender==='f'));changeContext();
 };
 let timer;$('piece-search').oninput=()=>{clearTimeout(timer);$('clear-pieces').hidden=!$('piece-search').value;timer=setTimeout(filter,150);};
 $('clear-pieces').onclick=()=>{clearTimeout(timer);$('piece-search').value='';$('clear-pieces').hidden=true;filter();$('piece-search').focus();};
 $('slot-filter').onchange=filter;
 if(liveFiles){
  function sideTab(pieceInfo){
   $('folders-tab').setAttribute('aria-pressed',String(!pieceInfo));$('piece-info-tab').setAttribute('aria-pressed',String(pieceInfo));
   $('wearable-folders').hidden=pieceInfo;$('piece-info').hidden=!pieceInfo;
  }
  $('folders-tab').onclick=()=>sideTab(false);$('piece-info-tab').onclick=()=>sideTab(true);
  $('texture-map').onchange=requestTextureImage;
  $('texture-uv').onchange=()=>{$('texture-status').textContent='';requestUv();};
  const divider=$('texture-divider'),pair=divider.parentElement;
  let share=32;
  function sizeTexture(value){
   share=Math.round(Math.max(18,Math.min(72,value)));divider.setAttribute('aria-valuenow',String(share));
   pair.style.setProperty('--texture-height',share+'%');
  }
  try{const saved=Number(localStorage.getItem('mist.armour.textureShare'));if(saved>=18&&saved<=72)sizeTexture(saved);}catch{}
  const save=()=>{try{localStorage.setItem('mist.armour.textureShare',String(share));}catch{}};
  divider.onpointerdown=e=>{if(e.button!==0)return;divider.setPointerCapture(e.pointerId);};
  divider.onpointermove=e=>{if(divider.hasPointerCapture(e.pointerId)){const box=pair.getBoundingClientRect();sizeTexture((box.bottom-e.clientY)/Math.max(1,box.height)*100);}};
  divider.onlostpointercapture=save;
  divider.onkeydown=e=>{
   const value={ArrowUp:share+4,ArrowDown:share-4,Home:18,End:72}[e.key];
   if(value==null)return;e.preventDefault();sizeTexture(value);save();
  };
 }
 $('refresh-live-files').onclick=()=>{
  status(t("ArmourWeb.ScanningWearableCdfs","Scanning wearable CDFs..."));
  window.chrome.webview.postMessage({kind:'refreshLiveFiles'});
 };
 $('open-family-draft').onclick=()=>window.chrome.webview.postMessage({kind:'openFamilyDraft',cdf:focused?.cdf??null,scope:'Set'});
 $('draft-grid-mode').onchange=()=>{
  document.body.classList.toggle('draft-grid-active',$('draft-grid-mode').checked);
  updateButtons();
  status($('draft-grid-mode').checked?t("ArmourWeb.DraftDragInstructions","Drag to the same slot and gender in another set. All matching races move together."):t("ArmourWeb.ReadyForLivePreview","Ready. Select pieces for the live preview."));
 };
 $('live-reindex-cancel').onclick=()=>$('live-reindex-dialog').close();
 $('live-reindex-form').onsubmit=e=>{
  e.preventDefault();
  const from=reindexIntent,target=$('live-reindex-target').value;
  $('live-reindex-dialog').close();
  if(from)stageGrid('stageFamilyReorder',from.cdf,target,from.revision);
 };
 for(const [id,kind] of [['inspect-wearables','inspectWearable'],['review-compact','reviewCompact'],['asset-warnings','reviewAssetWarnings']])
  $(id).onclick=()=>window.chrome.webview.postMessage({kind,cdf:kind==='inspectWearable'?focused?.cdf??null:null});
 $('icon-size').oninput=()=>{const anchor=scrollAnchor();iconSize=Number($('icon-size').value);$('icon-size-value').textContent=iconSize+' px';try{localStorage.setItem('mist.armour.iconSize',String(iconSize));}catch{}ownershipObserver.disconnect();rowCache.clear();filter(anchor);scheduleLayout();};
 $('piece-scroll').addEventListener('scroll',scheduleRows,{passive:true});
 const sizeObserver=new ResizeObserver(()=>{
  const width=$('piece-scroll').clientWidth;if(Math.abs(width-lastWidth)<1){scheduleRows();return;}lastWidth=width;
  const scroll=$('piece-scroll'),anchor=indexAt(scroll.scrollTop),within=scroll.scrollTop-(prefixes[anchor]||0);
  ownershipObserver.disconnect();rowCache.clear();sizes();rangeKey='';scroll.scrollTop=(prefixes[anchor]||0)+Math.min(within,(prefixes[anchor+1]||0)-(prefixes[anchor]||0));scheduleRows();
 });sizeObserver.observe($('piece-scroll'));
 $('reset-view').onclick=()=>{clearTimeout(autoTimer);if(selected.size){queuedFit=true;queuedSet=[...selected.values()];pump();updateButtons();}};
 $('clear-set').onclick=()=>{draftPreviewTicket++;clearTimeout(autoTimer);queuedSet=null;selected.clear();assembled.clear();nativeReady=false;focused=null;selectionChanged();scheduleAutoRefresh();};
 $('cancel-render').onclick=()=>{clearTimeout(autoTimer);queuedSet=null;nativeReady=false;scheduleLayout();window.chrome.webview.postMessage({kind:'cancelPreview'});};
 collect();filter();selectionChanged();
 if(relatedFilter)loadSharedFamilies();
})().catch(error=>{document.getElementById('render-status').textContent=t("ArmourWeb.PieceLoadFailed","Could not load pieces: {0}",error.message);});
