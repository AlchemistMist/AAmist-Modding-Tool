// Author: AAmistAI
const {chromium}=require('playwright'),fs=require('fs'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try {const page=await browser.newPage({viewport:{width:1400,height:900}});const errors=[];page.on('pageerror',e=>errors.push(e.message));
 await require('./prompt-menu-smoke.cjs').installPromptBridge(page);
 await page.addInitScript(()=>{window.chrome??={};window.chrome.webview={postMessage:message=>window.lastPrompt=message};});
 async function copyAsset(target,id) {
  await target.click({button:'right'});await page.getByRole('menuitem',{name:'Copy for Prompt'}).click();
  const msg=await page.evaluate(()=>window.lastPrompt);
  if(msg?.kind!=='mist.copyForPrompt'||!msg.fields.some(([k,v])=>k==='Entry'&&v===id))throw Error('Wrong asset context: '+JSON.stringify(msg));
 }
 const entry={id:'cape_test01',name:'cape_test01',cells:{nu_m:{image:'images/test.png',parts:[{part:'cp',cdf:'objects/nu_m_cp_cape_test01.cdf'}]}}};
 const catalogue={races:[{code:'nu',name:'Nuian'}],families:[{id:'capes__test',name:'Test cape',entries:[entry]}]};
 await page.route('http://equipment.test/**',async route=>{
  const name=new URL(route.request().url()).pathname.slice(1);
  if(name==='data')return route.fulfill({json:{catalogue,names:{}}});
  if(name==='asset-details')return route.fulfill({json:{files:[{sourceKind:'CDF',sourceFile:'nu_m_cp_cape_test01.cdf',model:'nu_m_cp_cape_test01.chr',material:'cape_test01.mtl',textures:[{map:'Diffuse',name:'cape_test01_df.dds',missing:false},{map:'Normalmap',name:'cape_test01_ddn.dds',missing:true}],warnings:[]}]}});
  if(name==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});
  if(name==='images/test.png')return route.fulfill({body:'<svg xmlns="http://www.w3.org/2000/svg" width="240" height="300"><rect width="240" height="300"/></svg>',contentType:'image/svg+xml'});
  return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',name)});
 });
 await page.goto('http://equipment.test/viewer.html');await page.waitForFunction(()=>document.querySelector('#families .grid img')?.naturalWidth>0);
 const opener=page.locator('#families .grid img').first();await copyAsset(page.locator('#families summary').first(),entry.id);await opener.click();await page.locator('#zoom[open]').waitFor();await page.waitForFunction(()=>document.getElementById('parts').textContent.includes('cape_test01.chr'));
 await page.evaluate(()=>window.lastPrompt=null);await copyAsset(page.locator('#zoom-title'),entry.id);
 const details=await page.locator('#parts').textContent();if(details.includes('objects/')||!details.includes('cape_test01.mtl')||!details.includes('cape_test01_df.dds')||!details.includes('(missing)'))throw Error('Filename details are incorrect');
 const viewport=page.locator('#zoom-viewport');const initial=await page.locator('#zoom-level').textContent();await viewport.hover();await page.mouse.wheel(0,-400);await page.waitForFunction(v=>document.getElementById('zoom-level').textContent!==v,initial);
 const bounds=await viewport.boundingBox();const before=await page.locator('#large').getAttribute('style');
 await page.mouse.move(bounds.x+bounds.width/2,bounds.y+bounds.height/2);await page.mouse.down();await page.mouse.move(bounds.x+bounds.width/2+100,bounds.y+bounds.height/2+60,{steps:8});await page.mouse.up();
 await page.waitForFunction(v=>document.getElementById('large').getAttribute('style')!==v,before);
 await page.click('#zoom-fit');await page.waitForFunction(()=>document.getElementById('large').style.transform.includes('translate(0px, 0px)'));
 await page.click('#parts h4');if(!await page.locator('#zoom').evaluate(d=>d.open))throw Error('Inside clicks must not close the popup');
 await page.keyboard.press('Escape');await page.waitForFunction(()=>!document.getElementById('zoom').open);
 await opener.click();await page.locator('#zoom[open]').waitFor();await page.mouse.click(4,4);await page.waitForFunction(()=>!document.getElementById('zoom').open);
 await opener.focus();await page.keyboard.press('Enter');await page.locator('#zoom[open]').waitFor();
 const area=await viewport.boundingBox();await page.mouse.move(area.x+area.width/2,area.y+area.height/2);await page.mouse.down();await page.mouse.move(4,4,{steps:8});await page.mouse.up();
 if(!await page.locator('#zoom').evaluate(d=>d.open))throw Error('Dragging outside must not count as a backdrop click');
 await page.keyboard.press('Escape');if(errors.length)throw Error(errors.join('\n'));
 console.log('PASS: popup filename metadata, missing texture labels, wheel zoom, pointer drag, Fit, Escape, outside close, inside-click retention and keyboard opening.');
 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});
