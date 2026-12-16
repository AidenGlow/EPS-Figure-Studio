import {region} from './audit.js'
// SPDX-License-Identifier: AGPL-3.0-only
// Replay the standard GDI records in scientific plots, including EMF+ Dual's
// GDI stream. Other layouts continue through the general metafile decoder.
// Layouts: Microsoft [MS-EMF] sections 2.2.5 (EmrText), 2.3 (records).
const minimum=new Map([
  [1,88],[3,28],[4,28],[5,28],[13,16],[14,20],[17,12],[18,12],[19,12],[20,12],[21,12],[22,12],[24,12],[25,12],[27,16],[28,8],
  [29,24],[30,24],[33,8],[34,12],[35,32],[36,36],[37,12],[38,28],[39,24],[40,12],[42,24],[43,24],
  [54,16],[58,12],[59,8],[60,8],[61,8],[62,24],[64,24],[67,12],[70,12],[75,16],[76,100],[81,80],[82,104],[84,76],
  [85,28],[86,28],[87,28],[88,28],[89,28],[91,32],[94,32],[95,52],[98,12],[115,12]
])
const fail=()=>{throw Error('EMF 记录不完整或超出范围')}
function* records(v){
  if(v.byteLength<88||v.getUint32(0,true)!==1||v.getUint32(40,true)!==0x464d4520)fail()
  const end=v.getUint32(48,true)
  if(end>v.byteLength||end<88)fail()
  const limit=Math.min(2000000,Math.floor(end/8))
  let count=0
  for(let p=0;p<end;){
    if(p+8>end||++count>limit)fail()
    const type=v.getUint32(p,true),len=v.getUint32(p+4,true)
    if(len<(minimum.get(type)||8)||len%4||p+len>end)fail()
    yield [type,new DataView(v.buffer,v.byteOffset+p,len)]
    if(type===14)return
    p+=len
  }
  fail()
}
export function frame(v){
  // rclFrame is in 0.01 mm. rclBounds is only the ink rectangle, in device units.
  const i=p=>v.getInt32(p,true)
  const mmW=(i(32)-i(24))/100,mmH=(i(36)-i(28))/100
  if(!(mmW>0&&mmH>0&&i(72)>0&&i(76)>0&&i(80)>0&&i(84)>0))return null
  const sx=i(72)/i(80),sy=i(76)/i(84)
  return {x:i(24)*sx/100,y:i(28)*sy/100,width:mmW*sx,height:mmH*sy,mmW,mmH}
}
// GDI+ uses paired uniform scales to store subpixel coordinates in
// 16-bit points. Reject translations, rotations and mixed-axis scales.
function uniformScale(r){
  if(!r||r.getUint32(32,true)!==2)return 0
  const f=p=>r.getFloat32(p,true),k=f(8)
  return k>0&&Number.isFinite(k)&&k===f(20)&&f(12)===0&&f(16)===0&&f(24)===0&&f(28)===0?k:0
}

// Consume the same path grammar during preflight and drawing. Each
// MOVETO starts a new subpath, including holes in outlined text.
function readPath(iter,path){
  let started=false
  for(;;){
    const [type,r]=iter.next().value||[]
    if(type===60)return started
    if(!r)return false
    if(type===27){path?.moveTo(r.getInt32(8,true),r.getInt32(12,true));started=true;continue}
    if(type===85){bezier16(path,r);started=true;continue}
    if(!started)return false
    if(type===61){path?.closePath();continue}
    if(type===54){path?.lineTo(r.getInt32(8,true),r.getInt32(12,true));continue}
    if(type!==5&&type!==88&&type!==89)return false
    const count=r.getUint32(24,true),unit=type===5?4:2,step=type===89?1:3
    if(28+unit*2*count>r.byteLength||count%step)fail()
    if(!path)continue
    const at=j=>unit===2?r.getInt16(28+2*j,true):r.getInt32(28+4*j,true)
    for(let j=0;j<count*2;j+=step*2){
      if(step===1)path.lineTo(at(j),at(j+1))
      else path.bezierCurveTo(at(j),at(j+1),at(j+2),at(j+3),at(j+4),at(j+5))
    }
  }
}

function polygons16(path,type,r){
  const groups=type===91?r.getUint32(24,true):1
  const n=r.getUint32(type===91?28:24,true)
  let p=type===91?32+4*groups:28
  if(!groups||p+4*n>r.byteLength)fail()
  const end=p+4*n
  for(let group=0;group<groups;group++){
    const count=type===91?r.getUint32(32+group*4,true):n
    if(!count||p+4*count>end)fail()
    if(!path){p+=4*count;continue}
    path.moveTo(r.getInt16(p,true),r.getInt16(p+2,true))
    for(let j=1;j<count;j++)path.lineTo(r.getInt16(p+4*j,true),r.getInt16(p+4*j+2,true))
    path.closePath()
    p+=4*count
  }
  if(p!==end)fail()
}

// EMR_STRETCHDIBITS: uncompressed BI_RGB, including 16-bit RGB555.
// Some exporters use a one-bit SRCPAINT followed by SRCAND instead of alpha.
function dib(r){
  const u=p=>r.getUint32(p,true),i=p=>r.getInt32(p,true)
  const info=u(48),bits=u(56),size=u(60)
  if(info<80||u(52)<40||info+u(52)>bits||bits+size>r.byteLength)fail()
  const w=i(info+4),h=Math.abs(i(info+8)),depth=r.getUint16(info+14,true)
  if(u(info)!==40||r.getUint16(info+12,true)!==1||u(info+16)||u(64)||
    ![1,8,16,24,32].includes(depth)||w<=0||!h||w*h>48e6||u(32)||u(36)||i(40)!==w||i(44)!==h)return null
  const pitch=Math.ceil(w*depth/32)*4
  if(size<pitch*h||depth===1&&u(52)<48||depth===8&&u(52)<1064)fail()
  return {w,h,depth,bits,pitch,bottom:i(info+8)>0,rop:u(68),info}
}
function drawDib(iter,r,ctx){
  let d=dib(r),mask,maskRecord
  if(!d)return false
  if(d.rop===0xee0086&&d.depth===1){
    mask=d;maskRecord=r
    const next=iter.next().value
    if(next?.[0]!==81)return false
    r=next[1];d=dib(r)
    if(d?.rop!==0x8800c6||d.w!==mask.w||d.h!==mask.h||
      [24,28,72,76].some(p=>r.getInt32(p,true)!==maskRecord.getInt32(p,true)))return false
    if(maskRecord.getUint32(mask.info+40,true)!==0||maskRecord.getUint32(mask.info+44,true)!==0xffffff)return false
  }else if(d.rop!==0xcc0020)return false
  if(d.depth===1)return false
  if(!ctx)return true
  const {w,h,depth,bits,pitch,bottom}=d
  const canvas=new OffscreenCanvas(w,h),g=canvas.getContext('2d')
  const img=g.createImageData(w,h),data=img.data
  for(let y=0;y<h;y++){
    let p=bits+pitch*(bottom?h-1-y:y)
    const m=mask&&mask.bits+mask.pitch*(mask.bottom?h-1-y:y)
    for(let x=0,j=4*w*y;x<w;x++,j+=4,p+=depth/8){
      if(mask&&!(maskRecord.getUint8(m+(x>>3))&(128>>(x&7))))continue
      if(depth===8){
        const c=d.info+40+4*r.getUint8(p)
        data[j]=r.getUint8(c+2);data[j+1]=r.getUint8(c+1);data[j+2]=r.getUint8(c)
      }else if(depth===16){
        const c=r.getUint16(p,true)
        data[j]=(c>>10&31)*255/31;data[j+1]=(c>>5&31)*255/31;data[j+2]=(c&31)*255/31
      }else{
        data[j]=r.getUint8(p+2);data[j+1]=r.getUint8(p+1);data[j+2]=r.getUint8(p)
      }
      data[j+3]=255
    }
  }
  g.putImageData(img,0,0)
  ctx.drawImage(canvas,r.getInt32(24,true),r.getInt32(28,true),r.getInt32(72,true),r.getInt32(76,true))
  canvas.width=1
  return true
}
function bitmapTransform(r){
  const f=p=>r.getFloat32(p,true)
  if(!f(8)||!f(20)||f(12)!==0||f(16)!==0||![8,20,24,28].every(p=>Number.isFinite(f(p))))return null
  return [f(8),0,0,f(20),f(24),f(28)]
}

function bezier16(ctx,r){
  const n=r.getUint32(24,true),s=p=>r.getInt16(p,true)
  if(n<4||(n-1)%3||28+4*n>r.byteLength)fail()
  if(!ctx)return
  ctx.moveTo(s(28),s(30))
  for(let p=32;p<28+4*n;p+=12)ctx.bezierCurveTo(s(p),s(p+2),s(p+4),s(p+6),s(p+8),s(p+10))
}

// GDI+ Dual encodes a translucent shape as PATINVERT, a monochrome
// R2_MASKPEN path, then the same PATINVERT. Each black mask pixel keeps
// the brush colour and each white one keeps the destination. Use coverage
// so the pattern survives downsampling, tile boundaries and transparent PNG.
function maskedPath(iter,first,brushId,ctx,dc){
  function take(type){
    const item=iter.next().value
    if(item?.[0]!==type)return null
    return item[1]
  }
  const value=(r,p=8)=>r?.getUint32(p,true)
  const [op,mode]=iter.next().value||[],rect=op===24
  if(value(first,40)!==0x5a0049||(!rect&&(op!==20||value(mode)!==9))||value(rect?mode:take(24))!==0xffffff)return false
  const k=uniformScale(take(36)),brush=take(94)
  if(!(k>0&&k<=1)||!brush||value(brush,12)!==0)return false
  const info=value(brush,16),bits=value(brush,24)
  if(info<32||value(brush,20)<48||info+48>brush.byteLength||value(brush,28)<32||bits<info+48||bits+32>brush.byteLength)return false
  if(value(brush,info)!==40||value(brush,info+4)!==8||value(brush,info+8)!==8||
    value(brush,info+12)!==0x10001||value(brush,info+16)!==0)return false
  const zero=value(brush,info+40)&0xffffff,one=value(brush,info+44)&0xffffff
  if(!((zero===0&&one===0xffffff)||(zero===0xffffff&&one===0)))return false
  let coverage=0
  for(let row=0;row<8;row++){
    const byte=brush.getUint8(bits+row*4)
    for(let bit=0;bit<8;bit++)if(!((byte>>bit&1)?one:zero))coverage++
  }
  if(value(take(37))!==value(brush))return false
  const path=ctx?new Path2D():null
  let rule
  if(rect){
    if(value(take(37))!==0x80000008)return false
    const fill=take(76)
    if(value(fill,40)!==0xa000c9)return false
    path?.rect(...[24,28,32,36].map(p=>fill.getInt32(p,true)))
    if(!take(37))return false
  }else{
    rule=value(take(19))
    if(rule!==1&&rule!==2)return false
    const [op,pen]=iter.next().value||[]
    if(op===59){
      if(!readPath(iter,path)||!take(62))return false
    }else if(op===37&&value(pen)===0x80000008){
      const [t,shape]=iter.next().value||[]
      if(t!==86&&t!==91)return false
      polygons16(path,t,shape)
      if(!take(37))return false
    }else return false
    if(value(take(19))!==1)return false
  }
  const restore=take(37)
  if(!restore||value(restore)!==brushId||Math.abs(k*uniformScale(take(36))-1)>1e-6||value(take(24))!==0||!rect&&value(take(20))!==13)return false
  const last=take(76)
  for(let p=24;p<=40;p+=4)if(value(last,p)!==value(first,p))return false
  if(ctx){
    if(!dc.brush)fail()
    ctx.save()
    ctx.beginPath()
    ctx.rect(first.getInt32(24,true),first.getInt32(28,true),first.getInt32(32,true),first.getInt32(36,true))
    ctx.clip()
    ctx.scale(k,k)
    ctx.fillStyle=dc.brush
    ctx.globalAlpha*=coverage/64
    ctx.fill(path,rule===1?'evenodd':'nonzero')
    ctx.restore()
    dc.color='black';if(!rect)dc.rule='evenodd'
  }
  return true
}
export function canReplay(v){
  if(v.byteLength<88||!frame(v))return false
  let ink=false,lastSelection,k=1
  const iter=records(v),saved=[]
  let bitmapOnly=false
  for(const [type,r] of iter){
    if(!minimum.has(type))return false
    const u=p=>r.getUint32(p,true)
    if(type===17&&u(8)!==1||type===115&&u(8)!==0)return false
    if(type===33){if(saved.length>=512)fail();saved.push(bitmapOnly)}
    if(type===34){
      const n=r.getInt32(8,true),pos=n<0?saved.length+n:n-1
      if(pos<0||pos>=saved.length)fail()
      bitmapOnly=saved[pos];saved.length=pos
    }
    if(type===35||type===36&&!uniformScale(r)){
      if(k!==1||!bitmapTransform(r)||type===36&&u(32)!==4&&(u(32)!==2||bitmapOnly))return false
      bitmapOnly=true
      continue
    }
    if(bitmapOnly&&[3,4,29,30,42,43,54,59,84,85,86,87].includes(type))return false
    if(type===36){
      k*=uniformScale(r)
      if(!(k>=1/65536&&k<=65536))return false
      if(Math.abs(k-1)<1e-7)k=1
      continue
    }
    // Limit transformed spans to marker and line primitives. Text, clipping
    // and SaveDC/RestoreDC outside these spans retain page coordinates.
    if(k!==1&&![19,37,38,39,40,58,59,85,86,87,95].includes(type))return false
    if(type===81){
      if(!drawDib(iter,r))return false
      ink=true
      continue
    }
    if(type===59){
      if(!readPath(iter,null))return false
      const [op,opRecord]=iter.next().value||[]
      if(op===67&&opRecord.getUint32(8,true)===5)continue
      if(op!==62&&op!==64)return false
      ink=true
      continue
    }
    if(type===85){bezier16(null,r);ink=true;continue}
    if(type===37)lastSelection=u(8)
    if(type===76){
      if(u(40)===0xaa0029)continue // DST (no operation)
      if(!maskedPath(iter,r,lastSelection))return false
      ink=true
      continue
    }
    if([5,60,61,62,64,67,88,89,91,94].includes(type))return false // only within a verified path
    if(type===75&&(u(8)!==0||u(12)!==5)||type===98&&u(8)!==1)return false
    if(type===84&&(u(52)&~6))return false // glyph indices, RTL and vertical advances need a different mapper
    if(type===39&&u(12)>1||type===95&&u(36)>1||type===20&&u(8)!==13)return false
    if([3,4,42,43,54,84,86,87].includes(type))ink=true
  }
  return ink
}
const utf16=new TextDecoder('utf-16le')
const rgb=n=>'rgb('+(n&255)+','+(n>>8&255)+','+(n>>16&255)+')'
const stock=new Map(['white','#c0c0c0','#808080','#404040','black',null].map((brush,i)=>[i,{brush}]))
stock.set(6,{pen:{color:'white',width:1}})
stock.set(7,{pen:{color:'black',width:1}})
stock.set(8,{pen:null})
const defaultFont={face:'Arial',height:12,weight:400,angle:0}
for(const i of [10,11,12,13,14,16,17])stock.set(i,{font:defaultFont})

function textRun(ctx,r,dc,track,box){
  const u=p=>r.getUint32(p,true),i=p=>r.getInt32(p,true)
  const n=u(44),off=u(48),flags=u(52),dx=u(72)
  if(n>100000||off+2*n>r.byteLength||dx&&dx+4*n>r.byteLength)fail()
  const text=utf16.decode(new Uint8Array(r.buffer,r.byteOffset+off,2*n))
  const {font:f,align}=dc
  ctx.save()
  if(flags&2){
    ctx.fillStyle=dc.bg
    ctx.fillRect(i(56),i(60),i(64)-i(56),i(68)-i(60))
  }
  if(flags&4){
    ctx.beginPath();ctx.rect(i(56),i(60),i(64)-i(56),i(68)-i(60));ctx.clip()
  }
  ctx.translate(i(36),i(40));ctx.rotate(-f.angle*Math.PI/1800)
  ctx.font=(f.italic?'italic ':'')+f.weight+' '+f.height+'px "'+f.face+'", sans-serif'
  // Respect the spacing recorded by the GDI producer, even with substitute fonts.
  if('fontKerning' in ctx && dx)ctx.fontKerning='none'
  if('textRendering' in ctx)ctx.textRendering='geometricPrecision'
  ctx.textBaseline=(align&24)===24?'alphabetic':align&8?'bottom':'top'
  let length=0
  if(dx)for(let j=0;j<n;j++)length+=i(dx+j*4)
  else length=ctx.measureText(text).width
  let x=(align&6)===6?-length/2:align&2?-length:0
  const start=x
  if(track&&text.trim()){
    const size=f.height*track.h/box.height
    const top=(align&24)===24?-.8*f.height:align&8?-f.height:0
    const a=-f.angle*Math.PI/1800,c=Math.cos(a),s=Math.sin(a)
    const points=[[x,top],[x+length,top],[x,top+f.height],[x+length,top+f.height]]
    const xs=points.map(([p,q])=>(i(36)-box.x+p*c-q*s)*track.w/box.width)
    const ys=points.map(([p,q])=>(i(40)-box.y+p*s+q*c)*track.h/box.height)
    region(track,'letters',[Math.min(...xs),Math.min(...ys),Math.max(...xs),Math.max(...ys)],size)
  }
  if(dc.opaque&&!(flags&2)){
    const metrics=ctx.measureText(text)
    ctx.fillStyle=dc.bg
    ctx.fillRect(start,-metrics.fontBoundingBoxAscent,length,metrics.fontBoundingBoxAscent+metrics.fontBoundingBoxDescent)
  }
  ctx.fillStyle=dc.color
  if(!dx)ctx.fillText(text,x,0)
  else {
    let index=0
    for(const ch of text){
      ctx.fillText(ch,x,0)
      for(let j=0;j<ch.length;j++)x+=i(dx+4*index++)
    }
  }
  if(f.underline)ctx.fillRect(start,f.height*.1,length,Math.max(1,f.height/18))
  if(f.strike)ctx.fillRect(start,-f.height*.3,length,Math.max(1,f.height/18))
  ctx.restore()
  return !!text.trim()
}

function finish(ctx,dc,closed,path){
  // POLYLINE draws only a stroke, even if a non-null brush is selected.
  if(closed&&dc.brush){ctx.fillStyle=dc.brush;ctx.fill(dc.rule)}
  const p=dc.pen
  if(!p)return
  ctx.strokeStyle=p.color;ctx.lineWidth=p.width;ctx.miterLimit=dc.miter||10
  ctx.lineCap=['round','square','butt'][p.style>>8&3]||'round'
  ctx.lineJoin=['round','bevel','miter'][p.style>>12&3]||'round'
  const dashes=[[],[4,2],[1,2],[4,2,1,2],[4,2,1,2,1,2]][p.style&15]||[]
  ctx.setLineDash(p.dash||dashes.map(n=>n*p.width))
  if(path)ctx.stroke(path)
  else ctx.stroke()
}
export function openEmf(buffer){
  const v=new DataView(buffer),box=frame(v)
  if(!box)fail()
  const meta={vector:true,pages:1,w:box.mmW*72/25.4,h:box.mmH*72/25.4,colors:'RGB'}
  return {meta,drawEmf(ctx,w,h,area){
    const objects=new Map(),stack=[],fonts=new Set()
    let dc={...stock.get(7),brush:'white',font:defaultFont,rule:'evenodd',color:'black',bg:'white',opaque:true,align:0,x:0,y:0}
    ctx.save()
    ctx.scale(w/(area[2]*box.width),h/(area[3]*box.height))
    ctx.translate(-box.x-area[0]*box.width,-box.y-area[1]*box.height)
    const iter=records(v)
    // Keep a separate clip stack: RGN_COPY can clear an inherited clip
    // inside SaveDC, and RestoreDC must reinstate it.
    let clips=[],k=1
    ctx.save()
    function setClips(next,append=false){
      if(next===clips)return
      if(!append){ctx.restore();ctx.save()}
      clips=next
      for(const clip of append?[clips.at(-1)]:clips){
        if(clip.path){ctx.clip(clip.path,clip.rule);continue}
        const [exclude,x,y,a,b]=clip
        ctx.beginPath()
        if(exclude)ctx.rect(box.x,box.y,box.width,box.height)
        ctx.rect(x,y,a,b);ctx.clip('evenodd')
      }
    }
    for(const [type,r] of iter){
      const u=p=>r.getUint32(p,true),i=p=>r.getInt32(p,true),s=p=>r.getInt16(p,true)
      const key=r.byteLength>=12?u(8):0
      switch(type){
        case 18:dc.opaque=key===2;break
        case 19:dc.rule=key===2?'nonzero':'evenodd';break
        case 22:dc.align=key;break
        case 24:dc.color=rgb(key);break
        case 25:dc.bg=rgb(key);break
        case 27:dc.x=i(8);dc.y=i(12);break
        case 75:setClips([]);break
        case 76:
          if(u(40)!==0xaa0029&&!maskedPath(iter,r,dc.brushId,ctx,dc))fail()
          break
        case 29:case 30:
          if(clips.length>=512)fail()
          setClips([...clips,[type===29,i(8),i(12),i(16)-i(8),i(20)-i(12)]],true)
          break
        case 33:
          if(stack.length>=512)fail()
          stack.push({dc:{...dc},clips});break
        case 34:{
          const at=i(8)<0?stack.length+i(8):i(8)-1
          if(at<0||at>=stack.length)fail()
          dc=stack[at].dc;setClips(stack[at].clips);stack.length=at
          break
        }
        case 35:dc.bitmap=bitmapTransform(r);break
        case 36:
          if(!uniformScale(r)){dc.bitmap=bitmapTransform(r);break}
          k*=uniformScale(r)
          if(Math.abs(k-1)<1e-7)k=1
          break
        case 58:dc.miter=key;break
        case 81:
          ctx.save()
          if(dc.bitmap)ctx.transform(...dc.bitmap)
          if(!drawDib(iter,r,ctx))fail()
          ctx.restore()
          break
        case 59:{
          const path=new Path2D()
          if(!readPath(iter,path))fail()
          const [op]=iter.next().value||[]
          if(op===67){setClips([{path,rule:dc.rule}]);break}
          if(k!==1){ctx.save();ctx.scale(k,k)}
          if(op===64)finish(ctx,dc,false,path)
          else if(op===62&&dc.brush){ctx.fillStyle=dc.brush;ctx.fill(path,dc.rule)}
          if(k!==1)ctx.restore()
          break
        }
        case 85:
          if(k!==1){ctx.save();ctx.scale(k,k)}
          ctx.beginPath();bezier16(ctx,r);finish(ctx,dc,false)
          if(k!==1)ctx.restore()
          break
        case 37:{
          const obj=key>>>31?stock.get(key&0x7fffffff):objects.get(key)
          if(obj)Object.assign(dc,obj)
          if(obj&&'brush' in obj)dc.brushId=key
          break
        }
        case 38:case 95:{
          const extended=type===95,style=u(extended?28:12),width=Math.max(1,Math.abs(i(extended?32:16)))
          const color=rgb(u(extended?40:24))
          const pen={style,color,width}
          if(extended&&u(48)){
            if(u(48)>1024||52+4*u(48)>r.byteLength)fail()
            pen.dash=Array.from({length:u(48)},(_,j)=>u(52+4*j))
          }
          objects.set(key,{pen:(style&15)===5||extended&&u(36)===1?null:pen})
          break
        }
        case 39:objects.set(key,{brush:u(12)===1?null:rgb(u(16))});break
        case 40:objects.delete(key);break
        case 82:{
          const face=utf16.decode(new Uint8Array(r.buffer,r.byteOffset+40,64)).split('\0')[0].replace(/["\\\r\n]/g,'')||'Arial'
          objects.set(key,{font:{face,height:Math.max(1,Math.min(16384,Math.abs(i(12)))),angle:i(20),
            weight:Math.max(1,Math.min(1000,i(28)||400)),italic:r.getUint8(32),underline:r.getUint8(33),strike:r.getUint8(34)}})
          break
        }
        case 84:
          if(!textRun(ctx,r,dc,meta.track,box))break // spacing runs are not visible font samples
          if(fonts.size<12)fonts.add(dc.font.face)
          meta.small=Math.min(meta.small??Infinity,dc.font.height*meta.h/box.height)
          break
        case 3:case 4:case 86:case 87:{
          const closed=type===3||type===86,unit=type>=86?2:4,coord=unit===2?s:i
          const count=u(24)
          if(count*unit*2+28>r.byteLength)fail()
          if(!count)break
          if(k!==1){ctx.save();ctx.scale(k,k)}
          ctx.beginPath();ctx.moveTo(coord(28),coord(28+unit))
          for(let j=1;j<count;j++){
            const p=28+2*unit*j
            ctx.lineTo(coord(p),coord(p+unit))
          }
          if(closed)ctx.closePath()
          finish(ctx,dc,closed)
          if(k!==1)ctx.restore()
          break
        }
        case 42:case 43:{
          ctx.beginPath()
          const x=i(8),y=i(12),a=i(16)-x,b=i(20)-y
          if(type===42)ctx.ellipse(x+a/2,y+b/2,Math.abs(a)/2,Math.abs(b)/2,0,0,Math.PI*2)
          else ctx.rect(x,y,a,b)
          finish(ctx,dc,true);break
        }
        case 54:
          ctx.beginPath();ctx.moveTo(dc.x,dc.y);dc.x=i(8);dc.y=i(12);ctx.lineTo(dc.x,dc.y);finish(ctx,dc,false);break
      }
    }
    if(stack.length)fail()
    ctx.restore();ctx.restore()
    meta.fonts=[...fonts].join('、')
  }}
}
