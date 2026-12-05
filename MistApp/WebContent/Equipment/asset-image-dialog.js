// Author: AAmistAI
{
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);
window.MistAssetImageDialog=class {
 constructor(){
  this.dialog=document.getElementById('zoom');this.image=document.getElementById('large');this.viewport=document.getElementById('zoom-viewport');this.details=document.getElementById('parts');this.scale=1;this.x=0;this.y=0;this.version=0;
  const $=id=>document.getElementById(id);
  $('close').onclick=()=>this.dialog.close();$('zoom-in').onclick=()=>this.zoom(1.25);$('zoom-out').onclick=()=>this.zoom(.8);$('zoom-fit').onclick=()=>this.fit();
  this.viewport.addEventListener('wheel',e=>{e.preventDefault();this.zoom(Math.exp(-e.deltaY*.0015),e.clientX,e.clientY);},{passive:false});
  this.viewport.addEventListener('pointerdown',e=>{
   if(e.button!==0)return;e.preventDefault();this.drag={id:e.pointerId,startX:e.clientX,startY:e.clientY,x:this.x,y:this.y};this.viewport.setPointerCapture(e.pointerId);this.viewport.classList.add('dragging');
  });
  this.viewport.addEventListener('pointermove',e=>{if(this.drag?.id!==e.pointerId)return;this.x=this.drag.x+e.clientX-this.drag.startX;this.y=this.drag.y+e.clientY-this.drag.startY;this.draw();});
  const end=e=>{if(this.drag?.id===e.pointerId){this.drag=null;this.viewport.classList.remove('dragging');}};
  this.viewport.addEventListener('pointerup',end);this.viewport.addEventListener('pointercancel',end);this.viewport.addEventListener('lostpointercapture',end);
  const outside=e=>{const r=this.dialog.getBoundingClientRect();return e.target===this.dialog&&(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom);};
  this.dialog.addEventListener('pointerdown',e=>{this.backdropDown=outside(e);});
  this.dialog.addEventListener('pointerup',e=>{if(this.backdropDown&&outside(e))this.dialog.close();this.backdropDown=false;});
  this.dialog.addEventListener('cancel',e=>{e.preventDefault();this.dialog.close();});
  this.dialog.addEventListener('close',()=>{
   this.version++;this.abort?.abort();this.drag=null;this.viewport.classList.remove('dragging');this.image.removeAttribute('src');this.opener?.isConnected&&this.opener.focus({preventScroll:true});
  });
  new ResizeObserver(()=>{if(this.dialog.open)this.fit();}).observe(this.viewport);
 }
 fit(){
  if(!this.image.naturalWidth||!this.dialog.open)return;
  const r=this.viewport.getBoundingClientRect();this.fitScale=Math.min((r.width-20)/this.image.naturalWidth,(r.height-20)/this.image.naturalHeight);
  this.scale=this.fitScale;this.x=0;this.y=0;this.image.style.width=this.image.naturalWidth+'px';this.image.style.height=this.image.naturalHeight+'px';this.draw();
 }
 zoom(factor,clientX,clientY){
  if(!this.fitScale||!this.image.naturalWidth)return;
  const r=this.viewport.getBoundingClientRect(),anchorX=clientX===undefined?0:clientX-r.left-r.width/2,anchorY=clientY===undefined?0:clientY-r.top-r.height/2;
  const next=Math.max(this.fitScale*.25,Math.min(this.fitScale*8,this.scale*factor)),ratio=next/this.scale;
  this.x=anchorX-(anchorX-this.x)*ratio;this.y=anchorY-(anchorY-this.y)*ratio;this.scale=next;this.draw();
 }
 draw(){
  if(this.frame)return;
  this.frame=requestAnimationFrame(()=>{
   this.frame=0;if(!this.dialog.open)return;
   const r=this.viewport.getBoundingClientRect(),maxX=Math.max(0,(this.image.naturalWidth*this.scale+r.width)/2-40),maxY=Math.max(0,(this.image.naturalHeight*this.scale+r.height)/2-40);
   this.x=Math.max(-maxX,Math.min(maxX,this.x));this.y=Math.max(-maxY,Math.min(maxY,this.y));
   this.image.style.transform=`translate(-50%,-50%) translate(${this.x}px,${this.y}px) scale(${this.scale})`;
   document.getElementById('zoom-level').textContent=Math.round(this.scale*100)+'%';
  });
 }
 renderDetails(files){
  this.details.replaceChildren();const make=(tag,text)=>{const n=document.createElement(tag);if(text)n.textContent=text;return n;};
  for(const file of files){
   const section=make('section');section.className='asset-file-details';
   if(file.sourceKind==='CDF')section.append(make('h4','CDF: '+file.sourceFile));
   section.append(make('p',(file.model?.toLowerCase().endsWith('.chr')?'CHR':file.model?.toLowerCase().endsWith('.cgf')?'CGF':t("AssetImageDialog.ModelLinkLabel","Model"))+': '+(file.model||t("AssetImageDialog.UnlinkedFile","Not linked"))+(file.modelMissing?t("AssetImageDialog.MissingFileSuffix"," (missing)"):'')));
   section.append(make('p','MTL: '+(file.material||t("AssetImageDialog.UnlinkedFile","Not linked"))+(file.materialMissing?t("AssetImageDialog.MissingFileSuffix"," (missing)"):'')));
   if(file.textures?.length){const list=make('ul');for(const texture of file.textures)list.append(make('li',texture.map+': '+texture.name+(texture.missing?t("AssetImageDialog.MissingFileSuffix"," (missing)"):'')));section.append(list);}
   for(const warning of file.warnings||[])section.append(make('p',warning));this.details.append(section);
  }
 }
 async open(entry,race,gender,cell,opener){
  this.abort?.abort();this.abort=new AbortController();const version=++this.version;this.opener=opener;this.fitScale=null;this.x=0;this.y=0;
  window.mistPromptContext?.provide(this.dialog,add=>{
   add('Entry',entry.id);add('Asset name',entry.name);add('Race',race.name);add('Gender',gender);
   for(const part of (cell.parts||[]).slice(0,6))add('CDF',part.cdf);
  });
  document.getElementById('zoom-title').textContent=t("AssetImageDialog.PreviewTitle","{0} - {1} {2}" ,entry.name,race.name,gender==='m'?t("CommonWeb.Male","Male"):t("CommonWeb.Female","Female"));
  document.getElementById('zoom-warning').textContent=cell.warnings?.length?t("AssetImageDialog.PreviewHasWarnings","This rendered preview has warnings."):'';
  this.details.textContent=t("AssetImageDialog.ReadingMaterialLinks","Reading CDF and material files...");this.image.style.transform='';
  this.image.onload=()=>{if(this.version===version)this.fit();};this.image.onerror=()=>{document.getElementById('zoom-warning').textContent=t("AssetImageDialog.PreviewImageLoadFailed","Could not load this preview image.");};
  this.image.src=cell.image;this.image.alt=entry.name+' '+race.name+' '+gender;
  if(!this.dialog.open)this.dialog.showModal();if(this.image.complete&&this.image.naturalWidth)this.fit();
  try{
   const response=await fetch('asset-details?entry='+encodeURIComponent(entry.id)+'&context='+encodeURIComponent(race.code+'_'+gender),{signal:this.abort.signal});
   if(!response.ok)throw Error(t("AssetImageDialog.AssetLinksReadFailed","Could not read the asset links."));const data=await response.json();
   if(this.version===version&&this.dialog.open)this.renderDetails(data.files||[]);
  }catch(error){if(error.name!=='AbortError'&&this.version===version)this.details.textContent=error.message;}
 }
};
}
