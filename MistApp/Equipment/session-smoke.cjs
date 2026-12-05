// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path');
const {installPromptBridge,openPromptMenu}=require('./prompt-menu-smoke.cjs');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});const pages=[],errors=[],messages=[];
 let state={entries:[1,2,3].map(i=>({id:'cloth0'+i,name:'cloth0'+i,rowId:'r'+i,cells:{nu_m:{parts:[{part:'ar',cdf:`objects/nu_m_ar_cloth0${i}.cdf`}]},nu_f:{parts:[{part:'ar',cdf:`objects/nu_f_ar_cloth0${i}.cdf`}]}}})),comments:{}},checkpoint=JSON.stringify(state),history=[],redo=[],sequence=1;
 const rev=()=>JSON.stringify(state),dirty=()=>JSON.stringify(state)!==checkpoint;
 const plans=()=>state.entries.flatMap(e=>Object.entries(e.cells).flatMap(([ctx,c])=>c.parts.map(p=>({AssetId:p.cdf,SourceToken:path.basename(p.cdf,'.cdf').slice(5),RowId:e.rowId,Family:e.name,Gender:ctx.slice(-1),Slot:p.part,PlannedName:p.part+'_'+e.name}))));
 async function post(p,data){await p.evaluate(data=>window.receive(data),data);}
 async function broadcast(){await Promise.all(pages.map(p=>post(p,{kind:'organizationUpdated'})));}
 async function open(){
  const p=await browser.newPage({viewport:{width:2100,height:1000}});pages.push(p);p.on('pageerror',e=>errors.push(e.message));
  await installPromptBridge(p);
  await p.exposeFunction('sendHost',async m=>{messages.push(m);
   if(m.kind==='renderPreview'){await post(p,{kind:'previewReady',requestId:m.requestId});return;}
   if(m.kind==='getSessionHistory'){await post(p,{kind:'sessionHistory',entries:history.map((_,i)=>({Description:'Session edit '+i,CreatedUtc:new Date().toISOString()}))});return;}
   if(!['organize','comment','saveSession','resetSession','undoSession','redoSession'].includes(m.kind))return;
   if(m.revision!==rev()){await post(p,{kind:'organizationError',message:'Session changed; reopen this editor.'});return;}
   const before=JSON.stringify(state);
   if(m.kind==='organize'){
    if(m.operation==='renameSet'){state.entries.find(e=>e.rowId===m.rowId).id=m.name;state.entries.find(e=>e.rowId===m.rowId).name=m.name;}
    else if(m.operation==='reorderFamily'){
     const group=state.entries.slice().sort((a,b)=>a.name.localeCompare(b.name)),from=group.findIndex(e=>e.rowId===m.rowId),to=group.findIndex(e=>e.rowId===m.targetRowId),order=group.slice();order.splice(to,0,order.splice(from,1)[0]);
     if(m.gender==='both'){const names=group.map(e=>e.name);order.forEach((e,i)=>{e.name=names[i];e.id=names[i];});}
     else{const cells=group.map(e=>structuredClone(e.cells['nu_'+m.gender]));cells.splice(to,0,cells.splice(from,1)[0]);group.forEach((e,i)=>e.cells['nu_'+m.gender]=cells[i]);}
    }
   }else if(m.kind==='comment')state.comments[m.subjectKind+':'+m.subjectId]={Note:m.note,Action:m.action};
   else if(m.kind==='saveSession'){checkpoint=JSON.stringify(state);history=[];redo=[];}
   else if(m.kind==='resetSession'){state=JSON.parse(checkpoint);history=[];redo=[];}
   else if(m.kind==='undoSession'&&history.length){redo.push(JSON.stringify(state));state=JSON.parse(history.pop());}
   else if(m.kind==='redoSession'&&redo.length){history.push(JSON.stringify(state));state=JSON.parse(redo.pop());}
   if(['organize','comment'].includes(m.kind)&&before!==JSON.stringify(state)){history.push(before);redo=[];}
   sequence++;await post(p,{kind:'sessionCommandAccepted',command:m.kind,requestId:m.requestId});await broadcast();
  });
  await p.addInitScript(()=>{window.chrome={webview:{addEventListener:(kind,fn)=>window.receive=data=>fn({data}),postMessage:m=>window.sendHost(m)}};});
  await p.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{revision:rev(),catalogue:{races:[{code:'nu',name:'Nuian'}],families:[{id:'cloth',entries:state.entries}]},assetPlan:plans(),names:{},comments:state.comments,session:{dirty:dirty(),canUndo:history.length>0,canRedo:redo.length>0}}});if(file==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
  await p.goto('http://equipment.test/set-preview.html');await p.waitForSelector('.family-cell');await p.check('#organize-mode');return p;
 }
 async function settled(p){await p.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');}
 async function drag(p,source,target){const dt=await p.evaluateHandle(()=>new DataTransfer());await p.locator(source).dispatchEvent('dragstart',{dataTransfer:dt});await p.locator(target).dispatchEvent('drop',{dataTransfer:dt});await settled(p);}
 async function comment(p,selector,note,action){await openPromptMenu(p.locator(selector),'Note / Action');await p.locator('#comment-note').fill(note);await p.locator('#comment-action').fill(action);await p.getByRole('button',{name:'Keep in session',exact:true}).click();await p.waitForFunction(()=>!document.getElementById('comment-editor').open);await settled(p);}
 try{
  const a=await open();if(await a.locator('tr[data-row-id=r1] .family-cell').count()!==1||await a.locator('tr[data-row-id=r1] .gender-handle').allTextContents().then(v=>v.join('')!=='mf'.toUpperCase()))throw Error('One family name and M/F handles required');
  if(await a.locator('.gender-block>small').count())throw Error('Repeated Male/Female labels must be removed');
  await drag(a,'tr[data-row-id=r1] .gender-handle[data-gender=f]','tr[data-row-id=r2] .gender-handle[data-gender=f]');
  await drag(a,'tr[data-row-id=r1] .family-cell','tr[data-row-id=r2] .family-cell');if(state.entries.find(e=>e.rowId==='r1').name!=='cloth02')throw Error('Female then whole-family move failed');
  const row='tr[data-row-id=r1] .family-cell';await comment(a,row,'Family note','Check family',true);if(!await a.locator(row+' .comment-dot.note').count())throw Error('Family note indicator missing');
  const assetId=state.entries.find(e=>e.rowId==='r1').cells.nu_m.parts[0].cdf;await comment(a,'.piece[data-path="'+assetId+'"]','Asset note','Agent fix');if(!await a.locator('.piece[data-path="'+assetId+'"] .comment-dot.action').count())throw Error('Asset action indicator missing');
  const b=await open();await openPromptMenu(b.locator('.piece[data-path="'+assetId+'"]'),'Note / Action');await b.locator('#comment-note').fill('Stale second-window draft');
  await comment(a,'.piece[data-path="'+assetId+'"]','First window current','Agent latest');await b.waitForFunction(()=>document.getElementById('comment-error').textContent.includes('changed in another window'));
  if(!await b.locator('#comment-editor').evaluate(e=>e.open)||await b.locator('#comment-note').inputValue()!=='Stale second-window draft')throw Error('External refresh discarded the note draft');
  await b.getByRole('button',{name:'Keep in session',exact:true}).click();await b.waitForFunction(()=>document.getElementById('comment-error').textContent.includes('Session changed'));if(state.comments['asset:'+assetId].Note!=='First window current')throw Error('Stale form overwrote another window');await b.locator('#comment-cancel').click();
  // An external checkpoint with the same content hash must not change an open rename target/scope.
  await a.locator(row).click();await a.locator('#edit-set').click();await a.locator('#edit-family').fill('cloth');await a.locator('#edit-index').fill('09');checkpoint=JSON.stringify(state);await broadcast();await a.getByRole('button',{name:'Save plan',exact:true}).click();await a.waitForFunction(()=>!document.getElementById('asset-editor').open);await settled(a);const rename=messages.findLast(m=>m.operation==='renameSet');if(rename.gender!=='both'||rename.rowId!=='r1')throw Error('Rename modal target changed on external refresh');
  if(state.comments['family:r1'].Note!=='Family note')throw Error('Family note did not follow rename');await a.locator('#session-save').click();await settled(a);if(dirty()||await a.locator('#session-save').isEnabled())throw Error('Explicit Save did not establish checkpoint');
  await comment(a,'tr[data-row-id=r1] .family-cell','Unsaved change','',true);await a.locator('#session-undo').click();await settled(a);if(state.comments['family:r1'].Note!=='Family note')throw Error('Undo failed');await a.locator('#session-redo').click();await settled(a);if(state.comments['family:r1'].Note!=='Unsaved change')throw Error('Redo failed');await a.locator('#session-reset').click();await settled(a);if(dirty()||state.comments['family:r1'].Note!=='Family note')throw Error('Reset did not restore saved checkpoint');
  if(errors.length)throw Error(errors.join('\n'));console.log('PASS: compact handles, no duplicate labels, female then full-family movement, stable Note/Action indicators, two-window conflict protection, immutable rename target, explicit save, undo/redo and reset.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
