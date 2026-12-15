// SPDX-License-Identifier: AGPL-3.0-only
// Each record is [left, top, width, height, size / full image width].
// The first four coordinates are fractions of their respective axes.
const limit=2048
// Once the overlay is full, only a thinner stroke can replace the first entry.
export function needsStrokeBox(meta,width){
  if(!meta.strokes||meta.strokes.length<limit)return true
  meta.partial=true
  return width/meta.w<meta.strokes[0][4]
}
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
  if((type==='letters'||type==='fontRegions')&&prev&&Math.abs(prev[4]-z)<1e-6&&Math.abs(prev[1]-y)<.15*prev[3]&&
    Math.abs(x-prev[0]-prev[2])<z*.7){
    prev[2]=Math.max(prev[2],u-prev[0]);prev[3]=Math.max(prev[3],v-prev[1]);return
  }
  if(list.length===limit)meta.partial=true
  add(list,[x,y,u-x,v-y,z])
}

// Accumulate the fractional coverage at both antialiased edges instead of
// counting every touched pixel as a full stroke. Sample the middle of a rule
// to avoid line caps. Colour and thickness can be ambiguous below one pixel.
function ruleWidth(gray,w,h,bg,contrast,l,r,t,b){
  const vertical=b-t>r-l,stride=vertical?1:w
  const start=vertical?t:l,end=vertical?b:r
  const low=vertical?l:t,high=vertical?r:b,max=vertical?w:h
  const lo=Math.max(0,low-1),hi=Math.min(max-1,high+1)
  let sum=0,peak=0,n=0
  for(let a=start+2;a<=end-2;a+=Math.ceil((end-start)/80)){
    const offset=vertical?a*w:a
    n++
    for(let k=lo;k<=hi;k++){
      const d=Math.abs(gray[offset+k*stride]-bg)
      if(d>5)sum+=d
      peak=Math.max(peak,d)
    }
  }
  const full=high-low>=2?peak:contrast
  return Math.min(high-low+1,sum/(n*Math.max(1,full)))
}

// Collect nearby glyphs on a common line before estimating cap height.
// A lowercase-only fragment must not become a second, smaller font size.
function readRow(group,text,w,h,gray,bg,threshold,minCount){
  group.sort((a,b)=>a.l-b.l)
  for(let i=0;i<group.length;){
    const start=i,first=group[i++]
    let {l,r,t,b,v}=first
    while(i<group.length&&group[i].l-r<=v*1.65){
      const a=group[i++];r=Math.max(r,a.r);t=Math.min(t,a.t);b=Math.max(b,a.b);v=Math.max(v,a.v)
    }
    const n=i-start
    if(n<minCount||r-l<1.05*v||b-t>1.65*v)continue
    if(n===2&&(Math.min(first.v,group[start+1].v)<v*.82||group[start+1].l-first.r>v*.5||
      Math.abs(first.area-group[start+1].area)<first.area*.08||first.u>v||group[start+1].u>v))continue
    const run=group.slice(start,i)
    // Equally spaced, identical filled symbols are usually scatter markers.
    if(n>=4&&run.every((a,j)=>Math.abs(a.v-first.v)<=1&&Math.abs(a.u-first.u)<=1&&
      Math.abs(a.area-first.area)<=first.area*.04&&Math.abs(a.l-l-j*(run[1].l-l))<=1))continue
    if(run.filter((a,j)=>j&&a.l<run[j-1].r-a.u*.25).length>=n*.3)continue
    const heights=run.map(a=>a.v).sort((a,b)=>b-a)
    const mixed=heights[n-1]<heights[0]*.82,tall=heights[Math.floor(n*(mixed ? .1 : .25))]
    const square=run.filter(a=>a.u>=a.v*.78&&a.u<=a.v*1.18&&a.v>=tall*.84).length
    // Square capitals and ideographs can have the same aspect ratio. Check
    // interior stroke frequency at a handful of scan lines as well.
    let complex=0
    if(square>=n*.3)for(const a of run){
      let dense=false
      for(let j=1;j<=5&&!dense;j++){
        const offset=Math.floor(a.t+a.v*j/6)*w
        let runs=0,last=false
        for(let x=a.l;x<=a.r;x++){
          const on=Math.abs(gray[offset+x]-bg)>threshold
          if(on&&!last)runs++
          last=on
        }
        dense=runs>=4
      }
      if(dense)complex++
    }
    const wide=complex>=Math.max(2,n*.20)
    // Align to the median baseline. Parentheses and descenders may span
    // the full line box, which is taller than the capitals in the same font.
    let cap=tall,ratio=wide ? .93 : .735
    if(mixed&&!wide&&n>=4){
      const baseline=run.map(a=>a.b).sort((a,b)=>a-b)[Math.floor(n/2)]
      const top=t
      cap=Math.min(heights[0],baseline-top+1)
      const lowerOnly=cap<tall*.82&&run.some(a=>a.v===tall&&a.u<=tall)&&run.filter(a=>a.t<=top+1).length>=n*.8
      // A high x-height relative to the capitals favours a larger
      // cap-to-em ratio. Ignore tall, fused descenders and punctuation.
      const lower=heights.filter(v=>v<cap*.88&&v>=cap*.55)
      const highX=lower.length&&lower[Math.floor(lower.length/2)]>=cap*.75
      ratio=lowerOnly ? .54 : highX ? .735 : .68
      if(!lowerOnly&&cap<tall*.65)cap=tall
    }
    const size=(cap-(mixed&&!wide&&cap>=13 ? .4 : .65))/ratio
    add(text,[l/w,t/h,(r-l+1)/w,(b-t+1)/h,size/w])
  }
}

// Least-squares fit along the longer axis. Only isolated, straight,
// continuous runs qualify. Reject curves, legends and intersecting axes.
function fittedWidth(gray,w,h,bg,contrast,l,r,t,b,stack,count){
  const vert=b-t>r-l,start=vert?t:l,span=vert?b-t:r-l,center=(start+span/2)
  if(span<48||count<span||count>span*8)return 0
  let xx=0,xy=0,mx=0,my=0
  for(let j=0;j<count;j++){
    const p=stack[j],x=p%w,y=(p/w)|0
    const a=(vert?y:x)-center,z=vert?x:y
    xx+=a*a;xy+=a*z;mx+=a;my+=z
  }
  const slope=(xy-mx*my/count)/(xx-mx*mx/count),offset=(my-slope*mx)/count
  if(!Number.isFinite(slope)||Math.abs(slope)>1.05)return 0
  const radius=count/span*.55+.65
  for(let j=0;j<count;j++){
    const p=stack[j],x=p%w,y=(p/w)|0
    if(Math.abs((vert?x:y)-offset-slope*((vert?y:x)-center))>radius)return 0
  }
  let sum=0,n=0,peak=0
  for(let a=start+2;a<=start+span-2;a+=Math.ceil(span/80)){
    const mid=offset+slope*(a-center)
    for(let k=Math.max(0,Math.floor(mid-radius));k<=Math.min((vert?w:h)-1,Math.ceil(mid+radius));k++){
      const d=Math.abs(gray[vert?a*w+k:k*w+a]-bg)
      if(d>5)sum+=d
      peak=Math.max(peak,d)
    }
    n++
  }
  return sum/(Math.hypot(1,slope)*n*Math.max(1,count>span*2?peak:contrast))
}

export function scan(data,w,h,reuse=false,known=[]){
  const text=[],lines=[],glyphs=[],n=w*h
  if(w<8||h<8)return {text,lines}
  // The preview supplies a disposable RGBA copy. Reuse it after computing gray.
  const gray=new Uint8Array(n),ink=new Uint8Array(n)
  const stack=reuse?new Int32Array(data.buffer,data.byteOffset,n):new Int32Array(n)
  let bg=0,min=255,max=0
  for(let i=0;i<n;i++){
    const k=i*4,l=(data[k]*77+data[k+1]*150+data[k+2]*29)>>8
    gray[i]=l;min=Math.min(l,min);max=Math.max(l,max)
    if(i%w===0||i%w===w-1||i<w||i>=n-w)bg+=l
  }
  bg/=2*(w+h)-4
  const dark=bg<128,contrast=dark?max-bg:bg-min
  if(contrast<24)return {text,lines}
  const threshold=Math.min(55,contrast*.28)
  for(let i=0;i<n;i++)ink[i]=Number((dark?gray[i]-bg:bg-gray[i])>threshold)
  // Keep native measurements and suppress their pixels before grouping raster text.
  let cleared=0
  for(const [x,y,u,v] of known){
    const l=Math.max(0,Math.floor(x*w)-1),r=Math.min(w,Math.ceil((x+u)*w)+1)
    const t=Math.max(0,Math.floor(y*h)-1),b=Math.min(h,Math.ceil((y+v)*h)+1)
    if(r<=l||b<=t)continue
    cleared+=(r-l)*(b-t)
    if(cleared>4*n)return {text,lines,partial:true}
    for(let row=t;row<b;row++)ink.fill(0,row*w+l,row*w+r)
  }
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
      const width=ruleWidth(gray,w,h,bg,contrast,l,r,t,b)
      add(lines,[l/w,t/h,u/w,v/h,width/w]);continue
    }
    if(Math.max(u,v)>=49&&Math.min(u,v)>2){
      const width=fittedWidth(gray,w,h,bg,contrast,l,r,t,b,stack,end)
      if(width>0){add(lines,[l/w,t/h,u/w,v/h,width/w]);continue}
    }
    if(v<5||v>Math.min(150,h*.26)||u<2||u>v*3.2||u<v*.1||end<.09*u*v||end>.92*u*v)continue
    if(glyphs.length>=10000)return {text:[],lines:[],partial:true}
    glyphs.push({l,r,t,b,u,v,area:end,mid:(t+b)/2})
  }
  glyphs.sort((a,b)=>a.mid-b.mid)
  const rows=[]
  for(const a of glyphs){
    let row
    for(let i=rows.length-1;i>=0&&a.mid-rows[i].mid<=a.v*.7;i--){
      const p=rows[i]
      if(Math.min(a.v,p.v)>=.52*Math.max(a.v,p.v)&&a.mid-p.mid<=.33*Math.max(a.v,p.v)){row=p;break}
    }
    if(!row)rows.push(row={mid:a.mid,v:a.v,items:[]})
    row.items.push(a)
  }
  for(const row of rows)readRow(row.items,text,w,h,gray,bg,threshold,known.length?4:2)
  return {text,lines,partial:text.length>=limit||lines.length>=limit}
}
export function analyze(meta,canvas,opts,sourceAxes=false){
  const a=opts.angle||0,odd=a%2,ratio=odd?meta.h/meta.w:1
  function transform([x,y,u,v,z]){
    for(let k=0;k<a;k++)[x,y,u,v]=[1-y-v,x,v,u]
    return [opts.fx?1-x-u:x,opts.fy?1-y-v:y,u,v,z*ratio]
  }
  let text=(meta.letters||[]).map(transform),lines=(meta.strokes||[]).map(transform)
  if(meta.fontRegions)meta.fontRegions=meta.fontRegions.map(transform)
  const estimatedLine=!lines.length
  if(meta.emfText)for(const record of text)record[5]=true
  {
    const s=Math.min(1,1800/Math.max(canvas.width,canvas.height))
    const w=Math.max(1,Math.round(canvas.width*s)),h=Math.max(1,Math.round(canvas.height*s))
    const tmp=new OffscreenCanvas(w,h),ctx=tmp.getContext('2d',{willReadFrequently:true})
    ctx.fillStyle='white';ctx.fillRect(0,0,w,h)
    ctx.drawImage(canvas,0,0,w,h)
    const found=scan(ctx.getImageData(0,0,w,h).data,w,h,true,sourceAxes?meta.letters:text)
    tmp.width=1
    for(const record of found.text){
      const entry=sourceAxes?transform(record):record
      entry[5]=true
      if(text.length>=limit)meta.partial=true
      add(text,entry)
    }
    if(!lines.length)lines=sourceAxes?found.lines.map(transform):found.lines
    if(found.partial)meta.partial=true
  }
  delete meta.letters;delete meta.strokes
  const pixels=meta.vector?(Number.isFinite(meta.res)?meta.res*meta.w/72:null):meta.w
  const first=text.reduce((r,t)=>!r||t[4]<r[4]?t:r,null)
  return {text,lines,estimatedText:!!first?.[5],estimatedLine,pixels,partial:!!meta.partial}
}
export function assess(a,width,pt,line,dpi){
  const k=width*72/25.4
  const smallest=items=>items.reduce((p,q)=>!p||p[4]>q[4]?q:p,null)
  const first=smallest(a.text),thin=smallest(a.lines)
  const small=a.text.filter(r=>r[4]*k<pt),fine=a.lines.filter(r=>r[4]*k<line)
  const density=a.pixels==null?null:a.pixels*25.4/width
  const reviewSize=a.text.some(r=>r[5]&&Math.abs(r[4]*k-pt)<=.55)
  return {first,reviewSize,size:first?first[4]*k:null,stroke:thin?thin[4]*k:null,small,fine,density,low:density!=null&&density<dpi}
}
export function csvRow(cells){
  return cells.map(x=>{
    const s=String(x??'')
    return '"'+(/^\s*[=+@-]/.test(s)?"'":'')+s.replaceAll('"','""')+'"'
  }).join(',')
}
