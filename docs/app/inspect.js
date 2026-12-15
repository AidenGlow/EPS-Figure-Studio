import {region,needsStrokeBox} from './audit.js'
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
  const color=c=>{if(c)try{colors.add(c.getName())}finally{c.destroy()}}
  try{
    const dev=new m.Device({
      strokePath(path,stroke,matrix,cs){
        try{
          color(cs)
          const [a,b,c,d]=matrix
          const width=stroke.getLineWidth()*Math.sqrt(Math.abs(a*d-b*c))
          line=Math.min(line,width)
          if(needsStrokeBox(meta,width))region(meta,'strokes',path.getBounds(stroke,matrix),width)
        }finally{path.destroy();stroke.destroy()}
      },
      fillPath(path,evenOdd,ctm,cs){path.destroy();color(cs)},
      fillText(text,ctm,cs){text.destroy();color(cs)},
      fillImage(img){try{color(img.getColorSpace())}finally{img.destroy()}}
    })
    try{page.run(dev,m.Matrix.identity);dev.close()}finally{dev.destroy()}
    meta.line=line;meta.colors=[...colors].join(', ')
  }catch{}
}
// Use a bounded occupancy grid for image coverage including overlaps.
export function coverage(meta) {
  const cells=new Uint8Array(128*128)
  return {add([l,t,r,b]){
    const x=Math.max(0,Math.round(l/meta.w*128)),end=Math.min(128,Math.round(r/meta.w*128))
    if(end<=x)return
    for(let y=Math.max(0,Math.round(t/meta.h*128));y<Math.min(128,Math.round(b/meta.h*128));y++)
      cells.fill(1,y*128+x,y*128+end)
  },percent:()=>100*cells.reduce((n,v)=>n+v,0)/cells.length}
}
export function bounds(canvas,diagnostics){
  const {width:w,height:h}=canvas
  const ctx=canvas.getContext('2d'),rows=Math.max(1,Math.floor(524288/w))
  let l=w,t=h,r=-1,b=-1,dark=0
  for(let top=0;top<h;top+=rows){
    const end=Math.min(h,top+rows),data=ctx.getImageData(0,top,w,end-top).data
    for(let y=top,i=0;y<end;y++)for(let x=0;x<w;x++,i+=4){
      if(data[i+3]<8||Math.min(data[i],data[i+1],data[i+2])>249)continue
      if(diagnostics&&data[i+3]>245&&data[i]<24&&data[i+1]<24&&data[i+2]<24)dark++
      l=Math.min(x,l);r=Math.max(r,x);t=Math.min(t,y);b=y
    }
  }
  if(diagnostics){
    if(r<l){diagnostics.blank=true;diagnostics.renderHint='预览近乎空白，请核对边界或尝试兼容修复。'}
    else if(dark>.65*w*h)diagnostics.renderHint='大面积近黑，请核对填充和底色。'
    else if(!l||!t||r===w-1||b===h-1)diagnostics.renderHint='图形触及画布边缘，请核对是否被裁切。'
  }
  if(r<l)return [0,0,1,1]
  return [l/w,t/h,(r-l+1)/w,(b-t+1)/h]
}
// Same grid as ImageComparison.Load. Compare both full extents, including blank margins.
export function comparisonGrid(a,b,equal){
  const grid=a.vector&&b.vector?300/72:(a.vector||b.vector)?((a.vector?b:a).density||96)/72:1
  const scaleOf=m=>m.vector?grid:1
  const aw=a.w*scaleOf(a),ah=a.h*scaleOf(a),bw=b.w*scaleOf(b),bh=b.h*scaleOf(b)
  const align=equal?aw/bw:1
  const w=Math.max(aw,bw*align),h=Math.max(ah,bh*align)
  const scale=Math.min(1,6000/Math.max(w,h),Math.sqrt(8e6/(w*h)))
  const px=v=>Math.max(1,Math.round(v*scale+1e-9))
  return {aw:px(aw),ah:px(ah),bw:px(bw*align),bh:px(bh*align),dpi:grid*72*scale}
}
export function difference(a,b,mix,highlight,threshold=0){
  const w=Math.max(a.width,b.width),h=Math.max(a.height,b.height)
  const ctx=a.getContext('2d'),other=b.getContext('2d')
  const aw=a.width,ah=a.height,bw=b.width,bh=b.height
  // Extend only the result canvas. Uncovered pixels are distinct from transparent pixels.
  const output=aw===w&&ah===h?a:new OffscreenCanvas(w,h)
  const dest=output.getContext('2d'),cols=Math.ceil(w/24),tiles=new Map()
  let count=0
  for(let top=0;top<h;top+=32){
    const rows=Math.min(32,h-top)
    const im=ctx.getImageData(0,top,w,rows),p=im.data,q=other.getImageData(0,top,w,rows).data
    for(let i=0;i<p.length;i+=4){
      const x=i/4%w,y=top+Math.floor(i/4/w),pa=p[i+3],qa=q[i+3]
      let changed=((x<aw&&y<ah)!==(x<bw&&y<bh))||Math.abs(pa-qa)>threshold
      for(let j=i;j<i+3;j++){
        const l=Math.round(p[j]*pa/255),r=Math.round(q[j]*qa/255)
        if(Math.abs(l-r)>threshold)changed=true
        p[j]=highlight?l+255-pa:(l+255-pa)*(1-mix)+(r+255-qa)*mix
      }
      p[i+3]=255
      if(changed){
        count++
        const idx=Math.floor(y/24)*cols+Math.floor(x/24),box=tiles.get(idx)
        if(!box)tiles.set(idx,[x,y,x+1,y+1])
        else {box[0]=Math.min(box[0],x);box[2]=Math.max(box[2],x+1);box[3]=y+1}
        if(highlight){p[i]=242;p[i+1]=32;p[i+2]=73}
      }else if(highlight)for(let j=i;j<i+3;j++)p[j]=p[j]*.62+96
    }
    dest.putImageData(im,0,top)
  }
  const boxes=[]
  for(const [start,first] of tiles){
    const queue=[start]
    let [l,t,r,bottom]=first
    for(const idx of queue){
      const x=idx%cols,y=Math.floor(idx/cols),box=tiles.get(idx)
      if(!box)continue
      tiles.delete(idx)
      l=Math.min(l,box[0]);t=Math.min(t,box[1]);r=Math.max(r,box[2]);bottom=Math.max(bottom,box[3])
      for(let v=Math.max(0,y-1);v<=y+1;v++)
        for(let u=Math.max(0,x-1);u<=Math.min(cols-1,x+1);u++)
          if(tiles.has(v*cols+u))queue.push(v*cols+u)
    }
    boxes.push([l/w,t/h,(r-l)/w,(bottom-t)/h])
    if(highlight){
      dest.strokeStyle='#e71565';dest.lineWidth=Math.max(1,w/850)
      dest.strokeRect(l,t,r-l,bottom-t)
    }
  }
  return {canvas:output,diff:count/(w*h),changed:count,boxes,threshold}
}
