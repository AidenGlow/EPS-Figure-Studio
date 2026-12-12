import {region} from './audit.js'
// SPDX-License-Identifier: AGPL-3.0-only
// Replay the standard GDI records in scientific plots, including EMF+ Dual's
// GDI stream. Other layouts continue through the general metafile decoder.
// Layouts: Microsoft [MS-EMF] sections 2.2.5 (EmrText), 2.3 (records).
const minimum=new Map([
  [1,88],[3,28],[4,28],[14,20],[18,12],[19,12],[20,12],[22,12],[24,12],[25,12],[27,16],
  [29,24],[30,24],[33,8],[34,12],[37,12],[38,28],[39,24],[40,12],[42,24],[43,24],
  [54,16],[70,12],[82,104],[84,76],[86,28],[87,28],[95,52]
])
const fail=()=>{throw Error('EMF 记录不完整或超出范围')}
function* records(v){
  if(v.byteLength<88||v.getUint32(0,true)!==1||v.getUint32(40,true)!==0x464d4520)fail()
  const end=v.getUint32(48,true)
  if(end>v.byteLength||end<88)fail()
  let count=0
  for(let p=0;p<end;){
    if(p+8>end||++count>300000)fail()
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
export function canReplay(v){
  if(v.byteLength<88||!frame(v))return false
  let ink=false
  for(const [type,r] of records(v)){
    if(!minimum.has(type))return false
    const u=p=>r.getUint32(p,true)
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
}

function finish(ctx,dc,closed){
  // POLYLINE draws only a stroke, even if a non-null brush is selected.
  if(closed&&dc.brush){ctx.fillStyle=dc.brush;ctx.fill(dc.rule)}
  const p=dc.pen
  if(!p)return
  ctx.strokeStyle=p.color;ctx.lineWidth=p.width
  ctx.lineCap=['round','square','butt'][p.style>>8&3]||'round'
  ctx.lineJoin=['round','bevel','miter'][p.style>>12&3]||'round'
  const dashes=[[],[4,2],[1,2],[4,2,1,2],[4,2,1,2,1,2]][p.style&15]||[]
  ctx.setLineDash(p.dash||dashes.map(n=>n*p.width))
  ctx.stroke()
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
    for(const [type,r] of records(v)){
      const u=p=>r.getUint32(p,true),i=p=>r.getInt32(p,true),s=p=>r.getInt16(p,true)
      const key=r.byteLength>=12?u(8):0
      switch(type){
        case 18:dc.opaque=key===2;break
        case 19:dc.rule=key===2?'nonzero':'evenodd';break
        case 22:dc.align=key;break
        case 24:dc.color=rgb(key);break
        case 25:dc.bg=rgb(key);break
        case 27:dc.x=i(8);dc.y=i(12);break
        case 29:case 30:{
          ctx.beginPath()
          if(type===29)ctx.rect(box.x,box.y,box.width,box.height)
          ctx.rect(i(8),i(12),i(16)-i(8),i(20)-i(12));ctx.clip('evenodd')
          break
        }
        case 33:
          if(stack.length>=512)fail()
          stack.push({...dc});ctx.save();break
        case 34:{
          const at=i(8)<0?stack.length+i(8):i(8)-1
          if(at<0||at>=stack.length)fail()
          while(stack.length>at){dc=stack.pop();ctx.restore()}
          break
        }
        case 37:{
          const obj=key>>>31?stock.get(key&0x7fffffff):objects.get(key)
          if(obj)Object.assign(dc,obj)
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
          textRun(ctx,r,dc,meta.track,box)
          if(fonts.size<12)fonts.add(dc.font.face)
          meta.small=Math.min(meta.small??Infinity,dc.font.height*meta.h/box.height)
          break
        case 3:case 4:case 86:case 87:{
          const closed=type===3||type===86,unit=type>=86?2:4,coord=unit===2?s:i
          const count=u(24)
          if(count*unit*2+28>r.byteLength)fail()
          if(!count)break
          ctx.beginPath();ctx.moveTo(coord(28),coord(28+unit))
          for(let j=1;j<count;j++){
            const p=28+2*unit*j
            ctx.lineTo(coord(p),coord(p+unit))
          }
          if(closed)ctx.closePath()
          finish(ctx,dc,closed);break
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
    ctx.restore()
    meta.fonts=[...fonts].join('、')
  }}
}
