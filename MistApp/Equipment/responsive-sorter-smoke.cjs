// Author: AAmistAI
const {chromium}=require('playwright'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try{
  const page=await browser.newPage({viewport:{width:2400,height:900}}),errors=[];page.on('pageerror',e=>errors.push(e.message));
  const slots=['hm','ar','gv','pt','bo','cp'];
  const entries=Array.from({length:1200},(_,i)=>({id:'cloth'+i,name:'cloth'+i,rowId:'row'+i,cells:Object.fromEntries(['m','f'].map(sex=>['nu_'+sex,{parts:slots.map(part=>({part,cdf:`objects/nu_${sex}_${part}_cloth${i}.cdf`}))}]))}));
  await page.addInitScript(()=>{window.chrome={webview:{addEventListener:()=>{},postMessage:()=>{}}};});
  await page.route('http://equipment.test/**',route=>{const file=new URL(route.request().url()).pathname.slice(1);if(file==='data')return route.fulfill({json:{catalogue:{races:[{code:'nu',name:'Nuian'}],families:[{id:'cloth',entries}]},names:{},revision:'rev1'}});if(file==='theme.css')return route.fulfill({body:'',contentType:'text/css'});return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',file)});});
  await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.piece');
  const geometry=()=>page.locator('.family-row').first().evaluate(row=>{const cells=[...row.querySelectorAll('.gender-block')],male=cells.find(n=>n.dataset.gender==='m').getBoundingClientRect(),female=cells.find(n=>n.dataset.gender==='f').getBoundingClientRect(),icon=row.querySelector('.piece').getBoundingClientRect();return {y:male.y,fy:female.y,x:male.x,fx:female.x,size:icon.width,height:icon.height};});
  const wide=await geometry();
  await page.setViewportSize({width:1100,height:900});await page.waitForFunction(size=>document.querySelector('.piece').getBoundingClientRect().width<size,wide.size);
  const narrow=await geometry();if(narrow.size<32||narrow.size>=wide.size||Math.abs(narrow.size-narrow.height)>1)throw Error('Icons must shrink as squares when window narrows');
  for(const width of [700,1600,2400]){await page.setViewportSize({width,height:900});await page.waitForFunction(()=>!document.getElementById('piece-grid').classList.contains('gender-stacked'));const g=await geometry();if(Math.abs(g.y-g.fy)>1||g.fx<=g.x)throw Error('Gender groups must remain side by side at '+width);}
  await page.waitForFunction(size=>document.querySelector('.piece').getBoundingClientRect().width>=size,wide.size);
  await page.locator('#piece-scroll').evaluate(e=>e.scrollTop=e.scrollHeight);await page.waitForFunction(()=>Number(document.getElementById('piece-scroll').dataset.loaded)>=1000);
  if(errors.length)throw Error(errors.join('\n'));console.log('PASS: automatic square icon resizing, always-paired gender rows at 700-2400 px, minimum-size horizontal scroll and 500-result continuation.');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
