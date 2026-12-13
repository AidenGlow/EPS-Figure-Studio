import {region,analyze} from './audit.js'
// SPDX-License-Identifier: AGPL-3.0-only
import './offline-assets.js'
import './engines.js'
import {drawing,coverage,bounds,difference} from './inspect.js'
import {direct,details,tiffBitmap} from './precision.js'
import {ext,dimensions,previewScale,marks,full,layout,transform,simulate} from './graphics.js'
import {encode} from './encode.js'
import {openEmf} from './emf.js'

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
async function gs(data,toPDF) {
  notice('正在本机加载 Ghostscript 并处理 '+(toPDF?'EPS':'PDF')+'…')
  const load=(await import('./vendor/gs/gs.js')).default
  const mod=await load({wasmBinary:await binary('vendor/gs/gs.wasm'),noInitialRun:true,print:()=>{},printErr:()=>{}})
  if(toPDF && data.length>12 && data[0]===197 && data[1]===208 && data[2]===211 && data[3]===198) {
    const header=new DataView(data.buffer,data.byteOffset), offset=header.getUint32(4,true)
    data=data.subarray(offset,offset+header.getUint32(8,true))
  }
  // Only constant names enter the private, short-lived Emscripten filesystem.
  mod.FS.writeFile('source',data)
  const result=mod.callMain(['-q','-dSAFER','-dBATCH','-dNOPAUSE','-dFirstPage=1','-dLastPage=1',
    '-dAutoRotatePages=/None',...(toPDF?['-dEPSCrop','-sDEVICE=pdfwrite']:['-sDEVICE=eps2write']),
    '-sOutputFile=dest','-f','source'])
  if(result) throw Error('Ghostscript 转换失败，请检查源文件及字体')
  const out=mod.FS.readFile('dest')
  if(!out.length) throw Error('未生成有效页面')
  return out
}
function inspect(page,meta) {
  try {
    const text=page.toStructuredText('preserve-images')
    let images=0, small=Infinity, res=Infinity
    const fonts=new Set(),boxes=[]
    text.walk({
      onChar(c,origin,font,size,quad){
        fonts.add(font.getName())
        if(size>0&&c.trim()){
          small=Math.min(small,size)
          const [a,b,c1,d,e,f,g,h]=quad
          region(meta,'letters',[Math.min(a,c1,e,g),Math.min(b,d,f,h),Math.max(a,c1,e,g),Math.max(b,d,f,h)],size)
        }
      },
      onImageBlock(box,m,image){
        images++;boxes.push(box)
        res=Math.min(res,72*image.getWidth()/Math.hypot(m[0],m[1]),72*image.getHeight()/Math.hypot(m[2],m[3]))
      }
    })
    Object.assign(meta,{coverage:coverage(meta,boxes),images,fonts:[...fonts].slice(0,6).join('、'),small,res})
    text.destroy()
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
async function decode(file,index,preview,svg) {
  const type=ext(file)
  if(type==='emf')return openEmf(await file.arrayBuffer())
  if(['eps','pdf','tif','tiff'].includes(type)) {
    let data=new Uint8Array(await file.arrayBuffer())
    if(type==='eps'){
      data=await gs(data,true)
      if(preview&&data.byteLength<=8*1048576)postMessage({pdf:new Blob([data],{type:'application/pdf'})})
    }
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
    if(tiff) {
      Object.assign(meta,details(data,type))
      const image=new m.Image(data)
      meta.w=image.getWidth();meta.h=image.getHeight()
      check(meta.w,meta.h,48e6)
    } else if(preview){inspect(page,meta);drawing(m,page,meta)}
    if(!(r>x&&b>y)) throw Error('无效页面尺寸')
    return {meta,draw(device,w,h,area,pad=0){
      const sx=w/area[2], sy=h/area[3], ax=sx/(r-x), ay=sy/(b-y)
      page.run(device,[ax,0,0,ay,pad-x*ax-area[0]*sx,pad-y*ay-area[1]*sy])
    }}
  }
  const bitmap=svg?.bitmap || await createImageBitmap(file)
  const meta=svg?.meta || {vector:false,w:bitmap.width,h:bitmap.height,pages:1}
  check(bitmap.width,bitmap.height,48e6)
  return {meta,bitmap}
}
function render(source,w,h,area,m,alpha,consume=true) {
  const canvas=new OffscreenCanvas(w,h), ctx=canvas.getContext('2d',{willReadFrequently:true})
  if(!alpha){ctx.fillStyle='white';ctx.fillRect(0,0,w,h)}
  if(source.drawEmf){
    source.drawEmf(ctx,w,h,area)
  } else if(source.bitmap) {
    const {width,height}=source.bitmap
    ctx.drawImage(source.bitmap,area[0]*width,area[1]*height,area[2]*width,area[3]*height,0,0,w,h)
    if(consume)source.bitmap.close()
  } else {
    const pix=new m.Pixmap(m.ColorSpace.DeviceRGB,[0,0,w,h],true)
    pix.clear(alpha?0:255)
    const dev=new m.DrawDevice(m.Matrix.identity,pix)
    source.draw(dev,w,h,area)
    dev.close()
    const img=ctx.createImageData(w,h)
    img.data.set(pix.getPixels())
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
  const m=await mupdf()
  const pad=(opts.pad||0)*72/25.4
  const pixelSize=canvas&&!source.meta.vector
  const width=pixelSize?w*72/dpi:opts.width?opts.width*72/25.4:source.meta.w*area[2]+2*pad
  if(width<=2*pad)throw Error('留白超过目标尺寸')
  const height=pixelSize?h*72/dpi:(width-2*pad)*source.meta.h*area[3]/(source.meta.w*area[2])+2*pad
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
    source.draw(dev,width-2*pad,height-2*pad,area,pad)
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
  const eps=await gs(data,false)
  if(fmt!=='epsi')return eps
  const doc=m.Document.openDocument(data,'preview.pdf')
  const factor=Math.min(240/width,240/height)
  const pix=doc.loadPage(0).toPixmap(m.Matrix.scale(factor,factor),m.ColorSpace.DeviceGray,false)
  const gray=pix.getPixels(),pw=pix.getWidth(),ph=pix.getHeight()
  let preview='%%BeginPreview: '+pw+' '+ph+' 1 '+ph+'\n'
  for(let y=0;y<ph;y++){
    preview+='% '
    for(let x=0;x<pw;x+=8){
      let byte=0
      for(let k=0;k<8&&x+k<pw;k++)if(gray[y*pw+x+k]<160)byte|=128>>k
      preview+=byte.toString(16).padStart(2,'0')
    }
    preview+='\n'
  }
  const end=new TextDecoder('latin1').decode(eps.subarray(0,8192)).indexOf('%%EndComments')
  const at=eps.indexOf(10,Math.max(end,0))+1
  const bytes=new TextEncoder().encode(preview+'%%EndPreview\n'),out=new Uint8Array(bytes.length+eps.length)
  out.set(eps.subarray(0,at));out.set(bytes,at);out.set(eps.subarray(at),at+bytes.length)
  return out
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
async function run({file,index=0,svg,ref,refSvg,fmt,dpi,area=full,shapes=[],zip,opts={}}) {
  if(zip) {
    const {zipSync}=await import('./vendor/fflate/browser.js')
    return {bytes:zipSync(zip,{level:0})}
  }
  const {angle=0,fx,fy,width=0,pad=0,trim=false,alpha=true,vision='original',budget=5e6}=opts
  const plain=!ref&&!shapes.length&&!angle&&!fx&&!fy&&vision==='original'
  if(fmt&&plain&&opts.precision&&alpha&&!width&&!pad&&!trim&&area.every((x,i)=>x===full[i])){
    if(opts.cap<24e6&&opts.sourcePixels>opts.cap)throw Error(LARGE)
    const bytes=await direct(file,fmt,dpi,mupdf)
    if(bytes)return {bytes}
  }
  const source=await open(file,index,!fmt&&!opts.thumb,svg), {meta}=source
  const m=source.draw?await mupdf():null
  if(source.drawEmf&&!fmt&&!opts.thumb)meta.track={w:meta.w,h:meta.h}
  if(angle%2)[meta.w,meta.h]=[meta.h,meta.w]
  if(!fmt&&!meta.vector)Object.assign(meta,details(new Uint8Array(await file.slice(0,1048576).arrayBuffer()),ext(file)))
  if(fmt&&trim){
    const [w,h]=dimensions(meta,dpi,area),s=previewScale(w,h,2e6)
    const probe=pixels(source,Math.max(1,Math.floor(w*s)),Math.max(1,Math.floor(h*s)),area,m,false,opts,false)
    const [x,y,u,v]=bounds(probe)
    area=[area[0]+x*area[2],area[1]+y*area[3],u*area[2],v*area[3]]
    probe.width=1
  }
  const docOut=['pdf','svg','eps','epsf','epsi'].includes(fmt)
  if(docOut && meta.vector && source.draw && plain)
    return {bytes:await documentOutput(source,null,0,0,area,fmt,dpi,opts)}
  let {w,h,margin}=layout(meta,dpi,area,fmt?opts:{})
  if(!fmt) {
    const factor=previewScale(w,h,budget)
    w=Math.max(1,Math.floor(w*factor));h=Math.max(1,Math.floor(h*factor))
    if(meta.vector) meta.previewDpi=dpi*factor
  }
  check(w,h)
  if(fmt&&w*h>(opts.cap||24e6))throw Error(LARGE)
  const cw=w-2*margin,ch=h-2*margin
  const transparent=fmt&&alpha&&!ref&&['png','webp','tif','tiff'].includes(fmt)
  // Audit the source bitmap before preview resampling and rotation. A zoom
  // change should not change the measured font or the position of the label.
  if(!fmt&&!opts.thumb&&source.bitmap)
    meta.audit=analyze(meta,source.bitmap,opts,true)
  let canvas=pixels(source,cw,ch,area,m,transparent,opts)
  if(!fmt&&!opts.thumb){
    if(meta.track){
      meta.letters=meta.track.letters;meta.partial=meta.track.partial;meta.emfText=true
      delete meta.track
    }
    meta.audit??=analyze(meta,canvas,opts)
    if(opts.auditOnly){canvas.width=1;return {meta}}
  }
  if(ref) {
    const other=await open(ref,0,false,refSvg)
    const rh=opts.equal?Math.max(1,Math.round(cw*other.meta.h/other.meta.w*area[3]/area[2])):ch
    const clipped=Math.min(ch,rh)
    const crop=[area[0],area[1],area[2],area[3]*clipped/rh]
    let second=render(other,cw,clipped,crop,other.draw?await mupdf():null,false)
    if(clipped<ch){
      const tmp=new OffscreenCanvas(cw,ch),ctx=tmp.getContext('2d')
      ctx.fillStyle='white';ctx.fillRect(0,0,cw,ch);ctx.drawImage(second,0,0);second=tmp
    }
    Object.assign(meta,difference(canvas,second,opts.mix,opts.highlight))
    second.width=1
  }
  if(!fmt&&!opts.thumb)meta.bounds=bounds(canvas)
  if(fmt)marks(canvas.getContext('2d'),shapes,area)
  simulate(canvas.getContext('2d'),vision)
  if(!fmt)return {meta,bitmap:canvas.transferToImageBitmap()}
  if(margin){
    const large=new OffscreenCanvas(w,h),ctx=large.getContext('2d')
    if(!transparent){ctx.fillStyle='white';ctx.fillRect(0,0,w,h)}
    ctx.drawImage(canvas,margin,margin);canvas.width=1;canvas=large
  }
  const bytes=docOut?await documentOutput(source,canvas,w,h,area,fmt,dpi):await encode(canvas,fmt,dpi,opts)
  return {bytes}
}
onmessage=async e=>{
  try {
    const result=await run(e.data)
    postMessage(result,result.bitmap||result.bytes?[result.bitmap||result.bytes.buffer]:[])
  } catch(error) {
    postMessage({error:error.message || '无法解码此文件'})
  }
}
