// SPDX-License-Identifier: AGPL-3.0-only
// Each record is [left, top, width, height, size / full image width].
// The first four coordinates are fractions of their respective axes.
const limit=2048
function add(list,record){
  if(list.length<limit)list.push(record)
  else if(record[4]<list[0][4])list[0]=record
}
export function region(meta,type,box,size){
  if(!Number.isFinite(size)||size<0||!box.every(Number.isFinite))return
  const [l,t,r,b]=box,w=meta.w,h=meta.h
  if(r<0||b<0||l>w||t>h||r<l||b<t)return
  const list=meta[type]??=[],x=Math.max(0,l)/w,y=Math.max(0,t)/h
  const u=Math.min(1,r/w),v=Math.min(1,b/h),z=size/w
  const prev=list.at(-1)
  if(type==='letters'&&prev&&Math.abs(prev[4]-z)<1e-6&&Math.abs(prev[1]-y)<.15*prev[3]&&
    Math.abs(x-prev[0]-prev[2])<z*.7){
    prev[2]=Math.max(prev[2],u-prev[0]);prev[3]=Math.max(prev[3],v-prev[1]);return
  }
  if(list.length===limit)meta.partial=true
  add(list,[x,y,u-x,v-y,z])
}

// Use 8-connected ink components, regular baselines and long narrow runs.
// This measures apparent type height, not text content or font metadata.
export function scan(data,w,h){
  const text=[],lines=[],groups=new Map(),n=w*h
  if(w<8||h<8)return {text,lines}
  const ink=new Uint8Array(n),stack=new Int32Array(n)
  let bg=0
  for(let i=0;i<n;i++){
    const k=i*4,l=(data[k]*77+data[k+1]*150+data[k+2]*29)>>8
    ink[i]=l
    if(i%w===0||i%w===w-1||i<w||i>=n-w)bg+=l
  }
  bg/=2*(w+h)-4
  const dark=bg<128,cut=dark?bg+55:bg-55
  for(let i=0;i<n;i++)ink[i]=Number(dark?ink[i]>cut:ink[i]<cut)
  let count=0
  for(let i=0;i<n;i++){
    if(!ink[i])continue
    let head=0,end=1,l=w,r=0,t=h,b=0
    ink[i]=0;stack[0]=i
    while(head<end){
      const pos=stack[head++],x=pos%w,y=(pos/w)|0
      l=Math.min(l,x);r=Math.max(r,x);t=Math.min(t,y);b=Math.max(b,y)
      for(let j=Math.max(0,y-1);j<=Math.min(h-1,y+1);j++)
        for(let p=j*w+Math.max(0,x-1),last=j*w+Math.min(w-1,x+1);p<=last;p++)
          if(ink[p]){ink[p]=0;stack[end++]=p}
    }
    const u=r-l+1,v=b-t+1
    if(Math.max(u,v)>=26&&Math.max(u,v)>=12*Math.min(u,v)&&end>.65*u*v){
      add(lines,[l/w,t/h,u/w,v/h,Math.min(u,v)/w]);continue
    }
    if(v<5||v>Math.min(150,h*.26)||u<2||u>v*1.6||u<v*.1||end<.09*u*v||end>.92*u*v)continue
    if(++count>10000)return {text:[],lines:[],partial:true}
    const band=Math.round(Math.log2(v)*2),unit=Math.max(2,Math.round(2**(band/2)*.32))
    const key=band+':'+Math.round(b/unit)
    if(!groups.has(key))groups.set(key,[])
    groups.get(key).push({l,r,t,b,v})
  }
  for(const group of groups.values()){
    group.sort((a,b)=>a.l-b.l)
    for(let i=0;i<group.length;){
      const first=group[i++];let {l,r,t,b,v}=first,num=1
      while(i<group.length&&group[i].l-r<=v*1.65){
        const a=group[i++];r=Math.max(r,a.r);t=Math.min(t,a.t);b=Math.max(b,a.b);v=Math.max(v,a.v);num++
      }
      if(num>=3&&r-l>=1.05*v&&b-t<=1.6*v)add(text,[l/w,t/h,(r-l+1)/w,(b-t+1)/h,v/(.72*w)])
    }
  }
  return {text,lines,partial:text.length>=limit||lines.length>=limit}
}
export function analyze(meta,canvas,opts){
  const a=opts.angle||0,odd=a%2,ratio=odd?meta.h/meta.w:1
  function transform([x,y,u,v,z]){
    for(let k=0;k<a;k++)[x,y,u,v]=[1-y-v,x,v,u]
    return [opts.fx?1-x-u:x,opts.fy?1-y-v:y,u,v,z*ratio]
  }
  let text=(meta.letters||[]).map(transform),lines=(meta.strokes||[]).map(transform)
  const estimatedText=!text.length||meta.emfText,estimatedLine=!lines.length
  if(!text.length||!lines.length){
    const s=Math.min(1,1800/Math.max(canvas.width,canvas.height))
    const w=Math.max(1,Math.round(canvas.width*s)),h=Math.max(1,Math.round(canvas.height*s))
    const tmp=new OffscreenCanvas(w,h),ctx=tmp.getContext('2d',{willReadFrequently:true})
    ctx.drawImage(canvas,0,0,w,h)
    const found=scan(ctx.getImageData(0,0,w,h).data,w,h)
    tmp.width=1
    if(!text.length)text=found.text
    if(!lines.length)lines=found.lines
    if(found.partial)meta.partial=true
  }
  delete meta.letters;delete meta.strokes
  const pixels=meta.vector?(Number.isFinite(meta.res)?meta.res*meta.w/72:null):meta.w
  return {text,lines,estimatedText:!!estimatedText,estimatedLine,pixels,partial:!!meta.partial}
}
export function assess(a,width,pt,line,dpi){
  const k=width*72/25.4
  const smallest=items=>items.reduce((p,q)=>!p||p[4]>q[4]?q:p,null)
  const first=smallest(a.text),thin=smallest(a.lines)
  const small=a.text.filter(r=>r[4]*k<pt),fine=a.lines.filter(r=>r[4]*k<line)
  const density=a.pixels==null?null:a.pixels*25.4/width
  return {first,size:first?first[4]*k:null,stroke:thin?thin[4]*k:null,small,fine,density,low:density!=null&&density<dpi}
}
export function csvRow(cells){
  return cells.map(x=>{
    const s=String(x??'')
    return '"'+(/^\s*[=+@-]/.test(s)?"'":'')+s.replaceAll('"','""')+'"'
  }).join(',')
}
