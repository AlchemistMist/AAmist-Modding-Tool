// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path'),fs=require('fs');
const {installPromptBridge,openPromptMenu}=require('./prompt-menu-smoke.cjs');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try{
  const page=await browser.newPage({viewport:{width:1600,height:950}}),errors=[];page.on('pageerror',e=>errors.push(e.message));
  await installPromptBridge(page);
  let liveFiles=false;
  const piece=(race,family)=>({part:'ar',cdf:`objects/${race}_m_ar_${family}.cdf`,compact:{primaryId:81,secondaryIds:[95],status:'linked'}});
  const entries=['both','diffuse','chr','neither'].map(name=>({id:name,name,rowId:name,cells:{nu_m:{parts:[piece('nu',name)]}}}));
  entries.push({id:'missing',name:'missing',rowId:'missing',cells:{wa_m:{parts:[piece('wa','missing')]}}},{id:'daru',name:'daru',rowId:'daru',cells:{da_m:{parts:[piece('da','daru')]}}});
  entries.find(e=>e.id==='neither').cells.wa_m={parts:[piece('wa','neither')]};
  for(const race of ['nu','wa'])entries.find(e=>e.id==='neither').cells[race+'_f']={parts:[{part:'ar',cdf:`objects/${race}_f_ar_neither.cdf`}]};
  const orderEntries=['order01','order03'].map(name=>({id:name,name,rowId:name,cells:{nu_m:{parts:[piece('nu',name)]}}}));
  const plans=entries.flatMap(e=>Object.entries(e.cells).flatMap(([ctx,c])=>c.parts.map(p=>({AssetId:e.name,SourceToken:`ar_${e.name}`,RowId:e.rowId,Family:e.name,Gender:'m',PlannedName:`ar_${e.name}`}))));
  await page.addInitScript(()=>{window.messages=[];let receiver;window.receiveMist=data=>receiver({data});window.chrome={webview:{addEventListener:(_,fn)=>receiver=fn,postMessage:m=>{window.messages.push(m);if(m.kind==='getAssetHoverDetails'){const name=m.cdf.match(/ar_(.+)\.cdf/)[1];setTimeout(()=>receiver({data:{kind:'assetHoverDetails',cdf:m.cdf,revision:m.revision,reference:{Chr:'example.chr',Diffuse:'example_df.dds'},ownership:{ChrOwner:['both','chr'].includes(name),DiffuseOwner:['both','diffuse'].includes(name)}}}),0);}
   if(m.kind.startsWith('texture')){
    const bitmap=document.createElement('canvas');bitmap.width=bitmap.height=8;bitmap.getContext('2d').fillRect(0,0,8,8);
    const payload=m.kind==='textureMaps'?{maps:[{Slot:'Diffuse',Path:'objects/example.dds'}]}:
     m.kind==='textureImage'?{image:bitmap.toDataURL()}:{edges:[[[0,0],[1,1]]]};
    queueMicrotask(()=>receiver({data:{kind:m.kind,requestId:m.requestId,...payload}}));
   }
  }}};});
  await page.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{liveFiles,catalogue:{races:[{code:'nu',name:'Nuian'},{code:'wa',name:'Warborn'},{code:'fa',name:'Fairy'},{code:'da',name:'Daru'}],families:liveFiles?[{id:'sets/first',name:'first',section:'sets',entries:entries.slice(0,1)},{id:'sets/second',name:'second',section:'sets',entries:entries.slice(1)},{id:'sets/order',name:'order',section:'sets',entries:orderEntries}]:[{id:'all',name:'All',section:'sets',entries}]},assetPlan:plans,comments:{'asset:both':{Note:'Keep this comment',Action:''}},names:{},revision:'rev1'}});if(file==='theme.css')return route.fulfill({body:':root{'+[...fs.readFileSync(path.join(__dirname,'../Themes/DarkTheme.xaml'),'utf8').matchAll(/x:Key="Theme\.([^"]+)" Color="([^"]+)"/g)].map(m=>'--'+m[1]+':'+m[2]).join(';')+'}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
  await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.ownership-mark.both');
  if(await page.locator('.ownership-mark.both').count()!==1||await page.locator('.ownership-mark.diffuse').count()!==1||await page.locator('.ownership-mark.chr').count()!==1)throw Error('Owner dots must load without hovering');
  if(await page.locator('[data-path$="ar_neither.cdf"] .ownership-mark').count())throw Error('Consumer must not have an owner dot');
  const missing=page.locator('.missing-piece');if(await missing.count()!==1)throw Error('Other-race family must be visible, Daru excluded');
  const sample=Object.fromEntries((await openPromptMenu(missing)).fields);
  if(sample['Available races']!=='Warborn'||!sample['Example CDF (Warborn)'].endsWith('ar_missing.cdf'))throw Error('Missing piece prompt context must describe availability');
  const context=await openPromptMenu(page.locator('[data-path$="ar_both.cdf"]'),'Show families with same CHR + diffuse');
  if(Object.fromEntries(context.fields).CDF!=='objects/nu_m_ar_both.cdf')throw Error('Prompt context must carry the clicked CDF');
  const related=await page.evaluate(()=>window.messages.find(m=>m.kind==='openSharedFamilies'));
  if(related?.context!=='nu_m'||!related.includeDiffuse)throw Error('Native related-family action must preserve race, gender and diffuse filter');
  await missing.hover();await page.waitForFunction(()=>{const t=document.getElementById('asset-tooltip');return !t.hidden&&t.textContent.includes('Available races: Warborn')&&t.textContent.includes('ar_missing.cdf')&&t.textContent.includes('example_df.dds');});
  if(await page.locator('.missing-race-slot').count()!==5)throw Error('Both missing selected-race and missing other-race slots need outlines');
  if(await page.locator('[data-row-id="neither"] .missing-race-slot[data-gender="m"]').count())throw Error('Male Fairy must not make complete male coverage red');
  if(await page.locator('[data-row-id="neither"] .missing-race-slot[data-gender="f"]').count()!==1)throw Error('Female Fairy must remain part of coverage');
  await page.locator('[data-path$="ar_both.cdf"]').hover();
  await page.waitForFunction(()=>{const t=document.getElementById('asset-tooltip');return !t.hidden&&t.textContent.includes('Missing races (Male): Warborn')&&t.textContent.includes('example_df.dds')&&t.textContent.includes('Keep this comment');});
  await missing.click();if(await page.evaluate(()=>window.messages.some(m=>m.kind==='renderPreview')))throw Error('Missing piece must not render other-race geometry');
  await page.locator('#icon-size').fill('32');await page.locator('#icon-size').dispatchEvent('input');await page.waitForFunction(()=>document.querySelector('.piece').getBoundingClientRect().width<=32);
  await page.waitForSelector('.ownership-mark.both');if(await page.locator('[data-path$="ar_both.cdf"] .comment-dots .note').count()!==1)throw Error('Owner and comment marks must coexist');
  await page.screenshot({path:path.join(__dirname,'../../artifacts/armour-manager-small.png')});
  await page.selectOption('#race','fa');await page.waitForSelector('.missing-piece');
  if(await page.locator('.missing-race-slot[data-gender="m"],.gender-block[data-gender="m"] .missing-piece').count())throw Error('Selected Male Fairy must not show missing-slot warnings');
  if(await page.locator('.missing-race-slot[data-gender="f"]').count()!==1)throw Error('Selected Female Fairy must still show missing slots');
  await page.selectOption('#race','da');await page.waitForFunction(()=>document.querySelectorAll('.piece').length===1&&document.querySelector('.piece').dataset.path.includes('da_m'));
  if(await page.locator('.missing-piece,.missing-race-slot').count())throw Error('Daru must not show other-race placeholders or coverage warnings');
  liveFiles=true;await page.reload();
  const livePiece=page.locator('.piece[data-path$="nu_m_ar_both.cdf"]');
  if(await page.locator('footer').count())throw Error('Live manager must not reserve a footer');
  const heading=await page.locator('header h2').boundingBox(),toolbar=await page.locator('#new-sorter-window').boundingBox();
  if(!heading||!toolbar||Math.abs((heading.y+heading.height/2)-(toolbar.y+toolbar.height/2))>4)throw Error('Title and toolbar must share one row');
  if(!await page.locator('.viewport-toolbar #clear-set').count())throw Error('Clear selection must sit next to Reset');
  await livePiece.click({button:'right'});
  const liveMenu=page.getByRole('menu',{name:'Armour context'});
  await liveMenu.getByRole('menuitem',{name:'Copy for Prompt',exact:true}).click();
  const copied=await page.evaluate(()=>Object.fromEntries(window.messages.find(m=>m.kind==='mist.copyForPrompt')?.fields||[]));
  if(copied.CDF!=='objects/nu_m_ar_both.cdf'||copied['Primary Compact asset ID']!=='81'||copied['Secondary Compact asset IDs']!=='95')
   throw Error('Live menu must copy the clicked CDF and its Compact links');
  await livePiece.click({button:'right'});
  await liveMenu.getByRole('menuitem',{name:'Inspect dependencies',exact:true}).click();
  if(!await page.evaluate(()=>window.messages.some(m=>m.kind==='inspectWearable'&&m.cdf==='objects/nu_m_ar_both.cdf')))
   throw Error('Live menu must keep existing asset actions');
  await livePiece.click({button:'right'});
  await liveMenu.getByRole('menuitem',{name:'Draft move for this piece',exact:true}).click();
  if(!await page.evaluate(()=>window.messages.some(m=>m.kind==='openFamilyDraft'&&m.scope==='Piece'&&m.cdf==='objects/nu_m_ar_both.cdf')))
   throw Error('The family draft must receive the clicked CDF and scope');
  if(await page.locator('#gender-male').isVisible()||await page.locator('#icon-size').isVisible())throw Error('Live layout must not show the old preview controls');
  await page.locator('#wearable-filters #piece-search').fill('both');
  await page.waitForSelector('.folder-no-matches[title="sets/second"]',{state:'visible'});
  if(await page.locator('#piece-count').textContent()!=='1 families')throw Error('Search must filter the grid and dim the nonmatching folder');
  await livePiece.click();
  await page.waitForSelector('#texture-canvas',{state:'visible'});
  await page.locator('#texture-uv').check();
  await page.waitForFunction(()=>window.messages.some(m=>m.kind==='textureUv'&&m.cdf==='objects/nu_m_ar_both.cdf'&&m.path==='objects/example.dds'));
  await page.getByRole('button',{name:'Piece info',exact:true}).click();
  if(!await page.locator('#piece-info').isVisible()||!(await page.locator('#piece-info').textContent()).includes('81'))throw Error('Piece info must show the selected CDF link');
  const divider=page.locator('#texture-divider'), before=(await page.locator('#texture-preview').boundingBox()).height;
  await divider.press('ArrowUp');
  await page.waitForFunction(h=>document.querySelector('#texture-preview').getBoundingClientRect().height>h+5,before);
  await page.locator('#piece-search').fill('');
  await page.locator('#draft-grid-mode').check();
  await livePiece.dragTo(page.locator('[data-row-id="diffuse"] .male-assets'));
  await page.waitForFunction(()=>window.messages.some(m=>m.kind==='stageSlotDraft'&&m.sourceCdf==='objects/nu_m_ar_both.cdf'&&m.targetCdf==='objects/nu_m_ar_diffuse.cdf'));
  await page.evaluate(()=>window.receiveMist({kind:'familyDraftState',moves:[]}));
  await page.getByRole('button',{name:'order01 Sets / order',exact:true}).click();
  await page.locator('#live-reindex-target').selectOption('objects/nu_m_ar_order03.cdf');
  await page.getByRole('button',{name:'Stage reorder',exact:true}).click();
  await page.waitForFunction(()=>window.messages.some(m=>m.kind==='stageFamilyReorder'&&m.sourceCdf==='objects/nu_m_ar_order01.cdf'&&m.targetCdf==='objects/nu_m_ar_order03.cdf'));
  await page.evaluate(()=>window.receiveMist({kind:'familyDraftState',moves:[
   {Source:'objects/nu_m_ar_order01.cdf',Target:'objects/nu_m_ar_order03.cdf'},
   {Source:'objects/nu_m_ar_order03.cdf',Target:'objects/nu_m_ar_order01.cdf'}
  ]}));
  await page.waitForFunction(()=>document.querySelector('[data-row-id="order03"]').dataset.index < document.querySelector('[data-row-id="order01"]').dataset.index);
  const draftSource='objects/wa_f_ar_neither.cdf';
  await page.waitForFunction(()=>window.messages.some(m=>m.kind==='renderPreview'));
  await page.evaluate(cdf=>window.receiveMist({kind:'previewDraftPiece',cdf}),draftSource);
  await page.waitForFunction(cdf=>window.messages.some(m=>m.kind==='textureImage'&&m.cdf===cdf),draftSource);
  await page.evaluate(()=>{
   const old=window.messages.find(m=>m.kind==='renderPreview');
   window.receiveMist({kind:'previewReady',requestId:old.requestId,native:true,hasGeometry:true});
  });
  await page.waitForFunction(cdf=>window.messages.some(m=>m.kind==='renderPreview'&&m.context==='wa_f'&&
   m.parts.length===1&&m.parts[0].cdf===cdf&&m.fit),draftSource);
  if(await page.locator('#race').inputValue()!=='wa')throw Error('A draft row must preview its source race');
  if(errors.length)throw Error(errors.join('\n'));console.log('PASS: live folder search, both gender grid, prompt context, texture/UV requests, and adjustable preview split.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
