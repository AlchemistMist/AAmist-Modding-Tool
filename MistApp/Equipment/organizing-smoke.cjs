// Author: AAmistAI
const {chromium}=require('playwright'),fs=require('fs'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try {const page=await browser.newPage();const errors=[];page.on('pageerror',e=>errors.push(e.message));
 let revision='rev1';const catalogue={races:[{code:'nu',name:'Nuian'}],families:[{id:'sets__blue',entries:[{id:'blue01',name:'blue01',rowId:'row-blue',cells:{nu_m:{parts:[{part:'ar',cdf:'objects/nu_m_ar_blue01.cdf'},{part:'gv',cdf:'objects/nu_m_gv_blue01.cdf'}]}}},{id:'red01',name:'red01',rowId:'row-red',cells:{nu_m:{parts:[{part:'gv',cdf:'objects/nu_m_gv_red01.cdf'}]}}}]}]};
 const assetPlan=[{AssetId:'asset-chest',SourceToken:'ar_blue01',RowId:'row-blue',Family:'blue01',PlannedName:'ar_blue01'},{AssetId:'asset-gloves',SourceToken:'gv_blue01',RowId:'row-blue',Family:'blue01',PlannedName:'gv_blue01'},{AssetId:'asset-red',SourceToken:'gv_red01',RowId:'row-red',Family:'red01',PlannedName:'gv_red01'}];
 await page.addInitScript(()=>{window.messages=[];window.listeners=[];window.chrome={webview:{postMessage:m=>window.messages.push(m),addEventListener:(name,cb)=>window.listeners.push(cb)}};});
 await page.route('http://equipment.test/**',async route=>{const name=new URL(route.request().url()).pathname.slice(1);if(name==='data')return route.fulfill({json:{revision,catalogue,assetPlan,names:{}}});if(name==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',name)});});
 await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.piece');await page.check('#organize-mode');
 await page.getByRole('button',{name:'Chest: blue01 (Male)',exact:true}).click();await page.click('#edit-set');await page.fill('#edit-family','elite');await page.fill('#edit-index','09');await page.getByRole('button',{name:'Save plan',exact:true}).click();
 let message=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));if(message.operation!=='renameSet'||message.rowId!=='row-blue'||message.name!=='elite09'||message.revision!=='rev1')throw Error('Rename command lost stable identity');
 await page.evaluate(()=>window.listeners.forEach(cb=>cb({data:{kind:'organizationError',message:'Occupied target'}})));if(!await page.locator('#edit-error').textContent().then(t=>t.includes('Occupied')))throw Error('Organization errors must stay visible');
 await page.getByRole('button',{name:'Save plan',exact:true}).click();
 catalogue.families[0].entries[0].id='elite09';catalogue.families[0].entries[0].name='elite09';for(const p of assetPlan.filter(p=>p.RowId==='row-blue')){p.Family='elite09';p.PlannedName=p.SourceToken.split('_')[0]+'_elite09';}revision='rev2';
 await page.evaluate(()=>window.listeners.forEach(cb=>cb({data:{kind:'sessionCommandAccepted',command:'organize',requestId:window.messages.findLast(m=>m.kind==='organize').requestId}}))); await page.evaluate(()=>window.listeners.forEach(cb=>cb({data:{kind:'organizationUpdated'}})));await page.getByRole('button',{name:'Chest: elite09 (Male)',exact:true}).waitFor();
 if(await page.locator('#asset-editor').evaluate(d=>d.open))throw Error('Successful organization should close editor');
 if(!await page.getByRole('button',{name:'Chest: elite09 (Male)',exact:true}).getAttribute('title').then(t=>t.includes('Source: ar_blue01')&&t.includes('Planned: ar_elite09')))throw Error('Source/planned names must stay distinct');
 const transfer=await page.evaluateHandle(()=>new DataTransfer());await page.getByRole('button',{name:'Gloves: elite09 (Male)',exact:true}).dispatchEvent('dragstart',{dataTransfer:transfer});
 await page.getByRole('button',{name:'Gloves: red01 (Male)',exact:true}).locator('..').dispatchEvent('drop',{dataTransfer:transfer});message=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));
 if(message.operation!=='movePiece'||message.assetId!=='asset-gloves'||message.targetRowId!=='row-red'||!message.swap)throw Error('Drag/drop move/swap command failed');
 const count=await page.evaluate(()=>window.messages.filter(m=>m.kind==='organize').length);await page.getByRole('button',{name:'Chest: elite09 (Male)',exact:true}).locator('..').dispatchEvent('drop',{dataTransfer:transfer});if(await page.evaluate(()=>window.messages.filter(m=>m.kind==='organize').length)!==count)throw Error('Cross-slot drop should be blocked');
 await page.click('#show-changes');await page.evaluate(()=>window.listeners.forEach(cb=>cb({data:{kind:'sessionHistory',entries:[{Description:'Moved / swapped piece',CreatedUtc:'2026-11-08'}]}})));
 const text=await page.locator('#changes-list').textContent();if(!text.includes('Moved / swapped piece'))throw Error('Session history record missing');
 if(errors.length)throw Error(errors.join('\n'));console.log('PASS: visual rename/index editing, stable source/planned names, revision-protected commands, same-slot drag/swap, cross-slot rejection and session-history display.');
 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});
