// SPDX-License-Identifier: AGPL-3.0-only
// Coordinates are in the unscaled overview. Tiles never replace the image
// used for measurements, exports, selections or comparison.
const side=512
export class DetailLayer{
  cache=new Map()
  queue=[]
  version=0
  used=0
  constructor(layer,badge,state,translate){
    this.layer=layer
    this.badge=badge
    this.state=state
    this.tr=translate
  }
  stop(){
    clearTimeout(this.idle)
    clearTimeout(this.timeout)
    this.worker?.terminate()
    this.worker=null
    this.busy=false
  }
  clear(){
    for(const key of this.cache.keys())this.evict(key)
    this.badge.hidden=true
    this.queue=[]
    this.dpi=0
  }
  reset(){
    this.version++
    clearTimeout(this.delay)
    this.stop()
    this.clear()
    this.failed=false
  }
  evict(key){
    const canvas=this.cache.get(key)
    this.used-=canvas.width*canvas.height*4
    canvas.remove()
    canvas.width=canvas.height=1
    this.cache.delete(key)
  }
  drawLens(ctx,u,v,sx,sy){
    const left=u-sx/2,top=v-sy/2
    const dx=ctx.canvas.width/sx,dy=ctx.canvas.height/sy
    for(const c of this.cache.values()){
      const [x,y,w,h]=c.region
      if(x<left+sx&&x+w>left&&y<top+sy&&y+h>top)
        ctx.drawImage(c,(x-left)*dx,(y-top)*dy,w*dx,h*dy)
    }
  }
  schedule(){
    clearTimeout(this.delay)
    this.version++
    this.queue=[]
    if(this.failed||document.hidden)return
    this.delay=setTimeout(()=>this.plan(),120)
  }
  plan(){
    const s=this.state()
    if(!s||document.hidden){this.reset();return}
    const {w,h,x,y,vw,vh,low,base,ptW,ptH,cap}=s
    const left=Math.max(0,-x/w),right=Math.min(1,(vw-x)/w)
    const top=Math.max(0,-y/h),bottom=Math.min(1,(vh-y)/h)
    if(!(w>0&&h>0&&left<right&&top<bottom)){this.reset();return}
    const slots=low?8:24
    let dpi=Math.min(cap||1200,Math.ceil(w*devicePixelRatio*72/ptW*1.06))
    let W,H,l,t,r,b
    while(dpi>base*1.12){
      W=Math.max(1,Math.round(ptW*dpi/72))
      H=Math.max(1,Math.round(ptH*dpi/72))
      l=Math.floor(left*W/side);r=Math.ceil(right*W/side)
      t=Math.floor(top*H/side);b=Math.ceil(bottom*H/side)
      if(Math.max(W,H)<=1e6&&(r-l)*(b-t)<=slots)break
      dpi=Math.floor(dpi*.85)
    }
    if(dpi<=base*1.12){this.reset();return}
    if(dpi!==this.dpi)this.clear()
    this.dpi=dpi
    this.slots=slots
    const cx=(left+right)*W/2,cy=(top+bottom)*H/2
    for(let j=t;j<b;j++)for(let i=l;i<r;i++){
      const key=i+','+j,canvas=this.cache.get(key)
      if(canvas){
        this.cache.delete(key);this.cache.set(key,canvas)
        continue
      }
      const x=i*side,y=j*side
      const tile=[x,y,Math.min(side,W-x),Math.min(side,H-y)]
      this.queue.push({key,tile,distance:Math.hypot(x+tile[2]/2-cx,y+tile[3]/2-cy)})
    }
    this.queue.sort((a,b)=>a.distance-b.distance)
    this.next()
  }
  next(){
    if(this.busy||this.failed)return
    this.badge.hidden=false
    this.badge.textContent=(this.queue.length?this.tr('细化中','Refining'):this.tr('局部高清','Detail'))+' · '+this.dpi+' DPI'
    if(!this.queue.length){
      clearTimeout(this.idle)
      this.idle=setTimeout(()=>this.stop(),this.slots===8?5000:20000)
      return
    }
    const s=this.state()
    if(!s){this.reset();return}
    clearTimeout(this.idle)
    const {tile,key}=this.queue.shift(),version=this.version
    this.busy=true
    const fail=()=>{
      this.reset()
      this.failed=true
      this.badge.hidden=false
      this.badge.textContent=this.tr('已回退到整图预览','Full preview')
    }
    try{
      const first=!this.worker
      const worker=this.worker??=new Worker('./worker.js',{type:'module'})
      this.timeout=setTimeout(fail,60000)
      worker.onerror=fail
      worker.onmessage=({data})=>{
        if(worker!==this.worker){data.bitmap?.close();return}
        if(data.error){fail();return}
        if(!data.bitmap)return
        clearTimeout(this.timeout)
        this.busy=false
        try{
          if(this.version===version){
            const {W,H,bitmap}=data
            const canvas=document.createElement('canvas')
            canvas.width=bitmap.width;canvas.height=bitmap.height
            canvas.getContext('2d',{alpha:false}).drawImage(bitmap,0,0)
            const [x,y,w,h]=tile
            canvas.region=[x/W,y/H,w/W,h/H]
            Object.assign(canvas.style,{left:x*100/W+'%',top:y*100/H+'%',width:w*100/W+'%',height:h*100/H+'%'})
            while(this.cache.size>=this.slots)this.evict(this.cache.keys().next().value)
            this.cache.set(key,canvas)
            this.used+=w*h*4
            this.layer.append(canvas)
          }
        }catch{fail();return}finally{data.bitmap.close()}
        if(this.version===version||this.queue.length)this.next()
        else this.idle=setTimeout(()=>this.stop(),5000)
      }
      worker.postMessage({...(first?s.source:{}),tile,dpi:this.dpi,visual:s.visual})
    }catch{fail()}
  }
}
