// SPDX-License-Identifier: AGPL-3.0-only
// One deflate stream across all PNG bands. TIFF offsets are known in advance.
import {Zlib} from './vendor/fflate/browser.js'
import {density} from './encode.js'

const crcTable=Uint32Array.from({length:256},(_,c)=>{
  for(let i=0;i<8;i++)c=(c>>>1)^((c&1)?0xedb88320:0)
  return c
})
function chunk(tag,data=new Uint8Array()){
  const out=new Uint8Array(12+data.length),v=new DataView(out.buffer)
  v.setUint32(0,data.length);v.setUint32(4,tag);out.set(data,8)
  let crc=-1
  for(let i=4;i<out.length-4;i++)crc=crcTable[(crc^out[i])&255]^(crc>>>8)
  v.setUint32(out.length-4,~crc)
  return out
}
function pngHeader(w,h,dpi){
  const out=new Uint8Array(33),data=new Uint8Array(13),v=new DataView(data.buffer)
  out.set([137,80,78,71,13,10,26,10])
  v.setUint32(0,w);v.setUint32(4,h);data.set([8,6],8)
  out.set(chunk(0x49484452,data),8)
  return density(out,dpi,true)
}
function tiffHeader(w,h,dpi,n,rows){
  const count=Math.ceil(h/rows),size=w*n*rows,start=208+count*8
  const out=new Uint8Array(start),v=new DataView(out.buffer)
  const short=(at,x)=>v.setUint16(at,x,true),long=(at,x)=>v.setUint32(at,x,true)
  short(0,0x4949);short(2,42);long(4,8)
  const tags=[[256,4,w],[257,4,h],[258,3,184,n],[259,3,1],[262,3,2],
    [273,4,count===1?start:208,count],[277,3,n],[278,4,rows],
    [279,4,count===1?w*n*h:208+4*count,count],[282,5,192],[283,5,200],[296,3,2]]
  if(n===4)tags.push([338,3,2])
  short(8,tags.length)
  tags.forEach(([id,type,value,len=1],i)=>{
    const p=10+i*12
    short(p,id);short(p+2,type);long(p+4,len);long(p+8,value)
  })
  for(let i=0;i<n;i++)short(184+2*i,8)
  for(const i of [192,200]){long(i,dpi);long(i+4,1)}
  for(let i=0;i<count;i++){
    long(208+4*i,start+i*size)
    long(208+4*(count+i),Math.min(size,w*n*h-i*size))
  }
  return out
}
export async function strips(w,h,dpi,fmt,alpha,read,write,low){
  const rows=Math.max(1,Math.min(512,Math.floor((low?1048576:2097152)/(w*4))))
  const png=fmt==='png',n=alpha?4:3,queue=[]
  const zip=png&&new Zlib({level:3},part=>queue.push(chunk(0x49444154,part)))
  await write(png?pngHeader(w,h,dpi):tiffHeader(w,h,dpi,n,rows))
  for(let y=0;y<h;y+=rows){
    const lines=Math.min(h-y,rows),rgba=read(y,lines)
    if(png){
      const stride=4*w+1,raw=new Uint8Array(stride*lines)
      for(let j=0;j<lines;j++)raw.set(rgba.subarray(j*w*4,(j+1)*w*4),j*stride+1)
      zip.push(raw,y+lines===h)
      while(queue.length)await write(queue.shift())
    }else{
      if(n===3)for(let i=0,j=0;i<rgba.length;i+=4){
        rgba[j++]=rgba[i];rgba[j++]=rgba[i+1];rgba[j++]=rgba[i+2]
      }
      await write(new Uint8Array(rgba.buffer,rgba.byteOffset,w*n*lines))
    }
  }
  if(png)await write(chunk(0x49454e44))
  return {rows,bands:Math.ceil(h/rows)}
}
