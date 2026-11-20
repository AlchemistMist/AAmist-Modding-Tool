// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path'),fs=require('fs');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try{
  const page=await browser.newPage({viewport:{width:1600,height:950}}),errors=[];page.on('pageerror',e=>errors.push(e.message));
  const piece=(race,family)=>({part:'ar',cdf:`objects/${race}_m_ar_${family}.cdf`});
  const entries=['both','diffuse','chr','neither'].map(name=>({id:name,name,rowId:name,cells:{nu_m:{parts:[piece('nu',name)]}}}));
  entries.push({id:'missing',name:'missing',rowId:'missing',cells:{wa_m:{parts:[piece('wa','missing')]}}},{id:'daru',name:'daru',rowId:'daru',cells:{da_m:{parts:[piece('da','daru')]}}});
  entries.find(e=>e.id==='neither').cells.wa_m={parts:[piece('wa','neither')]};
  for(const race of ['nu','wa'])entries.find(e=>e.id==='neither').cells[race+'_f']={parts:[{part:'ar',cdf:`objects/${race}_f_ar_neither.cdf`}]};
  const plans=entries.flatMap(e=>Object.entries(e.cells).flatMap(([ctx,c])=>c.parts.map(p=>({AssetId:e.name,SourceToken:`ar_${e.name}`,RowId:e.rowId,Family:e.name,Gender:'m',PlannedName:`ar_${e.name}`}))));
  await page.addInitScript(()=>{window.messages=[];let receiver;window.chrome={webview:{addEventListener:(_,fn)=>receiver=fn,postMessage:m=>{window.messages.push(m);if(m.kind==='getAssetHoverDetails'){const name=m.cdf.match(/ar_(.+)\.cdf/)[1];setTimeout(()=>receiver({data:{kind:'assetHoverDetails',cdf:m.cdf,revision:m.revision,reference:{Chr:'example.chr',Diffuse:'example_df.dds'},ownership:{ChrOwner:['both','chr'].includes(name),DiffuseOwner:['both','diffuse'].includes(name)}}}),0);}}}};});
  await page.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{catalogue:{races:[{code:'nu',name:'Nuian'},{code:'wa',name:'Warborn'},{code:'fa',name:'Fairy'},{code:'da',name:'Daru'}],families:[{id:'all',entries}]},assetPlan:plans,comments:{'asset:both':{Note:'Keep this comment',Action:''}},names:{},revision:'rev1'}});if(file==='theme.css')return route.fulfill({body:':root{'+[...fs.readFileSync(path.join(__dirname,'../Themes/DarkTheme.xaml'),'utf8').matchAll(/x:Key="Theme\.([^"]+)" Color="([^"]+)"/g)].map(m=>'--'+m[1]+':'+m[2]).join(';')+'}',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
  await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.ownership-mark.both');
  if(await page.locator('.ownership-mark.both').count()!==1||await page.locator('.ownership-mark.diffuse').count()!==1||await page.locator('.ownership-mark.chr').count()!==1)throw Error('Owner dots must load without hovering');
  if(await page.locator('[data-path$="ar_neither.cdf"] .ownership-mark').count())throw Error('Consumer must not have an owner dot');
  const missing=page.locator('.missing-piece');if(await missing.count()!==1)throw Error('Other-race family must be visible, Daru excluded');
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
  if(errors.length)throw Error(errors.join('\n'));console.log('PASS: current-owner dots, other-race missing slots and tooltips, Daru isolation, no missing-piece render, 32 px icons.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
