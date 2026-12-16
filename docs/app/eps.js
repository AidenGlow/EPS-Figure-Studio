// SPDX-License-Identifier: AGPL-3.0-only
// Read only the DSC comments. Never decode and re-encode the PostScript payload.
const limit=128*1024
const latin=new TextDecoder('latin1')
const boxLine=/^%%(HiResBoundingBox|BoundingBox):[ \t]*([^\r\n]*)/gm
const number=/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[Ee][+-]?\d+)?$/

// In a dedicated worker, read only the DSC windows and stage the payload in strips.
function postscript(file,read){
  let bytes=read(file.slice(0,68))
  if(bytes.length>=4 && new DataView(bytes.buffer,bytes.byteOffset,4).getUint32(0,true)===0xc6d3d0c5){
    const error='EPS 二进制文件头损坏，无法定位图像数据。'
    if(bytes.length<12)throw Error(error)
    const view=new DataView(bytes.buffer,bytes.byteOffset,12)
    const offset=view.getUint32(4,true),length=view.getUint32(8,true)
    if(offset<12||!length||offset+length>file.size)throw Error(error)
    file=file.slice(offset,offset+length)
    bytes=read(file.slice(0,68))
  }
  // Some editors prepend a UTF-8 signature, a printer Ctrl-D, or blank lines.
  let i=bytes[0]===239&&bytes[1]===187&&bytes[2]===191?3:0
  while(i<64&&[4,9,10,12,13,32].includes(bytes[i]))i++
  if(bytes[i]!==37||bytes[i+1]!==33||bytes[i+2]!==80||bytes[i+3]!==83)
    throw Error('文件头与 EPS 格式不符，请检查文件是否完整。')
  return file.slice(i)
}

function bounds(ps,read){
  const stop=/[\r\n](?:%%(?:EndComments|BeginPreview|BeginProlog|BeginSetup|BeginDocument|Page:)|[ \t]*[^%\s])/
  let head=latin.decode(read(ps.slice(0,4096))),end=head.search(stop)
  if(end<0&&head.length<ps.size){
    head=latin.decode(read(ps.slice(0,limit)))
    end=head.search(stop)
  }
  const header=end<0?head:head.slice(0,end)
  let normal,precise
  function parseBoxes(text){
    for(const [,kind,value] of text.matchAll(boxLine)){
      const fields=value.trim().split(/\s+/,4)
      if(fields.length!==4||!fields.every(v=>number.test(v)&&Math.abs(Number(v))<=1e7))continue
      const box=fields.map(Number)
      if(box[2]<=box[0]||box[3]<=box[1])continue
      if(kind==='HiResBoundingBox')precise=box
      else normal=box
    }
  }
  parseBoxes(header)
  if(/\(atend\)/i.test(header)||(!normal&&!precise)){
    const tail=ps.size===head.length?head:latin.decode(read(ps.slice(-limit)))
    // Do not use a nested document's trailer if the outer %%Trailer is omitted.
    const marker=Math.max(tail.lastIndexOf('%%Trailer'),tail.lastIndexOf('%%EndDocument'))
    if(marker>=tail.lastIndexOf('%%BeginDocument'))parseBoxes(tail.slice(Math.max(0,marker)))
  }
  return precise||normal
}

export function epsInput(file,override,info={},prolog=''){
  const reader=new FileReaderSync()
  const read=blob=>new Uint8Array(reader.readAsArrayBuffer(blob))
  const ps=postscript(file,read)
  // Ghostscript can rescale a Type 3 font matrix and its text size inversely.
  // Retain only matching source font bounds, never the program or font bytes.
  if(!info.type3Boxes&&latin.decode(read(ps.slice(0,4096))).includes('%%Creator: Matplotlib')){
    const source=latin.decode(read(ps.slice(0,524288)))
    const pattern=/\/FontMatrix\s*\[\s*([\d.]{2,18})\s+0\s+0\s+\1\s+0\s+0\s*\]\s+def\s+\/FontBBox\s*\[([-\d\s]{7,64})\]\s+def\s+\/FontType\s+3\s+def/g
    info.type3Boxes=[]
    for(const [,scale,box] of source.matchAll(pattern)){
      if(+scale>0)info.type3Boxes.push([box.trim().split(/\s+/).map(Number).join(','),+scale])
      if(info.type3Boxes.length===128)break
    }
  }
  const box=override||bounds(ps,read)
  if(!box)return null
  if(!override)info.declared=box
  if(!override&&(box[0]||box[1]))
    info.protectedOrigin=/^(?:%[^\r\n]*[\r\n]+[ \t]*)+(?:initgraphics|initmatrix)(?=\s)/.test(latin.decode(read(ps.slice(0,4096))))
  // Like the desktop reader, give EPSCrop explicit bounds even for (atend).
  const outer=box.map((n,i)=>i<2?Math.floor(n):Math.ceil(n))
  const coords=box.map(v=>Number(v.toFixed(8))).join(' ')
  // Print-driver EPS may reset the page matrix, losing the crop offset.
  const reset=override||info.protectedOrigin?'/initmatrix [matrix currentmatrix /setmatrix load] cvx def\n'+
    '/initgraphics [/initgraphics load matrix currentmatrix /setmatrix load] cvx def\n':''
  const header=new TextEncoder().encode('%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: '+outer.join(' ')+
    '\n%%HiResBoundingBox: '+coords+'\n%%EndComments\n'+reset+prolog)
  return fs=>{
    const stream=fs.open('source','w')
    try{
      fs.truncate('source',header.length+ps.size)
      fs.write(stream,header,0,header.length)
      const chunk=1024*1024
      for(let i=0;i<ps.size;i+=chunk){
        const part=read(ps.slice(i,i+chunk))
        fs.write(stream,part,0,part.length)
      }
    }finally{fs.close(stream)}
  }
}

const encoder=new TextEncoder()
function pageBox(w,h){
  if(![w,h].every(v=>v>0&&v<=1e7))throw Error('无效页面尺寸')
  return '%%BoundingBox: 0 0 '+Math.ceil(w)+' '+Math.ceil(h)+'\n'+
    '%%HiResBoundingBox: 0 0 '+w.toFixed(8)+' '+h.toFixed(8)+'\n'
}

// Both EPSI paths use a monochrome thumbnail, independent of the artwork's resolution.
export function epsPreview(w,h,dark){
  let text='%%BeginPreview: '+w+' '+h+' 1 '+h+'\n'
  for(let y=0;y<h;y++){
    text+='% '
    for(let x=0;x<w;x+=8){
      let bits=0
      for(let k=0;k<8&&x+k<w;k++)if(dark(y*w+x+k))bits|=128>>k
      text+=bits.toString(16).padStart(2,'0')
    }
    text+='\n'
  }
  return text+'%%EndPreview\n'
}

// eps2write returns the ink extent, which need not match the selected page.
// Only replace its DSC lines. Do not decode or alter embedded fonts and images.
export function frameEps(eps,w,h,preview=''){
  const head=latin.decode(eps.subarray(0,8192))
  const bounds=/^%%BoundingBox:[^\r\n]*\r?\n%%HiResBoundingBox:[^\r\n]*\r?\n/m.exec(head)
  const end=/^%%EndComments\r?\n/m.exec(head)
  if(!bounds||!end||bounds.index>=end.index)throw Error('无法确认生成的 EPS 画布边界。')
  const box=encoder.encode(pageBox(w,h)),extra=encoder.encode(preview)
  const after=bounds.index+bounds[0].length,at=end.index+end[0].length
  const delta=box.length-bounds[0].length
  const out=new Uint8Array(eps.length+delta+extra.length)
  out.set(eps.subarray(0,bounds.index))
  out.set(box,bounds.index)
  out.set(eps.subarray(after,at),after+delta)
  out.set(extra,at+delta)
  out.set(eps.subarray(at),at+delta+extra.length)
  return out
}

// Raster content is already composited on white. As in the desktop app,
// write lossless RGB strips instead of round-tripping a full PNG through PDF.
export async function rasterEps(canvas,wp,hp,epsi){
  const {Zlib}=await import('./vendor/fflate/browser.js')
  const {width:w,height:h}=canvas,ctx=canvas.getContext('2d')
  let preview=''
  if(epsi){
    const scale=240/Math.max(w,h)
    const pw=Math.max(1,Math.round(w*scale)),ph=Math.max(1,Math.round(h*scale))
    const thumb=new OffscreenCanvas(pw,ph).getContext('2d')
    thumb.drawImage(canvas,0,0,pw,ph)
    const rgba=thumb.getImageData(0,0,pw,ph).data
    preview=epsPreview(pw,ph,i=>rgba[i*4]*.299+rgba[i*4+1]*.587+rgba[i*4+2]*.114<160)
  }
  const header=encoder.encode('%!PS-Adobe-3.0 EPSF-3.0\n'+pageBox(wp,hp)+
    '%%LanguageLevel: 3\n%%DocumentData: Clean7Bit\n%%Pages: 1\n%%EndComments\n'+preview+
    'gsave\n'+wp.toFixed(8)+' '+hp.toFixed(8)+' scale\n/DeviceRGB setcolorspace\n'+
    '<< /ImageType 1 /Width '+w+' /Height '+h+' /BitsPerComponent 8 /Decode [0 1 0 1 0 1] '+
    '/ImageMatrix ['+w+' 0 0 -'+h+' 0 '+h+'] /DataSource currentfile /ASCIIHexDecode filter /FlateDecode filter >> image\n')
  const footer=encoder.encode('>\ngrestore\nshowpage\n%%EOF\n')
  const chunks=[]
  let total=0
  const zip=new Zlib({level:6},chunk=>{chunks.push(chunk);total+=chunk.length})
  const rows=Math.max(1,Math.min(64,Math.floor(524288/(4*w))))
  for(let y=0;y<h;y+=rows){
    const count=Math.min(rows,h-y),rgba=ctx.getImageData(0,y,w,count).data
    const rgb=new Uint8Array(rgba.buffer,rgba.byteOffset,w*count*3)
    for(let j=0,k=0;j<rgb.length;k+=4){
      rgb[j++]=rgba[k];rgb[j++]=rgba[k+1];rgb[j++]=rgba[k+2]
    }
    zip.push(rgb,y+count===h)
  }
  const digits=encoder.encode('0123456789ABCDEF')
  const out=new Uint8Array(header.length+total*2+Math.floor(total/64)+footer.length)
  out.set(header)
  let pos=header.length,column=0
  for(const chunk of chunks)for(let i=0;i<chunk.length;i++){
    const b=chunk[i]
    out[pos++]=digits[b>>4];out[pos++]=digits[b&15]
    if(++column===64){out[pos++]=10;column=0}
  }
  out.set(footer,pos)
  return out
}
