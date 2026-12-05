// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path'),fs=require('fs');
const {installPromptBridge,openPromptMenu}=require('./prompt-menu-smoke.cjs');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try{
  const page=await browser.newPage({viewport:{width:2400,height:1100}}),errors=[];page.on('pageerror',e=>errors.push(e.message));
  await installPromptBridge(page);
  const entries=[1,2,3].map(i=>({id:'cloth0'+i,name:'cloth0'+i,rowId:'row'+i,cells:{nu_m:{parts:[{part:'ar',cdf:`objects/nu_m_ar_cloth0${i}.cdf`}]},nu_f:{parts:[{part:'ar',cdf:`objects/nu_f_ar_cloth0${i}.cdf`},{part:'pt',cdf:`objects/nu_f_pt_pants0${i}.cdf`},{part:'pt',cdf:`objects/nu_f_pt_skirt0${i}.cdf`}]}}}));entries.push({id:'cloth04',name:'cloth04',rowId:'empty',cells:{}});
  const assetPlan=entries.flatMap(e=>Object.entries(e.cells).flatMap(([ctx,cell])=>cell.parts.map(p=>({AssetId:ctx+'|'+p.cdf,SourceToken:path.basename(p.cdf,'.cdf').slice(5),RowId:e.rowId,Family:e.name,Gender:ctx.endsWith('_m')?'m':'f',PlannedName:path.basename(p.cdf,'.cdf')}))));
  await page.addInitScript(()=>{window.messages=[];let receiver;window.chrome={webview:{addEventListener:(kind,fn)=>receiver=fn,postMessage:m=>{window.messages.push(m);if(m.kind==='organize')setTimeout(()=>receiver({data:{kind:'organizationUpdated'}}),0);if(m.kind==='renderPreview')setTimeout(()=>receiver({data:{kind:'previewReady',requestId:m.requestId}}),0);}}};});
  await page.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{catalogue:{races:[{code:'nu',name:'Nuian'}],families:[{id:'cloth',entries}]},assetPlan,names:{},revision:'rev1'}});if(file==='theme.css')return route.fulfill({body:':root{'+[...fs.readFileSync(path.join(__dirname,'../Themes/DarkTheme.xaml'),'utf8').matchAll(/x:Key="Theme\.([^"]+)" Color="([^"]+)"/g)].map(m=>'--'+m[1]+':'+m[2]).join(';')+'}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
  await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.piece');
  const row=page.locator('tr[data-index="0"]');if(await row.locator('.piece').count()!==4)throw Error('Both genders and female variants must be visible together');
  const layout=()=>row.locator('td').first().locator('.gender-block').evaluateAll(nodes=>nodes.map(n=>{const r=n.getBoundingClientRect();return {x:r.x,y:r.y,height:r.height};}));
  let boxes=await layout();if(Math.abs(boxes[0].y-boxes[1].y)>1||boxes[1].x<=boxes[0].x)throw Error('Wide layout must show Male then Female side by side');
  await page.screenshot({path:path.join(__dirname,'../../artifacts/set-sorter-wide.png')});
  await page.setViewportSize({width:720,height:1100});await page.waitForFunction(()=>!document.getElementById('piece-grid').classList.contains('gender-stacked'));if(!await page.locator('#piece-head .gender-head-f').first().isVisible())throw Error('Both gender headers must remain visible');boxes=await layout();if(Math.abs(boxes[0].y-boxes[1].y)>1||boxes[1].x<=boxes[0].x)throw Error('Narrow layout must keep both genders on the same row');
  await page.screenshot({path:path.join(__dirname,'../../artifacts/set-sorter-narrow.png')});
  if(await page.locator('tr[data-index="3"] .gender-assets').count()<4)throw Error('Empty inserted rows must remain available as drop targets');
  await page.check('#organize-mode');const female=row.locator('.family-gender[data-gender="f"]');
  const copied=Object.fromEntries((await openPromptMenu(female,'Insert row below')).fields);
  if(copied['Family row ID']!=='row1'||copied.Gender!=='Female')throw Error('Prompt context must describe the right-clicked gender and row');
  let command=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));if(command.operation!=='insertRow'||command.rowId!=='row1'||command.placement!=='below')throw Error('Row insertion command incorrect');await page.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');
  const drag=await page.evaluateHandle(()=>new DataTransfer());await row.locator('.family-gender[data-gender="m"]').dispatchEvent('dragstart',{dataTransfer:drag});await page.locator('tr[data-index="2"] .family-gender[data-gender="m"]').dispatchEvent('drop',{dataTransfer:drag});
  command=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));if(command.operation!=='reorderFamily'||command.gender!=='m'||command.targetRowId!=='row3')throw Error('Family drag must identify only the selected gender');await page.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');
  const count=await page.evaluate(()=>window.messages.filter(m=>m.kind==='organize').length);await page.locator('tr[data-index="2"] .family-gender[data-gender="f"]').dispatchEvent('drop',{dataTransfer:drag});if(await page.evaluate(()=>window.messages.filter(m=>m.kind==='organize').length)!==count)throw Error('Family drop must not change source gender');
  const pieceDrag=await page.evaluateHandle(()=>new DataTransfer());await row.locator('.piece').filter({hasText:''}).first().dispatchEvent('dragstart',{dataTransfer:pieceDrag});await page.locator('tr[data-index="1"] td .male-assets').first().dispatchEvent('drop',{dataTransfer:pieceDrag,shiftKey:true});command=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));if(command.operation!=='moveVariant'||command.gender!=='m')throw Error('Shift-drop must add a gender-specific variant');
  await page.getByRole('button',{name:'Chest: cloth01 (Female)',exact:true}).click();await page.waitForFunction(()=>window.messages.some(m=>m.kind==='renderPreview'));const render=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='renderPreview'));if(render.context!=='nu_f'||render.parts.some(p=>p.cdf.includes('_m_')))throw Error('Female selection must render only the female context');
  if(errors.length)throw Error(errors.join('\n'));
  console.log('PASS: both genders, independent variants, responsive same-row gender groups, empty drop targets, edit-mode insertion, gender-only family reorder, cross-gender rejection, variant moves and female preview context.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
