// Author: AAmistAI
const {chromium}=require('playwright');const fs=require('fs'),path=require('path');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:process.env.EQUIPMENT_CHROMIUM||undefined});
 try {
 const theme=':root{'+[...fs.readFileSync(path.join(__dirname,'../Themes/DarkTheme.xaml'),'utf8').matchAll(/x:Key="Theme\.([^"]+)" Color="([^"]+)"/g)].map(m=>'--'+m[1]+':'+m[2]).join(';')+'}';
 const errors=[];const catalogue={races:[{code:'nu',name:'Nuian'},{code:'el',name:'Elf'}],families:[{id:'sets__blue',entries:[{id:'blue',name:'Blue set',cells:{nu_m:{parts:[{part:'ar',cdf:'objects/nu_m_ar_blue.cdf'},{part:'bo',cdf:'objects/nu_m_bo_blue.cdf'}]}}}]},{id:'sets__red',entries:[{id:'red',name:'Red gloves',cells:{nu_m:{parts:[{part:'gv',cdf:'objects/nu_m_gv_red.cdf'}]},nu_f:{parts:[{part:'gv',cdf:'objects/nu_f_gv_red.cdf'}]},el_f:{parts:[{part:'gv',cdf:'objects/el_f_gv_red.cdf'}]}}}]}]};
 const image='data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+c6foAAAAASUVORK5CYII=';
 async function open(){
  const page=await browser.newPage({viewport:{width:1600,height:900}});page.on('pageerror',e=>errors.push(e.message));
  await page.addInitScript(()=>{window.messages=[];window.bridgeListeners=[];window.chrome={webview:{postMessage:m=>window.messages.push(m),addEventListener:(name,cb)=>window.bridgeListeners.push(cb)}};});
  await page.route('http://equipment.test/**',async route=>{
   const name=new URL(route.request().url()).pathname.slice(1);if(name==='data')return route.fulfill({json:{catalogue,names:{}}});
   if(name==='piece-images')return route.fulfill({json:{'nu_m|objects/nu_m_ar_blue.cdf':{image,warnings:[]}}});
   if(name==='theme.css')return route.fulfill({body:theme,contentType:'text/css'});
   const file=path.join(__dirname,'../WebContent/Equipment',name);return fs.existsSync(file)?route.fulfill({path:file}):route.fulfill({status:404,body:''});
  });
  await page.goto('http://equipment.test/set-preview.html');await page.waitForSelector('.piece');return page;
 }

 const first=await open(),second=await open();
 const requests=()=>first.evaluate(()=>window.messages.filter(m=>m.kind==='renderPreview'));
 const dispatch=data=>first.evaluate(data=>window.bridgeListeners.forEach(cb=>cb({data})),data);
 async function waitCount(n){await first.waitForFunction(n=>window.messages.filter(m=>m.kind==='renderPreview').length===n,n);return (await requests()).at(-1);}
 const ready=async(request,warnings=[])=>dispatch({kind:'previewReady',requestId:request.requestId,native:true,warnings});
 if(await first.locator('#refresh-set,#auto-refresh,#fit-native,#set-image').count())throw Error('Old image/refresh controls must be removed');
 if(await first.locator('.piece').allTextContents().then(values=>values.some(v=>v.trim())))throw Error('Slot labels must not repeat');
 const boots=first.getByRole('button',{name:'Feet: Blue set (Male)',exact:true});
 await boots.evaluate(b=>{b.piece.family='adventure_common_extremely_long_name01';});await boots.click();
 const chip=first.locator('#selected-pieces .selected-piece');
 if(await chip.locator('.name-index').textContent()!=='01'||await chip.textContent().then(t=>t.includes('Feet:')))throw Error('Selected name must omit slot and preserve index');
 const cell=await chip.locator('..').boundingBox(),heading=await first.locator('#piece-head [data-slot-head=bo]').first().boundingBox();
 if(Math.abs(cell.x-heading.x)>1)throw Error('Selected name is not aligned under its slot: '+JSON.stringify({cell,heading}));
 await boots.click();if(await first.locator('#selected-pieces .selected-piece').count())throw Error('Clicking selected piece must deselect');
 await boots.evaluate(b=>{b.piece.family='Blue set';});
 await first.getByRole('button',{name:'Chest: Blue set (Male)',exact:true}).click();await first.getByRole('button',{name:'Feet: Blue set (Male)',exact:true}).click();
 let request=await waitCount(1);if(request.parts.length!==2||request.fit)throw Error('Selection must automatically update the latest pieces');
 await ready(request,['Missing diffuse texture']);
 await first.waitForFunction(()=>window.messages.filter(m=>m.kind==='viewportLayout').at(-1)?.visible);
 if(await first.locator('#selected-pieces .included').count()!==2||!await first.locator('#render-status').textContent().then(t=>t.includes('warnings')))throw Error('Native warning preview / selection colours failed');
 await first.getByRole('button',{name:'Gloves: Red gloves (Male)',exact:true}).click();request=await waitCount(2);
 await first.getByRole('button',{name:'Remove Feet',exact:true}).click();await first.waitForTimeout(100);
 if((await requests()).length!==2)throw Error('More than one import is in flight');
 await ready(request);request=await waitCount(3);if(request.parts.length!==2||request.parts.some(p=>p.part==='bo'))throw Error('Queued selection is stale');await ready(request);
 if(await second.locator('.selected-piece').count()!==0)throw Error('Pop-outs share selection');
 await first.click('#reset-view');request=await waitCount(4);if(!request.fit)throw Error('Reset did not reset camera');await ready(request);
 const frame=await first.locator('.set-frame').boundingBox(),reset=await first.locator('#reset-view').boundingBox();
 if(frame.x+frame.width-reset.x-reset.width>12||frame.y+frame.height-reset.y-reset.height>12)throw Error('Reset is not bottom-right inside the viewport');
 await first.click('#clear-set');request=await waitCount(5);if(request.parts.length)throw Error('Clear must clear native geometry');await ready(request);
 if(await first.locator('#selected-pieces .selected-piece').count())throw Error('Clear lost selection state');
 await first.waitForFunction(()=>window.messages.filter(m=>m.kind==='viewportLayout').at(-1)?.visible===false);
 await first.click('#gender-female');await first.selectOption('#race','el');await first.getByRole('button',{name:'Gloves: Red gloves (Female)',exact:true}).click();request=await waitCount(6);if(request.context!=='el_f')throw Error('Race/gender context not applied');await ready(request);
 // A worker can report a successful update with no geometry, for missing CDF/CHR files.
 await first.click('#reset-view');request=await waitCount(7);
 await dispatch({kind:'previewReady',requestId:request.requestId,native:true,hasGeometry:false,warnings:['Skipped missing model']});
 await first.waitForFunction(()=>window.messages.filter(m=>m.kind==='viewportLayout').at(-1)?.visible===false);
 if(await first.locator('#selected-pieces .included').count())throw Error('Missing geometry must not be shown as included');
 if(!await first.locator('#viewport-empty').textContent().then(t=>t.includes('No previewable geometry')))throw Error('Empty preview needs a clear explanation');
 await first.click('#reset-view');request=await waitCount(8);await ready(request);
 await first.waitForFunction(()=>window.messages.filter(m=>m.kind==='viewportLayout').at(-1)?.visible===true);
 if(errors.length)throw Error(errors.join('\n'));console.log('PASS: automatic/coalesced selection, native viewport layout, warning previews, Reset bottom-right, clear, race/gender and independent windows.');
 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});
