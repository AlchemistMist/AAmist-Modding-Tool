// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try{
  let revision='rev1',saved=0;const pages=[],errors=[],messages=[];
  const entries=[1,2].map(i=>({id:'cloth0'+i,name:'cloth0'+i,rowId:'row'+i,cells:{nu_m:{parts:[{part:'ar',cdf:`objects/nu_m_ar_cloth0${i}.cdf`}]},nu_f:{parts:[{part:'ar',cdf:`objects/nu_f_ar_cloth0${i}.cdf`}]}}}));
  const assetPlan=entries.flatMap(e=>Object.entries(e.cells).flatMap(([context,cell])=>cell.parts.map(p=>({AssetId:context+'|'+p.cdf,SourceToken:path.basename(p.cdf,'.cdf').slice(5),RowId:e.rowId,Family:e.name,Gender:context.endsWith('_m')?'m':'f',Slot:p.part,SourceFiles:[p.cdf],PlannedName:p.part+'_'+e.name}))));
  async function open(){
   const page=await browser.newPage({viewport:{width:1400,height:1000}});pages.push(page);page.on('pageerror',e=>errors.push(e.message));
   await page.exposeFunction('sendToHost',async message=>{
    messages.push({page:pages.indexOf(page),...message});
    if(message.kind==='renderPreview'){await page.evaluate(requestId=>window.hostEvent({kind:'previewReady',requestId}),message.requestId);return;}
    if(message.kind!=='organize')return;
    if(message.revision!==revision||message.dragRevision!==revision||message.dragWorkspace!=='http://equipment.test')throw Error('Cross-window request lost workspace/revision guards');
    const asset=assetPlan.find(p=>p.AssetId===message.assetId),source=entries.find(e=>e.rowId===message.rowId),target=entries.find(e=>e.rowId===message.targetRowId),context='nu_'+message.gender;
    if(!asset||asset.RowId!==source.rowId||asset.Gender!==message.gender)throw Error('Invalid source identity');
    const sourceParts=source.cells[context].parts,targetParts=target.cells[context].parts,piece=sourceParts.find(p=>p.cdf===asset.SourceFiles[0]);
    sourceParts.splice(sourceParts.indexOf(piece),1);
    if(message.operation==='movePiece'&&targetParts.length){const other=targetParts.shift();sourceParts.push(other);const otherAsset=assetPlan.find(p=>p.SourceFiles.includes(other.cdf));otherAsset.RowId=source.rowId;otherAsset.Family=source.name;}
    targetParts.push(piece);asset.RowId=target.rowId;asset.Family=target.name;revision='rev'+(++saved+1);
    await Promise.all(pages.map(p=>p.evaluate(()=>window.hostEvent({kind:'organizationUpdated'}))));
   });
   await page.addInitScript(()=>{window.chrome={webview:{addEventListener:(kind,handler)=>window.hostEvent=data=>handler({data}),postMessage:m=>{window.sendToHost(m).catch(e=>{window.testHostError=e.message;});}}};});
   await page.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{revision,catalogue:{races:[{code:'nu',name:'Nuian'}],families:[{id:'cloth',entries}]},assetPlan,names:{}}});if(file==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
   await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.piece');await page.check('#organize-mode');return page;
  }
  const left=await open(),right=await open();await left.locator('#piece-search').fill('cloth01');await right.locator('#piece-search').fill('cloth02');await left.waitForTimeout(180);await right.waitForTimeout(180);
  await left.locator('#new-sorter-window').click();if(!messages.some(m=>m.kind==='newSetPreview'))throw Error('New sorter window shortcut did not reach the host');
  const original=entries[0].cells.nu_m.parts[0].cdf;
  async function transfer(sourcePage,targetPage,sourcePath,plainOnly=false,shiftKey=false){
   const drag=await sourcePage.evaluateHandle(()=>new DataTransfer());
   await sourcePage.locator('.piece[data-path="'+sourcePath+'"]').dispatchEvent('dragstart',{dataTransfer:drag});
   const data=await drag.evaluate(dt=>Object.fromEntries(dt.types.map(type=>[type,dt.getData(type)])));
   const incoming=await targetPage.evaluateHandle(({data,plainOnly})=>{const transfer=new DataTransfer();for(const [type,value] of Object.entries(data))if(!plainOnly||type==='text/plain')transfer.setData(type,value);return transfer;},{data,plainOnly});
   const drop=targetPage.locator('td .male-assets').first();await drop.dispatchEvent('dragover',{dataTransfer:incoming});if(!await drop.evaluate(e=>e.classList.contains('drop-target')))throw Error('Other-window drag was not accepted on the target');await drop.dispatchEvent('drop',{dataTransfer:incoming,shiftKey});return data;
  }
  const first=await transfer(left,right,original);await right.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');await left.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');
  if(saved!==1||!await right.locator('tr[data-row-id="row2"] .piece[data-path="'+original+'"]').count()||await left.locator('tr[data-row-id="row1"] .piece[data-path="'+original+'"]').count())throw Error('Swap did not synchronize both filtered windows');
  if(await left.locator('#piece-search').inputValue()!=='cloth01'||await right.locator('#piece-search').inputValue()!=='cloth02')throw Error('Other window refresh changed an independent search');
  await transfer(right,left,original,true,true);await left.waitForFunction(path=>!!document.querySelector('tr[data-row-id="row1"] .piece[data-path="'+path+'"]'),original);if(saved!==2)throw Error('Plain-text cross-WebView fallback did not save the move');
  // An old payload must not be accepted after another window has saved changes.
  const stale=await right.evaluateHandle(data=>{const dt=new DataTransfer();dt.setData('text/plain',data['text/plain']);return dt;},first);await right.locator('td .male-assets').first().dispatchEvent('drop',{dataTransfer:stale});if(saved!==2)throw Error('Stale drag changed assignments');if(!await right.locator('#render-status').textContent().then(t=>t.includes('changed during this drag')))throw Error('Stale drag explanation missing');
  const unrelated=await right.evaluateHandle(()=>{const dt=new DataTransfer();dt.setData('text/plain','not an equipment piece');return dt;});await right.locator('td .male-assets').first().dispatchEvent('drop',{dataTransfer:unrelated});if(saved!==2)throw Error('Unrelated external text changed assignments');
  if(errors.length)throw Error(errors.join('\n'));for(const page of pages)if(await page.evaluate(()=>window.testHostError))throw Error(await page.evaluate(()=>window.testHostError));
  console.log('PASS: new-window shortcut, two independent searches, cross-window swap and variant move, text-only native transfer fallback, both-window refresh and stale/unrelated drop rejection.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
