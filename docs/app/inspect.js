import {region} from './audit.js'
// SPDX-License-Identifier: AGPL-3.0-only
export function drawing(m,page,meta) {
  const colors=new Set(), missing=new Set(),seen=new Set()
  let line=Infinity, count=0
  function fonts(resources,depth=0){
    if(resources.isNull()||depth>8 || seen.size>256)return
    const key=resources.asIndirect()
    if(key&&seen.has(key))return
    if(key)seen.add(key)
    resources.get('Font').forEach(font=>{
      count++
      if(!font.get('DescendantFonts').isNull())font=font.get('DescendantFonts',0)
      const desc=font.get('FontDescriptor')
      if(!font.get('CharProcs').isNull())return
      if(desc.isNull()||['FontFile','FontFile2','FontFile3'].every(k=>desc.get(k).isNull()))
        missing.add(font.get('BaseFont').asName()||'?')
    })
    resources.get('XObject').forEach(obj=>{
      if(obj.get('Subtype').asName()==='Form')fonts(obj.get('Resources'),depth+1)
    })
  }
  try{
    fonts(page.getObject().getInheritable('Resources'))
    if(count)meta.missing=[...missing].slice(0,10)
  }catch{}
  const color=c=>{if(c)colors.add(c.getName())}
  try{
    const dev=new m.Device({
      strokePath(path,stroke,matrix,cs){
        const [a,b,c,d]=matrix
        const width=stroke.getLineWidth()*Math.sqrt(Math.abs(a*d-b*c))
        line=Math.min(line,width);color(cs)
        region(meta,'strokes',path.getBounds(stroke,matrix),width)
      },
      fillPath(path,evenOdd,ctm,cs){color(cs)},
      fillText(text,ctm,cs){color(cs)},
      fillImage(img){color(img.getColorSpace())}
    })
    page.run(dev,m.Matrix.identity);dev.close();dev.destroy()
    meta.line=line;meta.colors=[...colors].join(', ')
  }catch{}
}
// Use a bounded occupancy grid for image coverage including overlaps.
export function coverage(meta,boxes) {
  const cells=new Uint8Array(128*128)
  for(const [l,t,r,b] of boxes){
    const x=Math.max(0,Math.round(l/meta.w*128)),end=Math.min(128,Math.round(r/meta.w*128))
    if(end<=x)continue
    for(let y=Math.max(0,Math.round(t/meta.h*128));y<Math.min(128,Math.round(b/meta.h*128));y++)
      cells.fill(1,y*128+x,y*128+end)
  }
  return 100*cells.reduce((n,v)=>n+v,0)/cells.length
}
export function bounds(canvas){
  const {width:w,height:h}=canvas
  const data=canvas.getContext('2d').getImageData(0,0,w,h).data
  let l=w,t=h,r=-1,b=-1
  for(let y=0,i=0;y<h;y++)for(let x=0;x<w;x++,i+=4){
    if(data[i+3]<8||Math.min(data[i],data[i+1],data[i+2])>249)continue
    l=Math.min(x,l);r=Math.max(r,x);t=Math.min(t,y);b=y
  }
  if(r<l)return [0,0,1,1]
  return [l/w,t/h,(r-l+1)/w,(b-t+1)/h]
}
export function difference(a,b,mix,highlight){
  const w=a.width,h=a.height,ctx=a.getContext('2d'),im=ctx.getImageData(0,0,w,h)
  const p=im.data,q=b.getContext('2d').getImageData(0,0,w,h).data
  const cell=Math.max(8,Math.ceil(Math.max(w,h)/80)),cols=Math.ceil(w/cell),tiles=new Set()
  let count=0
  for(let i=0;i<p.length;i+=4){
    const changed=Math.abs(p[i]-q[i])>30||Math.abs(p[i+1]-q[i+1])>30||Math.abs(p[i+2]-q[i+2])>30
    if(changed){
      count++;tiles.add(Math.floor(i/4/w/cell)*cols+Math.floor((i/4%w)/cell))
    }
    if(!highlight)for(let j=i;j<i+3;j++)p[j]=p[j]*(1-mix)+q[j]*mix
    else if(changed){p[i]=242;p[i+1]=32;p[i+2]=73}
    else for(let j=i;j<i+3;j++)p[j]=p[j]*.62+96
  }
  ctx.putImageData(im,0,0)
  const boxes=[]
  while(tiles.size){
    const queue=[tiles.values().next().value];tiles.delete(queue[0])
    let l=w,t=h,r=0,bottom=0
    for(const idx of queue){
      const x=idx%cols,y=Math.floor(idx/cols)
      l=Math.min(l,x*cell);t=Math.min(t,y*cell);r=Math.max(r,(x+1)*cell);bottom=Math.max(bottom,(y+1)*cell)
      for(let u=Math.max(0,x-1);u<=Math.min(cols-1,x+1);u++)
        for(let v=y-1;v<=y+1;v++)if(tiles.delete(v*cols+u))queue.push(v*cols+u)
    }
    boxes.push([l/w,t/h,Math.min(w,r)/w,Math.min(h,bottom)/h])
    if(highlight){
      ctx.strokeStyle='#e71565';ctx.lineWidth=Math.max(1,w/850)
      ctx.strokeRect(l,t,r-l,bottom-t)
    }
  }
  return {diff:count/(w*h),boxes}
}
