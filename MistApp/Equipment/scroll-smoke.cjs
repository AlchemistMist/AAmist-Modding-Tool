// Author: AAmistAI
const {chromium}=require('playwright'),fs=require('fs'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try {
 const png=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+c6foAAAAASUVORK5CYII=','base64');
 const entries=Array.from({length:1600},(_,i)=>({id:'family_'+String(i).padStart(4,'0'),name:'family_'+String(i).padStart(4,'0'),cells:{nu_m:{image:'images/set-'+i+'.png',parts:['hm','ar','gv','pt','bo'].map(part=>({part,cdf:'objects/nu_m_'+part+'_family_'+i+'.cdf'}))},nu_f:{parts:['hm','ar','gv','pt','bo'].map(part=>({part,cdf:'objects/nu_f_'+part+'_family_'+i+'.cdf'}))}}}));
 const pieceImages=Object.fromEntries(entries.flatMap(e=>e.cells.nu_m.parts.map(p=>['nu_m|'+p.cdf,{image:'images/'+p.part+'-'+e.id+'.png',warnings:[]}])));
 const assetPlan=entries.flatMap(e=>e.cells.nu_m.parts.map(p=>({AssetId:e.id+'-'+p.part,SourceToken:p.cdf.split('/').pop().replace(/\.cdf$/,'').replace(/^nu_m_/,''),RowId:e.id,Family:e.id,PlannedName:p.part+'_'+e.id})));
 const catalogue={races:[{code:'nu',name:'Nuian'},{code:'ha',name:'Harani'}],families:[{id:'sets__families',name:'Families',entries}]};
 async function open(file,reply=false){
  const page=await browser.newPage({viewport:{width:1400,height:900}});let active=0,maxActive=0,requests=0;const seenImages=new Set();const errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  await page.addInitScript(reply=>{let receiver;window.messages=[];window.sendHost=m=>receiver?.({data:m});window.chrome={webview:{postMessage:m=>{window.messages.push(m);if(reply&&m.kind==='renderPreview')setTimeout(()=>receiver?.({data:{kind:'previewReady',requestId:m.requestId}}),0);},addEventListener:(kind,fn)=>receiver=fn}};},reply);
  await page.route('http://equipment.test/**',async route=>{
   const name=new URL(route.request().url()).pathname.slice(1);
   if(name==='data')return route.fulfill({json:{catalogue,names:{},pieceImages,assetPlan,rows:[],revision:'rev1'}});
   if(name==='theme.css')return route.fulfill({body:':root{}',contentType:'text/css'});
   if(name.startsWith('images/')){requests++;if(!seenImages.has(name)){seenImages.add(name);active++;maxActive=Math.max(maxActive,active);await new Promise(r=>setTimeout(r,20));active--;}return route.fulfill({body:png,contentType:'image/png'});}
   return route.fulfill({path:path.join(__dirname,'../WebContent/Equipment',name)});
  });
  await page.goto('http://equipment.test/'+file);return {page,errors,stats:()=>({maxActive,requests})};
 }
 const custom=await open('set-preview.html'),p=custom.page;await p.waitForSelector('.piece');
 if(await p.locator('#piece-list tr[data-index]').count()>40)throw Error('Custom grid mounts too many rows');
 const fullRange=await p.locator('#piece-scroll').evaluate(e=>e.scrollHeight);
 const rowHeight=await p.locator('.family-row').first().evaluate(e=>e.getBoundingClientRect().height);
 if(fullRange<1600*rowHeight)throw Error('Sorter scrollbar must reserve all 1600 rows immediately');
 if(await p.locator('#piece-scroll').getAttribute('data-loaded')!=='500')throw Error('Initial preparation must stay at 500 rows');
 for(const fraction of [.5,1,0]){
  await p.locator('#piece-scroll').evaluate((e,f)=>e.scrollTop=(e.scrollHeight-e.clientHeight)*f,fraction);
  await p.waitForFunction(f=>{const rows=[...document.querySelectorAll('#piece-list tr[data-index]')].map(e=>Number(e.dataset.index));return f===1?rows.includes(1599):f===0?rows.includes(0):rows.some(i=>i>700&&i<900);},fraction);
  if(Math.abs(await p.locator('#piece-scroll').evaluate(e=>e.scrollHeight)-fullRange)>2)throw Error('Loading another batch changed sorter scrollbar range');
 }
 await p.waitForFunction(()=>document.querySelector('.piece img')?.complete&&document.querySelector('.piece img')?.naturalWidth>0);
 await p.locator('.piece img').first().evaluate(img=>window.retainedImage=img);
 const chosen=await p.locator('.piece').first().getAttribute('aria-label');await p.locator('.piece').first().click();
 // Real wheel input after clicking must not be pulled back to the focused cached row.
 await p.locator('.piece').first().hover();let previous=0;
 for(let i=0;i<6;i++){
  await p.mouse.wheel(0,360);await p.waitForTimeout(100);
  const top=await p.locator('#piece-scroll').evaluate(e=>e.scrollTop);
  if(top<previous+100)throw Error('Selected piece trapped or reversed mouse-wheel scrolling');previous=top;
 }
 await p.locator('#piece-scroll').evaluate(e=>e.scrollTop=0);await p.waitForTimeout(100);
 await p.locator('#piece-scroll').evaluate(e=>e.scrollTop=2000);await p.waitForTimeout(100);await p.locator('#piece-scroll').evaluate(e=>e.scrollTop=0);await p.getByRole('button',{name:chosen,exact:true}).waitFor();
 if(!await p.getByRole('button',{name:chosen,exact:true}).locator('img').evaluate(img=>img===window.retainedImage&&img.complete))throw Error('Loaded thumbnail nodes were recreated on scroll');
 for(const offset of [9000,25000,60000]){await p.locator('#piece-scroll').evaluate((e,y)=>e.scrollTop=y,offset);await p.waitForTimeout(100);if(await p.locator('#piece-list tr[data-index]').count()>40)throw Error('Custom DOM grew during scroll');}
 await p.locator('#piece-scroll').evaluate(e=>e.scrollTop=e.scrollHeight);await p.waitForFunction(()=>Number(document.getElementById('piece-scroll').dataset.loaded)>=1000);
 await p.locator('#piece-scroll').evaluate(e=>e.scrollTop=0);await p.getByRole('button',{name:chosen,exact:true}).waitFor();
 if(await p.getByRole('button',{name:chosen,exact:true}).getAttribute('aria-pressed')!=='true')throw Error('Virtual rows lost selection');
 if(custom.stats().maxActive>2)throw Error('Piece thumbnails exceeded request budget');
 // Context switches must retain a deep position beyond the first result batch.
 const contextView=await open('set-preview.html',true),c=contextView.page;await c.waitForSelector('.piece');
 await c.locator('#piece-scroll').evaluate(e=>e.scrollTop=e.scrollHeight);await c.waitForFunction(()=>Number(document.getElementById('piece-scroll').dataset.loaded)===1600);
 await c.locator('#piece-scroll').evaluate(e=>e.scrollTop=e.scrollHeight*.65);await c.waitForTimeout(100);
 const position=()=>c.locator('#piece-scroll').evaluate(e=>({top:e.scrollTop,loaded:Number(e.dataset.loaded)}));
 const beforeContext=await position();if(beforeContext.loaded<1500)throw Error('Context test did not reach later result batches');
 for(const gender of ['female','male']){
  await c.locator('#gender-'+gender).click();await c.waitForFunction(g=>document.getElementById('gender-'+g).getAttribute('aria-pressed')==='true'&&!document.getElementById('gender-'+g).disabled,gender);
  if(Math.abs((await position()).top-beforeContext.top)>2)throw Error('Switch to '+gender+' reset the family scroll position: '+JSON.stringify({before:beforeContext,after:await position()}));
 }
 if(await c.locator('#piece-list tr[data-index]').count()>40)throw Error('Context restoration broke virtualization');
 if(contextView.errors.length)throw Error(contextView.errors.join('\n'));
 console.log('PASS: full sorter scrollbar range is stable from first load and direct jumps reach the middle and final rows.');
 console.log('PASS: Male/Female switches retain deep scroll position beyond the first 500 results in both directions.');
 // Move a real fixture piece between visible rows, then deliver the saved-plan refresh.
 await c.check("#organize-mode");await c.waitForTimeout(100);
 const visible=await c.locator('#piece-scroll').evaluate(scroll=>[...scroll.querySelectorAll('tr[data-index]')].filter(row=>row.getBoundingClientRect().bottom>scroll.getBoundingClientRect().top+document.getElementById('piece-head').getBoundingClientRect().height&&row.getBoundingClientRect().top<scroll.getBoundingClientRect().bottom).slice(0,2).map(row=>Number(row.dataset.index)));
 if(visible.length!==2)throw Error('Not enough visible rows for drag/drop regression');
 const [sourceIndex,targetIndex]=visible,sourceEntry=entries[sourceIndex],targetEntry=entries[targetIndex];const drag=await c.evaluateHandle(()=>new DataTransfer());
 await c.locator(`tr[data-index="${sourceIndex}"] .piece`).first().dispatchEvent('dragstart',{dataTransfer:drag});
 await c.locator(`tr[data-index="${targetIndex}"] td .male-assets`).first().dispatchEvent('drop',{dataTransfer:drag});
 const move=await c.evaluate(()=>window.messages.findLast(m=>m.kind==='organize'));if(move?.operation!=='movePiece'||move.targetRowId!==targetEntry.id)throw Error('Drag did not submit a move command');
 const beforeMove=await position();const moved=sourceEntry.cells.nu_m.parts.shift(),swapped=targetEntry.cells.nu_m.parts.shift();sourceEntry.cells.nu_m.parts.unshift(swapped);targetEntry.cells.nu_m.parts.unshift(moved);
 const movedPlan=assetPlan.find(p=>p.AssetId===move.assetId);movedPlan.RowId=targetEntry.id;movedPlan.Family=targetEntry.name;
 await c.evaluate(()=>window.sendHost({kind:'organizationUpdated'}));await c.waitForFunction(()=>document.getElementById('session-state').textContent!=='Updating session...');
 if(Math.abs((await position()).top-beforeMove.top)>2)throw Error('Drag/drop refresh reset the family scroll position');
 if(!await c.locator(`tr[data-index="${targetIndex}"] .piece`).evaluateAll((buttons,path)=>buttons.some(b=>b.dataset.path===path),moved.cdf))throw Error('Moved piece did not appear in its new group');
 console.log('PASS: drag/drop refresh keeps the current deep scroll position and shows the moved piece in its new group.');

 const assets=await open('viewer.html'),v=assets.page;await v.waitForFunction(()=>document.querySelectorAll('#families>details').length>0);
 const initialRange=await v.evaluate(()=>document.documentElement.scrollHeight);
 if(initialRange<1600*500)throw Error('Asset scrollbar must reserve all results immediately');
 await v.evaluate(()=>window.scrollTo(0,document.documentElement.scrollHeight*1000/1600));
 await v.waitForFunction(()=>[...document.querySelectorAll('#families .grid')].some(g=>{const index=Number(g.closest('details').dataset.entry.split('_')[1]);return index>=990&&index<=1010;}));
 await v.waitForFunction(()=>document.querySelectorAll('#families>details').length===1600);
 const completedRange=await v.evaluate(()=>document.documentElement.scrollHeight);
 if(Math.abs(completedRange-initialRange)>initialRange*.03)throw Error('Preparing shells changed the full scrollbar range too much');
 for(const offset of [0,18000,70000,150000,0]){await v.evaluate(y=>window.scrollTo(0,y),offset);await v.waitForTimeout(150);if(await v.locator('#families .grid').count()>12)throw Error('Offscreen asset grids were retained');}
 if(assets.stats().maxActive>2)throw Error('Asset thumbnails exceeded request budget');
 if(custom.errors.length||assets.errors.length)throw Error([...custom.errors,...assets.errors].join('\n'));
 console.log('PASS: large catalogues keep custom row DOM bounded, retain selections, reserve the full asset scroll range for direct jumps, prepare shells in 500-result batches, retire offscreen asset grids, and limit thumbnail requests to two per window.');

 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});
