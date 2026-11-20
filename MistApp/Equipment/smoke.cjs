// Author: AAmistAI
const { chromium } = require('playwright');
const fs=require('fs'); const path=require('path');
(async()=>{
const browser=await chromium.launch({headless:true, executablePath:process.env.EQUIPMENT_CHROMIUM || undefined});
 try { const page=await browser.newPage(); const errors=[];
page.on('pageerror',e=>errors.push(e.message));
const catalogue={races:[{code:'nu',name:'Nuian'},{code:'ha',name:'Harani'}],families:[{id:'capes__cape_bow',name:'Cape Bow',entries:Array.from({length:501},(_,i)=>({id:i===0?'cape_bow02':'fixture_'+i,name:i===0?'cape_bow02':'fixture_'+i,cells:{nu_m:{parts:[{part:'cp',cdf:'objects/nu_m_cp_'+(i===0?'cape_bow02':'fixture_'+i)+'.cdf'}]},nu_f:{parts:[{part:'cp',cdf:'objects/nu_f_cp_'+(i===0?'cape_bow02':'fixture_'+i)+'.cdf'}]}}}))}]};
const keys=['Family','SetName','Ilvl','Head','Chest','Gloves','Legs','Feet','Comment','AgentComment','Action'];
const row=Object.fromEntries(keys.map(k=>[k,'']));row.Family='cape_bow02';row.RowId='source-1';row.Comment='Round trip, "quoted"';
await page.addInitScript(()=>{window.testMessages=[];window.chrome={webview:{postMessage:m=>window.testMessages.push(m),addEventListener:()=>{}}};});
await page.route('http://equipment.test/**',async route=>{
const name=new URL(route.request().url()).pathname.slice(1);
if(name==='data')return route.fulfill({json:{revision:'revision-test',catalogue,rows:[row],names:{cape_bow02:['Mist merchant cape']}}});
if(name==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});
const file=path.join(__dirname,'../WebContent/Equipment',name);
if(fs.existsSync(file))return route.fulfill({path:file});
return route.fulfill({status:404,body:''});
});
await page.goto('http://equipment.test/sheet.html');await page.waitForSelector('canvas',{timeout:60000});await page.waitForTimeout(1500);
await page.click('#save');await page.waitForTimeout(500);
const saved=await page.evaluate(()=>window.testMessages.find(m=>m.kind==='save'));
if(!saved||saved.revision!=='revision-test'||saved.rows[0].Comment!==row.Comment)throw Error('Sheet round-trip failed: '+await page.locator('#status').textContent());
await page.goto('http://equipment.test/viewer.html');await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===501);
if(await page.locator('#filters details[open]').count())throw Error('Filter groups must start collapsed');
if(await page.locator('#families details[open]').count()!==501)throw Error('Show all must be on by default');
if(await page.locator('#show-entries').getAttribute('aria-pressed')!=='true')throw Error('Default Show all state missing');
if(await page.locator('#families table').count()>=20)throw Error('Offscreen grids should not be built eagerly');
if(await page.locator('#filters summary button').count())throw Error('Category toggle must be in the family button area');
await page.locator('#families>details').last().scrollIntoViewIfNeeded();
await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===501);
await page.waitForFunction(()=>document.querySelector('#families>details:nth-child(500) table')!==null);
await page.locator('#filters summary').click();
await page.getByRole('button',{name:'Hide capes entries',exact:true}).click();
await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===0);
if(await page.locator('#filters details[open]').count()!==1)throw Error('Category toggle changed its button group');
await page.getByRole('button',{name:'Show capes entries',exact:true}).press('Enter');
await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===501);
await page.fill('#search','cape_bow02');await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===1);
await page.click('#clear-search');
await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===501);
if(await page.inputValue('#search')!==''||!await page.locator('#search').evaluate(e=>e===document.activeElement))throw Error('Clear search must clear and focus input');
if(await page.locator('#clear-search').isVisible())throw Error('Clear button should hide on empty input');
await page.fill('#search','cape_bow02');await page.waitForFunction(()=>document.querySelectorAll('#families>details').length===1);
await page.click('#show-entries');await page.waitForFunction(()=>document.querySelectorAll('#families>details[open]').length===1);
await page.click('#collapse-entries');await page.waitForFunction(()=>document.querySelectorAll('#families>details[open]').length===0);
await page.locator('#families summary').click();await page.waitForSelector('#families table');
if(await page.locator('#families th').count()!==catalogue.races.length)throw Error('Unexpected gender column');
if(await page.locator('.gender').count()!==2)throw Error('Gender overlays missing');
if(!await page.locator('#families summary').textContent().then(s=>s.includes('Mist merchant cape')))throw Error('Item names missing');
if(errors.length)throw Error(errors.join('\n'));
console.log('PASS: Univer loads offline, sheet values round-trip, viewer batches 500, search clear/focus, default Show all, lazy previews, category button placement, show/hide, expand/collapse, item names/race rows/gender overlays.');
 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});

