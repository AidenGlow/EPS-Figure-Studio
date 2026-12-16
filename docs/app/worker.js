import {region,analyze} from './audit.js'
// SPDX-License-Identifier: AGPL-3.0-only
import './offline-assets.js'
import './engines.js'
import {drawing,coverage,bounds,difference,comparisonGrid} from './inspect.js'
import {direct,details,tiffBitmap} from './precision.js'
import {ext,dimensions,previewScale,marks,full,layout,transform,simulate} from './graphics.js'
import {encode} from './encode.js'
import {openEmf} from './emf.js'
import {epsInput,frameEps,rasterEps,epsPreview} from './eps.js'
import {alternative} from './eps-fonts.js'

const notice = text => postMessage({text})
async function binary(path){
  const name=path.includes('/gs/')?'Ghostscript':'MuPDF'
  const tell=text=>postMessage({engine:true,text})
  let progress='正在准备 '+name+'，首次使用需要下载…'
  tell(progress)
  const wait=setInterval(()=>tell(progress),12000)
  try{
    const response=await self.figureEngine(path,(done,total)=>{
      progress=name+' · 已下载 '+done+' / '+total+' 个分块'
      tell(progress)
    })
    return new Uint8Array(await response.arrayBuffer())
  }finally{clearInterval(wait)}
}
let library
function mupdf(){
  return library??=(async()=>{
    self.$libmupdf_wasm_Module={wasmBinary:await binary('vendor/mupdf/mupdf-wasm.wasm')}
    try{return (await import('./vendor/mupdf/mupdf.js')).default}
    finally{delete self.$libmupdf_wasm_Module}
  })()
}
const LARGE='图片过大，请降低 DPI、缩小选区或使用 Windows 版'
function check(w,h,limit=24e6) {
  if(!(w>0&&h>0&&w*h<=limit&&Math.max(w,h)<=16384)) throw Error(LARGE)
}
let fontFiles=[],epsMode,cachedSubstitutions
let approved=[],epsInfo={}
async function gs(data,toPDF,substitutions,probe=false) {
  let measured
  let prolog=''
  if(toPDF)for(const name of approved.slice(0,12)){
    const target=typeof name==='string'&&alternative(name)
    if(!target)continue
    prolog+='/'+name+' /'+target+' findfont dup length dict copy dup /FontName /'+name+' put definefont pop\n'
    substitutions?.add(name+' → '+target)
  }
  if(toPDF&&epsMode==='recover'&&!probe)measured=await gs(data,true,null,true)
  if(toPDF&&!probe&&epsInfo.autoBox)measured=epsInfo.autoBox
  if(toPDF&&!probe&&epsInfo.checkBlank){
    const b=epsInfo.checkBlank
    const ink=await gs(data,true,null,true)
    if(!(ink[2]<b[0]||ink[3]<b[1]||ink[0]>b[2]||ink[1]>b[3]))throw Error('EPS bounds overlap')
    epsInfo={autoRecovered:true,autoBox:ink}
    measured=ink
  }
  let input=toPDF?epsInput(data,probe?[0,0,16384,16384]:measured,epsInfo,prolog):null
  if(toPDF&&!input){
    epsInfo.autoRecovered=true
    measured=await gs(data,true,null,true)
    input=epsInput(data,measured,epsInfo,prolog)
  }
  notice('正在本机加载 Ghostscript 并处理 '+(toPDF?'EPS':'PDF')+'…')
  const load=(await import('./vendor/gs/gs.js')).default
  const log=line=>{
    if(probe&&line.startsWith('%%HiResBoundingBox:')){
      const box=line.split(':')[1].trim().split(/\s+/).map(Number)
      if(box.length===4&&box.every(Number.isFinite)&&box[2]>box[0]&&box[3]>box[1])measured=box
    }
    if(!substitutions||substitutions.size>=12)return
    const hit=/^Substituting font ([\w.+-]{1,100}) for ([\w.+-]{1,100})\.$/.exec(line.trim())
    if(hit)substitutions.add(hit[2]+' → '+hit[1])
  }
  const mod=await load({wasmBinary:await binary('vendor/gs/gs.wasm'),noInitialRun:true,print:log,printErr:log})
  const args=[]
  if(input){
    input(mod.FS)
    if(fontFiles.length){
      mod.FS.mkdir('fonts')
      for(const [i,font] of fontFiles.entries())
        mod.FS.writeFile('fonts/'+i+'.ttf',new Uint8Array(await font.arrayBuffer()))
      args.push('-sFONTPATH=fonts')
    }
  }else mod.FS.writeFile('source',data)
  args.push('-dSAFER','-dBATCH','-dNOPAUSE','-dFirstPage=1','-dLastPage=1')
  if(probe){
    const result=mod.callMain([...args,'-q','-dFIXEDMEDIA','-sDEVICE=bbox','-r144',
      '-dDEVICEWIDTHPOINTS=16384','-dDEVICEHEIGHTPOINTS=16384','-c','8192 8192 translate','-f','source','-c','showpage'])
    mod.FS.unlink('source')
    if(result||!measured||measured[0]<=0||measured[1]<=0||measured[2]>=16384||measured[3]>=16384)
      throw Error('无法安全重算 EPS 边界，请检查内容或切回标准模式。')
    return measured.map((v,i)=>v-(i<2?8193:8191))
  }
  if(toPDF&&epsMode==='outline')args.push('-dNoOutputFonts')
  const result=mod.callMain([...args,
    '-dAutoRotatePages=/None',...(toPDF?['-dEPSCrop','-sDEVICE=pdfwrite']:['-sDEVICE=eps2write']),
    '-sOutputFile=dest','-dEmbedAllFonts=true','-dSubsetFonts=true','-c','<< /NeverEmbed [] >> setdistillerparams','-f','source'])
  if(result) throw Error('Ghostscript 转换失败，请检查源文件及字体')
  mod.FS.unlink('source')
  const out=mod.FS.readFile('dest')
  if(!out.length) throw Error('未生成有效页面')
  return out
}
// For large EPS files retire the interpreter and its virtual filesystem before
// allocating the MuPDF heap. Only the resulting PDF crosses the worker boundary.
async function prepareEPS(file,substitutions){
  if(file.size<16*1048576||typeof Worker!=='function')return gs(file,true,substitutions)
  let worker
  try{worker=new Worker(import.meta.url,{type:'module'})}
  catch{return gs(file,true,substitutions)}
  try{
    return await new Promise((resolve,reject)=>{
      worker.onerror=e=>reject(Error(e.message||'渲染组件加载失败，请刷新页面'))
      worker.onmessage=({data})=>{
        if(data.error)return reject(Error(data.error))
        if(!data.bytes)return postMessage(data)
        for(const font of data.substitutions)substitutions.add(font)
        epsInfo=data.epsInfo
        resolve(data.bytes)
      }
      worker.postMessage({stageEPS:file,fontFiles,epsMode,approved,epsInfo})
    })
  }finally{worker.terminate()}
}
// Match by font bounds and compare the original and PDF font matrices.
// Only compensate a verified power-of-ten change in the unit scale.
function rescaledFonts(page,boxes){
  const scales=new Map()
  if(!boxes?.length)return scales
  const target=page.getObject(),fonts=target.get('Resources','Font')
  try{
    fonts.forEach(font=>{
      try{
        const type=font.get('Subtype')
        try{if(type.asName()!=='Type3')return}finally{type.destroy()}
        const matrix=font.get('FontMatrix'),bounds=font.get('FontBBox')
        try{
          const m=matrix.asJS(),box=bounds.asJS()
          if(!Array.isArray(m)||!Array.isArray(box)||m.length!==6||m[0]!==m[3]||m[1]||m[2])return
          const key=box.join(','),matches=boxes.filter(([id])=>id===key)
          if(matches.length!==1)return
          const ratio=m[0]/matches[0][1]
          const factor=[.01,.1,10,100].find(f=>Math.abs(ratio/f-1)<.0001)
          if(factor)scales.set('Type3 ('+font.asIndirect()+' 0 R)',factor)
        }finally{matrix.destroy();bounds.destroy()}
      }finally{font.destroy()}
    })
  }finally{fonts.destroy();target.destroy()}
  return scales
}
function inspect(page,meta) {
  try {
    const scaled=rescaledFonts(page,meta.type3Boxes)
    const text=page.toStructuredText('preserve-images')
    let images=0, small=Infinity, res=Infinity
    const fonts=new Set(),boxes=coverage(meta)
    const replaced=new Set((meta.substitutions||[]).map(s=>s.split(' → ')[0]))
    try{text.walk({
      onChar(c,origin,font,size,quad){
        let name
        try{
          if(fonts.size<6||replaced.size||scaled.size)name=font.getName()
          if(fonts.size<6)fonts.add(name)
        }finally{font.destroy()}
        if(size>0&&c.trim()){
          if(scaled.has(name))size*=scaled.get(name)
          small=Math.min(small,size)
          const [a,b,c1,d,e,f,g,h]=quad
          const box=[Math.min(a,c1,e,g),Math.min(b,d,f,h),Math.max(a,c1,e,g),Math.max(b,d,f,h)]
          region(meta,'letters',box,size)
          if(replaced.size&&replaced.has(name?.replace(/^[A-Z]{6}\+/,'')))region(meta,'fontRegions',box,size)
        }
      },
      onImageBlock(box,m,image){
        images++;boxes.add(box)
        try{res=Math.min(res,72*image.getWidth()/Math.hypot(m[0],m[1]),72*image.getHeight()/Math.hypot(m[2],m[3]))}
        finally{image.destroy()}
      }
    })}finally{text.destroy()}
    Object.assign(meta,{coverage:boxes.percent(),images,fonts:[...fonts].join('、'),small,res})
  } catch { /* The page can still be rendered without structured text. */ }
}
async function open(file,index,preview,svg) {
  const source=await decode(file,index,preview,svg)
  const {meta}=source,o=meta.orientation
  if(!(o>=2&&o<=8))return source
  // Apply the file orientation before user rotations, cropping and comparisons.
  const matrices=[null,null,[-1,0,0,1,1,0],[-1,0,0,-1,1,1],[1,0,0,-1,0,1],
    [0,1,1,0,0,0],[0,1,-1,0,1,0],[0,-1,-1,0,1,1],[0,-1,1,0,0,1]]
  const raw=source.bitmap||render(source,meta.w,meta.h,full,await mupdf(),true)
  if(o>=5)[meta.w,meta.h]=[meta.h,meta.w]
  const canvas=new OffscreenCanvas(meta.w,meta.h),ctx=canvas.getContext('2d')
  const [a,b,c,d,x,y]=matrices[o]
  ctx.setTransform(a,b,c,d,x*meta.w,y*meta.h)
  ctx.drawImage(raw,0,0)
  raw.close?.()
  return {meta,bitmap:canvas.transferToImageBitmap()}
}
let quickPreview=false
async function decode(file,index,preview,svg) {
  const type=ext(file)
  if(type==='emf')return openEmf(await file.arrayBuffer())
  if(['eps','pdf','tif','tiff'].includes(type)) {
    const substitutions=new Set()
    let data
    if(type==='eps'){
      data=await prepareEPS(file,substitutions)
      if(preview&&data.byteLength<=8*1048576)postMessage({pdf:new Blob([data],{type:'application/pdf'}),substitutions:[...substitutions],epsInfo})
    }else data=new Uint8Array(await file.arrayBuffer())
    notice('正在本机解析页面…')
    const tiff=type.startsWith('tif')
    if(tiff){
      const info=details(data,type)||{}
      const bitmap=await tiffBitmap(data,info)
      if(bitmap)return {bitmap,meta:{...info,w:bitmap.width,h:bitmap.height,pages:1,vector:false}}
    }
    const m=await mupdf()
    const doc=m.Document.openDocument(data,tiff?'input.tif':'input.pdf')
    if(doc.needsPassword()) throw Error('请先在本机解除 PDF 密码保护')
    const page=doc.loadPage(index),[x,y,r,b]=page.getBounds()
    const meta={w:r-x,h:b-y,vector:!tiff,pages:tiff?1:doc.countPages()}
    if(type==='eps'||type==='pdf'&&preview)Object.assign(meta,epsInfo)
    // MuPDF reports single-precision page boxes. Restore decimal point units
    // before DPI multiplication, e.g. 412.68 pt at 300 dpi is exactly 1719.5.
    if(meta.vector){
      const box=epsInfo.autoBox||epsInfo.declared
      for(const [i,key] of ['w','h'].entries()){
        const value=meta[key],declared=box&&box[i+2]-box[i]
        meta[key]=declared>0&&Math.abs(declared-value)<.005 ?
          Math.round(declared*1e8)/1e8 : Math.round(value*1e4)/1e4
      }
    }
    if(substitutions.size)meta.substitutions=[...substitutions]
    else if(type==='pdf'&&preview&&cachedSubstitutions?.length)meta.substitutions=cachedSubstitutions
    if(tiff) {
      Object.assign(meta,details(data,type))
      const image=new m.Image(data)
      meta.w=image.getWidth();meta.h=image.getHeight()
      check(meta.w,meta.h,48e6)
    } else if(preview){
      if(quickPreview){
        const ratio=previewScale(meta.w,meta.h,300000)
        const w=Math.max(1,Math.floor(meta.w*ratio)),h=Math.max(1,Math.floor(meta.h*ratio))
        try{
          const canvas=render({draw(dev){page.run(dev,placement(w,h,full))}},w,h,full,m,false)
          const overview=canvas.transferToImageBitmap()
          postMessage({overview},[overview])
        }catch{/* Continue with the normal preview if early painting is unavailable. */}
      }
      inspect(page,meta);drawing(m,page,meta)
    }
    if(!(r>x&&b>y)) throw Error('无效页面尺寸')
    function placement(w,h,area,pad=0,{angle=0,fx,fy}={}){
      // Map the source into the rotated unit square, flip in display space,
      // then apply the crop. All coordinates stay in points for vector output.
      let [a,b1,c,d,e,f]=[[1,0,0,1,0,0],[0,1,-1,0,1,0],[-1,0,0,-1,1,1],[0,-1,1,0,0,1]][angle%4]
      if(fx){a=-a;c=-c;e=1-e}
      if(fy){b1=-b1;d=-d;f=1-f}
      const sx=w/area[2],sy=h/area[3]
      a*=sx/(r-x);b1*=sy/(r-x);c*=sx/(b-y);d*=sy/(b-y)
      return [a,b1,c,d,pad+(e-area[0])*sx-x*a-y*c,pad+(f-area[1])*sy-x*b1-y*d]
    }
    return {meta,draw(device,...params){page.run(device,placement(...params))},
      epsPage(width,height,area,pad,opts){
        // The PDF drawing device rejects Type 3 fonts. Wrap the single GS page's
        // content streams instead, preserving CharProcs, encodings and curves.
        const w=width-2*pad,h=height-2*pad
        const view=m.Matrix.concat(page.getTransform(),placement(w,h,area,pad,opts))
        const matrix=m.Matrix.concat(view,[1,0,0,-1,0,height])
        const numbers=values=>values.map(n=>n.toFixed(12)).join(' ')
        const target=page.getObject(),old=target.get('Contents'),parts=doc.newArray()
        parts.push(doc.addStream('q\n'+numbers([pad,pad,w,h])+' re W n\n'+numbers(matrix)+' cm\n',{}))
        if(old.isArray())old.forEach(stream=>parts.push(stream))
        else if(!old.isNull())parts.push(old)
        parts.push(doc.addStream('\nQ\n',{}))
        target.put('Contents',parts)
        for(const key of ['MediaBox','CropBox'])target.put(key,[0,0,width,height])
        target.put('Rotate',0)
        target.put('UserUnit',1)
        const out=doc.saveToBuffer('garbage=1')
        try{return out.asUint8Array().slice()}finally{out.destroy()}
      }}
  }
  const bitmap=svg?.bitmap || await createImageBitmap(file)
  const meta=svg?.meta || {vector:false,w:bitmap.width,h:bitmap.height,pages:1}
  check(bitmap.width,bitmap.height,48e6)
  return {meta,bitmap}
}
function render(source,w,h,area,m,alpha,consume=true,viewport) {
  const canvas=new OffscreenCanvas(w,h), ctx=canvas.getContext('2d',{willReadFrequently:true})
  if(!alpha){ctx.fillStyle='white';ctx.fillRect(0,0,w,h)}
  if(source.drawEmf){
    if(viewport)ctx.translate(0,-viewport.box[1])
    source.drawEmf(ctx,w,viewport?.H||h,area)
  } else if(source.bitmap) {
    const {width,height}=source.bitmap
    ctx.drawImage(source.bitmap,area[0]*width,area[1]*height,area[2]*width,area[3]*height,0,-(viewport?.box[1]||0),w,viewport?.H||h)
    if(consume)source.bitmap.close()
  } else {
    const pix=new m.Pixmap(m.ColorSpace.DeviceRGB,viewport?.box||[0,0,w,h],true)
    pix.clear(alpha?0:255)
    const dev=new m.DrawDevice(m.Matrix.identity,pix)
    source.draw(dev,viewport?.W||w,viewport?.H||h,area,0,viewport?.visual)
    dev.close()
    // putImageData copies synchronously, before releasing the MuPDF buffer.
    const bytes=pix.getPixels()
    const img=new ImageData(new Uint8ClampedArray(bytes.buffer,bytes.byteOffset,bytes.byteLength),w,h)
    if(alpha){
      const d=img.data
      for(let i=0;i<d.length;i+=4)if(d[i+3]&&d[i+3]!==255)
        for(let j=i;j<i+3;j++)d[j]=d[j]*255/d[i+3]
    }
    ctx.putImageData(img,0,0)
    dev.destroy();pix.destroy()
  }
  return canvas
}
async function documentOutput(source,canvas,w,h,area,fmt,dpi,opts={}) {
  const pad=(opts.pad||0)*72/25.4
  const pixelSize=canvas&&!source.meta.vector
  const width=pixelSize?w*72/dpi:opts.width?opts.width*72/25.4:source.meta.w*area[2]+2*pad
  if(width<=2*pad)throw Error('留白超过目标尺寸')
  const height=pixelSize?h*72/dpi:(width-2*pad)*source.meta.h*area[3]/(source.meta.w*area[2])+2*pad
  if(canvas&&fmt.startsWith('eps'))return rasterEps(canvas,width,height,fmt==='epsi')
  const m=await mupdf()
  if(!canvas&&opts.epsPage&&fmt!=='svg'){
    const pdf=source.epsPage(width,height,area,pad,opts)
    return fmt==='pdf'?pdf:epsFromPDF(pdf,width,height,fmt,m)
  }
  const buf=new m.Buffer()
  const writer=new m.DocumentWriter(buf,fmt==='svg'?'svg':'pdf','')
  const dev=writer.beginPage([0,0,width,height])
  if(canvas) {
    const png=await canvas.convertToBlob({type:'image/png'})
    dev.fillImage(new m.Image(new Uint8Array(await png.arrayBuffer())),[width,0,0,height,0,0],1)
  } else {
    const path=new m.Path()
    path.rect(pad,pad,width-pad,height-pad)
    dev.clipPath(path,false,m.Matrix.identity)
    source.draw(dev,width-2*pad,height-2*pad,area,pad,opts)
    dev.popClip()
  }
  writer.endPage()
  writer.close()
  const data=buf.asUint8Array().slice()
  if(fmt==='svg') {
    // MuPDF emits point coordinates but omits units on the outer SVG dimensions.
    const stop=data.indexOf(62)+1
    if(!stop || stop>4096)throw Error('SVG 页面头无效')
    const root=new TextDecoder().decode(data.subarray(0,stop))
    const header=new TextEncoder().encode(root.replace(/ (width|height)="([^"]+)"/g,' $1="$2pt"'))
    const out=new Uint8Array(header.length+data.length-stop)
    out.set(header);out.set(data.subarray(stop),header.length)
    return out
  }
  if(!fmt.startsWith('eps'))return data
  return epsFromPDF(data,width,height,fmt,m)
}
async function epsFromPDF(data,width,height,fmt,m){
  let preview=''
  if(fmt==='epsi'){
    const doc=m.Document.openDocument(data,'preview.pdf'),page=doc.loadPage(0)
    const factor=Math.min(240/width,240/height)
    const pix=page.toPixmap(m.Matrix.scale(factor,factor),m.ColorSpace.DeviceGray,false)
    try{
      const gray=pix.getPixels()
      preview=epsPreview(pix.getWidth(),pix.getHeight(),i=>gray[i]<160)
    }finally{pix.destroy();page.destroy();doc.destroy()}
  }
  return frameEps(await gs(data,false),width,height,preview)
}
function pixels(source,w,h,area,m,alpha,opts,consume=true){
  const {angle=0,fx,fy}=opts, odd=angle%2
  if(!angle&&!fx&&!fy)return render(source,w,h,area,m,alpha,consume)
  const [x,y,u,v]=area
  const ax=fx?1-x-u:x,ay=fy?1-y-v:y
  const raw=[[ax,ay,u,v],[ay,1-ax-u,v,u],[1-ax-u,1-ay-v,u,v],[1-ay-v,ax,v,u]][angle]
  const tmp=render(source,odd?h:w,odd?w:h,raw,m,alpha,consume)
  const out=new OffscreenCanvas(w,h),ctx=out.getContext('2d')
  transform(ctx,w,h,opts);ctx.drawImage(tmp,-tmp.width/2,-tmp.height/2);ctx.resetTransform()
  tmp.width=1
  return out
}
async function run({file,index=0,svg,ref,refSvg,refApproved,refInfo,fmt,dpi,area=full,shapes=[],zip,opts={}}) {
  if(zip) {
    const {zipSync}=await import('./vendor/fflate/browser.js')
    return {bytes:zipSync(zip,{level:0})}
  }
  const {angle=0,fx,fy,width=0,pad=0,trim=false,alpha=true,vision='original',budget=5e6}=opts
  const vectorSafe=!ref&&!shapes.length&&vision==='original'
  if(ext(file)==='eps')opts.epsPage=true
  if(opts.epsPage&&fmt==='pdf'&&vectorSafe&&!angle&&!fx&&!fy&&!width&&!pad&&!trim&&area.every((x,i)=>x===full[i])){
    // An unchanged EPS already has a one-page PDF, either cached or produced here.
    return {bytes:ext(file)==='eps'?await gs(file,true):new Uint8Array(await file.arrayBuffer())}
  }
  if(fmt&&vectorSafe&&!angle&&!fx&&!fy&&opts.precision&&alpha&&!width&&!pad&&!trim&&area.every((x,i)=>x===full[i])){
    if(opts.cap<24e6&&opts.sourcePixels>opts.cap)throw Error(LARGE)
    const bytes=await direct(file,fmt,dpi,mupdf)
    if(bytes)return {bytes}
  }
  const source=await open(file,index,!fmt&&!opts.thumb,svg), {meta}=source
  const m=source.draw?await mupdf():null
  if(source.drawEmf&&!fmt&&!opts.thumb)meta.track={w:meta.w,h:meta.h}
  if(angle%2)[meta.w,meta.h]=[meta.h,meta.w]
  if(!fmt&&!meta.vector)Object.assign(meta,details(new Uint8Array(await file.slice(0,1048576).arrayBuffer()),ext(file)))
  // Freeze comparison resolution before zoom, crop and export. Never stretch the second page.
  let compared
  if(ref){
    approved=refApproved||[]
    epsInfo=refInfo||{}
    const other=await open(ref,0,false,refSvg)
    for(const [src,f] of [[source,file],[other,ref]])
      if(!src.meta.vector&&!src.meta.density)Object.assign(src.meta,details(new Uint8Array(await f.slice(0,1048576).arrayBuffer()),ext(f)))
    const g=comparisonGrid(meta,other.meta,opts.equal)
    check(g.aw,g.ah);check(g.bw,g.bh)
    const first=pixels(source,g.aw,g.ah,full,m,true,opts)
    const second=render(other,g.bw,g.bh,full,other.draw?await mupdf():null,true)
    const {canvas:result,...stats}=difference(first,second,opts.mix,opts.highlight,opts.threshold)
    if(result!==first)first.width=1
    second.width=1
    compared=result
    // The comparison has its own raster grid. Original document measurements
    // are invalid on that grid and must not be shown as comparison metadata.
    for(const key of ['small','line','letters','strokes','fontRegions','fonts','res','images','coverage','depth','colors','missing'])delete meta[key]
    Object.assign(meta,stats,{w:result.width,h:result.height,vector:false,density:g.dpi})
  }
  if(fmt&&trim){
    const [w,h]=dimensions(meta,dpi,area),s=previewScale(w,h,2e6)
    const probe=compared||pixels(source,Math.max(1,Math.floor(w*s)),Math.max(1,Math.floor(h*s)),area,m,false,opts,false)
    const [x,y,u,v]=bounds(probe)
    area=[area[0]+x*area[2],area[1]+y*area[3],u*area[2],v*area[3]]
    if(!compared)probe.width=1
  }
  const docOut=['pdf','svg','eps','epsf','epsi'].includes(fmt)
  if(docOut && meta.vector && source.draw && vectorSafe)
    return {bytes:await documentOutput(source,null,0,0,area,fmt,dpi,opts)}
  let {w,h,margin}=layout(meta,dpi,area,fmt?opts:{})
  if(!fmt&&!ref) {
    const factor=previewScale(w,h,budget)
    w=Math.max(1,Math.floor(w*factor));h=Math.max(1,Math.floor(h*factor))
    if(meta.vector) meta.previewDpi=dpi*factor
  }
  if(opts.stream&&['png','tiff','tif'].includes(fmt)&&vectorSafe&&!angle&&!fx&&!fy&&!margin&&
      (!source.drawEmf||w*h>opts.cap)&&(opts.stream==='disk'||w*h>=4e6)){
    const low=opts.cap<24e6,disk=opts.stream==='disk'
    check(w,h,disk?(low?48e6:120e6):(low?24e6:48e6))
    const {strips}=await import('./strips.js')
    const parts=[]
    async function write(part){
      if(!disk){parts.push(new Blob([part]));return}
      // Only one transfer may be outstanding. The parent owns commit/abort.
      await new Promise(resolve=>{
        self.onmessage=()=>resolve()
        postMessage({part},[part.buffer])
      })
    }
    // Clipping a long vector stroke in MuPDF may change its edge coverage.
    // Within the old pixel budget keep its original rasterizer and stream
    // just the encoder. Larger pages require guarded, overlapping bands.
    const whole=source.draw && w*h<=(opts.cap||24e6) ? render(source,w,h,area,m,alpha) : null
    const stats=await strips(w,h,dpi,fmt,alpha,(y,rows)=>{
      postMessage({engine:true,text:'分带导出 '+Math.round(100*(y+rows)/h)+'%'})
      if(whole)return whole.getContext('2d').getImageData(0,y,w,rows).data
      const top=Math.max(0,y-16),bottom=Math.min(h,y+rows+16)
      const c=render(source,w,bottom-top,area,m,alpha,false,{box:[0,top,w,bottom],W:w,H:h})
      const data=c.getContext('2d').getImageData(0,y-top,w,rows).data
      c.width=1
      return data
    },write,low)
    if(whole)whole.width=1
    source.bitmap?.close()
    return {stats,blob:disk?null:new Blob(parts,{type:fmt==='png'?'image/png':'image/tiff'})}
  }
  check(w,h)
  if(fmt&&w*h>(opts.cap||24e6))throw Error(LARGE)
  const cw=w-2*margin,ch=h-2*margin
  const transparent=fmt&&alpha&&!ref&&['png','webp','tif','tiff'].includes(fmt)
  // Audit the source bitmap before preview resampling and rotation. A zoom
  // change should not change the measured font or the position of the label.
  if(!ref&&!fmt&&!opts.thumb&&source.bitmap)
    meta.audit=analyze(meta,source.bitmap,opts,true)
  let canvas=compared
  if(!canvas)canvas=pixels(source,cw,ch,area,m,transparent,opts)
  else if(fmt&&(cw!==canvas.width||ch!==canvas.height||area.some((v,i)=>v!==full[i]))){
    canvas=new OffscreenCanvas(cw,ch)
    canvas.getContext('2d').drawImage(compared,area[0]*compared.width,area[1]*compared.height,
      area[2]*compared.width,area[3]*compared.height,0,0,cw,ch)
    compared.width=1
  }
  if(!fmt&&!opts.thumb){
    if(meta.track){
      meta.letters=meta.track.letters;meta.partial=meta.track.partial;meta.emfText=true
      delete meta.track
    }
    if(!ref)meta.audit??=analyze(meta,canvas,opts)
    if(opts.auditOnly){canvas.width=1;return {meta}}
  }
  if(!fmt&&!opts.thumb)meta.bounds=bounds(canvas,!ref&&opts.epsPage?meta:null)
  if(fmt)marks(canvas.getContext('2d'),shapes,area)
  simulate(canvas.getContext('2d'),vision)
  if(!fmt)return {meta,bitmap:canvas.transferToImageBitmap()}
  if(margin){
    const large=new OffscreenCanvas(w,h),ctx=large.getContext('2d')
    if(!transparent){ctx.fillStyle='white';ctx.fillRect(0,0,w,h)}
    ctx.drawImage(canvas,margin,margin);canvas.width=1;canvas=large
  }
  const bytes=docOut?await documentOutput(source,canvas,w,h,area,fmt,dpi,opts):await encode(canvas,fmt,dpi,opts)
  return {bytes}
}
// One dedicated worker per document. The caller
// serializes requests and terminates the worker to release the retained page.
let tileSource
async function renderTile({file,index=0,dpi,tile,visual={}}){
  if(file){
    if(tileSource||!['eps','pdf'].includes(ext(file)))throw Error('Invalid tile source')
    tileSource=await decode(file,index,false)
  }
  if(!tileSource||!Number.isInteger(dpi)||dpi<1||dpi>1200)throw Error('Invalid tile scale')
  let {w,h}=tileSource.meta
  if(visual.angle%2)[w,h]=[h,w]
  const W=Math.max(1,Math.round(w*dpi/72)),H=Math.max(1,Math.round(h*dpi/72)),[x,y,width,height]=tile
  if(![x,y,width,height].every(Number.isInteger)||x<0||y<0||width<1||height<1||
     width>1024||height>1024||x+width>W||y+height>H)throw Error('Invalid tile bounds')
  const guard=16
  const left=Math.max(0,x-guard),top=Math.max(0,y-guard),right=Math.min(W,x+width+guard),bottom=Math.min(H,y+height+guard)
  // Keep the page matrix identical to full-size rendering, including rounding.
  const canvas=render(tileSource,right-left,bottom-top,full,await mupdf(),false,true,{W,H,visual,box:[left,top,right,bottom]})
  try{
    simulate(canvas.getContext('2d'),visual.vision)
    return {bitmap:await createImageBitmap(canvas,x-left,y-top,width,height),W,H}
  }
  finally{canvas.width=canvas.height=1}
}
onmessage=async e=>{
  try {
    fontFiles=e.data.fontFiles||[]
    quickPreview=!!e.data.quickPreview
    approved=e.data.approved||[]
    epsInfo=e.data.epsInfo||{}
    cachedSubstitutions=e.data.cachedSubstitutions
    epsMode=e.data.epsMode
    if(!e.data.stageEPS&&epsMode==='outline'&&!['pdf','eps','epsi','epsf','svg'].includes(e.data.fmt))epsMode='standard'
    if(e.data.stageEPS){
      const fonts=new Set()
      const bytes=await gs(e.data.stageEPS,true,fonts)
      postMessage({bytes,substitutions:[...fonts],epsInfo},[bytes.buffer])
      return
    }
    const result=e.data.tile?await renderTile(e.data):await run(e.data)
    postMessage(result,result.bitmap||result.bytes?[result.bitmap||result.bytes.buffer]:[])
  } catch(error) {
    postMessage({error:error.message || '无法解码此文件'})
  }
}
