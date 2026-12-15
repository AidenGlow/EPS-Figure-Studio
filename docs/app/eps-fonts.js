// SPDX-License-Identifier: AGPL-3.0-only
// Keep the same conservative family/style whitelist as EpsFonts.cs.
export function alternative(name){
  const match=/^(DejaVuSansMono|DejaVuSans|DejaVuSerif|LiberationSans|LiberationSerif|LiberationMono|FreeSans|FreeSerif|FreeMono|Roboto|OpenSans|Calibri|Verdana|Georgia|Tahoma|Consolas)(?:-(Regular|Bold|Italic|Oblique|BoldItalic|BoldOblique))?$/.exec(name)
  if(!match)return
  const [,family,style='']=match,serif=family.endsWith('Serif')||family==='Georgia'
  const bold=style.includes('Bold'),italic=/Italic|Oblique/.test(style)
  const face=serif?'Times':family.endsWith('Mono')||family==='Consolas'?'Courier':'Helvetica'
  if(!bold&&!italic)return serif?'Times-Roman':face
  return face+'-'+(bold?'Bold':'')+(italic?(serif?'Italic':'Oblique'):'')
}

// FontData.blob() may return an entire TrueType collection. Inspect only
// directories and names, then copy the chosen face within the session budget.
export async function exactFace(blob,name,budget){
  if(blob.size<12||blob.size>128*1048576)return
  const read=async(p,n)=>new DataView(await blob.slice(p,p+n).arrayBuffer())
  const start=await read(0,12),ttc=start.getUint32(0)===0x74746366
  const faces=ttc?start.getUint32(8):1
  if(!faces||faces>128||(!ttc&&blob.size>budget))return
  const toc=ttc?await read(12,4*faces):null
  for(let i=0;i<faces;i++){
    const at=ttc?toc.getUint32(i*4):0
    if(at+12>blob.size)continue
    const dir=await read(at,4108),count=dir.getUint16(4),prefix=12+16*count
    if(dir.getUint32(0)!==65536||count>256||prefix>dir.byteLength)continue
    let os2,names,head,size=prefix
    const tables=[]
    for(let j=12;j<prefix;j+=16){
      const tag=dir.getUint32(j),pos=dir.getUint32(j+8),len=dir.getUint32(j+12)
      if(pos+len>blob.size||size+len>budget)break
      if(tag===0x4f532f32&&len>=10)os2=pos
      if(tag===0x6e616d65&&len>=6&&len<=1048576)names={pos,len}
      if(tag===0x68656164&&len>=12)head=size
      tables.push({j,pos,len,offset:size})
      size+=(len+3)&~3
    }
    if(tables.length!==count||!head||!os2||!names||size>budget)continue
    if((await read(os2+8,2)).getUint16(0)&0x302)continue
    const t=await read(names.pos,names.len),n=t.getUint16(2),strings=t.getUint16(4)
    if(n>4096||6+12*n>names.len)continue
    let found=false
    for(let j=6;j<6+12*n;j+=12){
      if(![0,3].includes(t.getUint16(j))||t.getUint16(j+6)!==6)continue
      const len=t.getUint16(j+8),p=strings+t.getUint16(j+10)
      if(p+len<=names.len&&len<=200&&new TextDecoder('utf-16be').decode(new Uint8Array(t.buffer,p,len))===name){found=true;break}
    }
    if(!found)continue
    if(!ttc)return blob
    const out=new Uint8Array(size),view=new DataView(out.buffer)
    out.set(new Uint8Array(dir.buffer,0,prefix))
    for(const {j,pos,len,offset} of tables){
      view.setUint32(j+8,offset)
      out.set(new Uint8Array(await blob.slice(pos,pos+len).arrayBuffer()),offset)
    }
    view.setUint32(head+8,0)
    let sum=0
    for(let j=0;j<size;j+=4)sum=(sum+view.getUint32(j))>>>0
    view.setUint32(head+8,0xb1b0afba-sum)
    return new Blob([out],{type:'font/ttf'})
  }
}
