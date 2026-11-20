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


 const page=await open();const dispatch=data=>page.evaluate(data=>window.bridgeListeners.forEach(cb=>cb({data})),data);
 await page.getByRole('button',{name:'Chest: Blue set (Male)',exact:true}).click();
 await page.waitForFunction(()=>window.messages.some(m=>m.kind==='renderPreview'));const request=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='renderPreview'));
 await dispatch({kind:'previewReady',requestId:request.requestId,native:true,warnings:[]});
 await page.waitForFunction(()=>window.messages.findLast(m=>m.kind==='viewportLayout')?.visible===true);
 const initial=await page.evaluate(()=>window.messages.findLast(m=>m.kind==='viewportLayout'));if(initial.width<100||initial.height<100)throw Error('Native viewport bounds missing');
 // Camera input belongs to the native child, never a screenshot/message queue.
 const frame=await page.locator('#native-viewport').boundingBox();await page.mouse.move(frame.x+100,frame.y+100);await page.mouse.down();await page.mouse.move(frame.x+200,frame.y+150);await page.mouse.up();await page.mouse.wheel(0,200);
 if(await page.evaluate(()=>window.messages.some(m=>m.kind==='navigatePreview')))throw Error('Camera still uses image-frame IPC');
 await page.check('#organize-mode');await page.click('#edit-set');await page.waitForFunction(()=>window.messages.findLast(m=>m.kind==='viewportLayout')?.visible===false);
 await page.click('#edit-cancel');await page.waitForFunction(()=>window.messages.findLast(m=>m.kind==='viewportLayout')?.visible===true);
 await page.setViewportSize({width:1250,height:740});await page.waitForFunction(width=>window.messages.findLast(m=>m.kind==='viewportLayout')?.width!==width,initial.width);
 await page.click('#clear-set');await page.waitForFunction(()=>window.messages.findLast(m=>m.kind==='viewportLayout')?.visible===false);
 if(errors.length)throw Error(errors.join('\n'));console.log('PASS: direct native viewport bounds, resize, modal hide/restore, clear, and no screenshot camera bridge.');
 } finally { await browser.close(); }
})().catch(e=>{console.error(e);process.exit(1);});
