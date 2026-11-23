// Author: AAmistAI
import { createUniver, LocaleType, mergeLocales } from '@univerjs/presets';
import { UniverSheetsCorePreset } from '@univerjs/preset-sheets-core';
import enUS from '@univerjs/preset-sheets-core/locales/en-US';
import '@univerjs/preset-sheets-core/lib/index.css';
import { installSheetPromptContext } from './sheet-prompt-context.mjs';

(async()=>{
let {rows,revision}=await fetch('data').then(r=>r.json());
const keys=['Family','SetName','Ilvl','Head','Chest','Gloves','Legs','Feet','Comment','AgentComment','Action','RowId'];
const headers=['Family name','Set name','ilvl','Head','Chest','Gloves','Legs','Feet','Comment','Agent comment','Action','Row ID'];
const cellData={0:Object.fromEntries(headers.map((v,i)=>[i,{v,t:1}]))};
rows.forEach((row,r)=>{cellData[r+1]=Object.fromEntries(keys.map((k,c)=>[c,{v:row[k]||'',t:1}]));});
const {univerAPI}=createUniver({locale:LocaleType.EN_US,locales:{[LocaleType.EN_US]:mergeLocales(enUS)},darkMode:true,presets:[UniverSheetsCorePreset({container:'sheet'})]});
const workbook=univerAPI.createWorkbook({id:'equipment',name:'Equipment Manager',sheetOrder:['equipment'],sheets:{equipment:{id:'equipment',name:'Equipment',rowCount:Math.max(2000,rows.length+501),columnCount:12,cellData,columnData:Object.fromEntries(keys.map((k,i)=>[i,{hd:i===11?1:0,w:i===0||i===1?230:i>=8?300:160}])),freeze:{startRow:1,startColumn:1,xSplit:1,ySplit:1}}}});
let changed=false;
installSheetPromptContext(univerAPI,workbook);
univerAPI.addEvent(univerAPI.Event.CommandExecuted,command=>{if(command.type===2){changed=true;window.chrome.webview.postMessage({kind:'dirty'});document.getElementById('status').textContent='Unsaved changes';}});
document.getElementById('save').onclick=()=>{
try {
 const values=workbook.getActiveSheet().getDataRange().getValues();
 if(!headers.every((h,c)=>values[0]?.[c]===h))throw new Error('Keep the header names and order unchanged.');
 for(let r=1;r<values.length;r++){if(values[r].slice(0,11).some(v=>v!==null&&v!==''&&v!==undefined)&&!values[r][11]){values[r][11]=Array.from(crypto.getRandomValues(new Uint8Array(16)),v=>v.toString(16).padStart(2,'0')).join('');workbook.getActiveSheet().getRange(r,11,1,1).setValue(values[r][11]);}}
 const output=values.slice(1).filter(r=>r.some(v=>v!==null&&v!==''&&v!==undefined)).map(r=>Object.fromEntries(keys.map((k,c)=>[k,String(r[c]??'')])));
 window.chrome.webview.postMessage({kind:'save',rows:output,revision});
}catch(e){document.getElementById('status').textContent=e.message;}
};
window.chrome.webview.addEventListener('message',e=>{if(e.data.saved){revision=e.data.revision;changed=!!e.data.keepDirty;document.getElementById('status').textContent=changed?'Unsaved changes':'Saved to app.sqlite3';}});
})().catch(e=>{document.getElementById('status').textContent='Sheet failed to start: '+e.message;});

