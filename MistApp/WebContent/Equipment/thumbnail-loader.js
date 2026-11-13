// Author: AAmistAI
// Bound thumbnail fetch/decode work to nearby images instead of starting a burst
// of requests as hundreds of result rows enter the DOM.
window.MistThumbnailLoader=class {
 constructor(root=null){
  this.ready=new Set();this.records=new Map();this.inflight=new Map();this.queue=[];this.active=0;this.scheduled=false;
  this.observer=new IntersectionObserver(entries=>{
   for(const entry of entries){const record=this.records.get(entry.target);if(!record)continue;record.near=entry.isIntersecting;if(record.near)this.enqueue(record);}
  },{root,rootMargin:'350px 0px'});
 }
 watch(image,url,onError){
  if(this.ready.has(url)&&!this.records.has(image)){if(image.getAttribute('src')!==url)image.src=url;image.decoding='async';image.dataset.thumbnailUrl=url;return;}
  const previous=this.records.get(image);
  if(previous?.url===url){previous.onError=onError;return;}
  if(image.dataset.thumbnailUrl===url&&image.getAttribute('src')===url)return;
  if(previous){previous.retired=true;this.observer.unobserve(image);}
  const record={image,url,onError,near:false,queued:false,loading:false,retired:false};
  image.dataset.thumbnailUrl=url;image.decoding='async';image.loading='eager';image.fetchPriority='low';
  this.records.set(image,record);this.observer.observe(image);
 }
 enqueue(record){if(record.queued||record.loading||record.retired)return;record.queued=true;this.queue.push(record);this.schedule();}
 schedule(){if(this.scheduled||!this.queue.length||this.active>=2)return;this.scheduled=true;requestAnimationFrame(()=>{this.scheduled=false;this.pump();});}
 pump(){
  while(this.active<2&&this.queue.length){
   const record=this.queue.shift();record.queued=false;
   if(record.retired||!record.near||!record.image.isConnected)continue;
   if(this.inflight.has(record.image)){record.queued=true;this.queue.push(record);break;}
   record.loading=true;this.active++;const image=record.image;this.inflight.set(image,record);
   let finished=false;
   const finish=failed=>{
    if(finished)return;finished=true;
    image.removeEventListener('load',loaded);image.removeEventListener('error',error);
    this.active--;this.inflight.delete(image);if(!failed)this.ready.add(record.url);
    if(this.records.get(image)===record){this.observer.unobserve(image);this.records.delete(image);if(failed&&!record.retired)record.onError?.();}
    this.schedule();
   };
   const loaded=()=>{Promise.resolve(image.decode?.()).catch(()=>{}).then(()=>finish(false));};
   const error=()=>finish(true);
   image.addEventListener('load',loaded,{once:true});image.addEventListener('error',error,{once:true});image.src=record.url;
  }
 }
 release(root){
  for(const [image,record] of this.records)if(root===image||root.contains(image)){record.retired=true;this.observer.unobserve(image);this.records.delete(image);}
 }
 reset(){for(const record of this.records.values())record.retired=true;this.records.clear();this.queue.length=0;this.observer.disconnect();}
};
