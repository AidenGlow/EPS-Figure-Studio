// SPDX-License-Identifier: AGPL-3.0-only
// Run with Playwright and Microsoft Edge. Only synthetic fixtures are used.
const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const fs=require('node:fs/promises')
const zlib=require('node:zlib')
const path=require('node:path')
const root=path.resolve(__dirname,'../docs/app')
const url=new URL(process.argv[2]||'http://127.0.0.1:8000/app/')
const size=256

function chunk(type,data){
  const buf=Buffer.alloc(12+data.length)
  buf.writeUInt32BE(data.length);buf.write(type,4);data.copy(buf,8)
  buf.writeUInt32BE(zlib.crc32(buf.subarray(4,-4)),buf.length-4)
  return buf
}
// Small uncompressed grayscale TIFFs with explicit orientation or IEEE float samples.
function grayTiff(samples,w,h,orientation=1,float=false){
  const n=float?4:1
  const tags=[[256,w],[257,h],[258,8*n],[259,1],[262,1],[273,0],[274,orientation],[277,1],[278,h],[279,w*h*n],[339,float?3:1]]
  const start=14+12*tags.length,out=Buffer.alloc(start+w*h*n)
  out.write('II');out.writeUInt16LE(42,2);out.writeUInt32LE(8,4);out.writeUInt16LE(tags.length,8)
  tags.forEach(([id,value],i)=>{
    const p=10+i*12
    out.writeUInt16LE(id,p);out.writeUInt16LE(id===273?4:3,p+2);out.writeUInt32LE(1,p+4)
    out.writeUInt32LE(id===273?start:value,p+8)
  })
  samples.forEach((v,i)=>float?out.writeFloatLE(v,start+i*4):out.writeUInt8(v,start+i))
  return out
}
function ramp(){
  const header=Buffer.alloc(13)
  header.writeUInt32BE(size);header.writeUInt32BE(size,4);header[8]=16
  const raw=Buffer.alloc((1+2*size)*size)
  for(let i=0;i<65536;i++)raw.writeUInt16BE(i,2*i+1+(i>>8))
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),chunk('IDAT',zlib.deflateSync(raw)),chunk('IEND',Buffer.alloc(0))])
}
// Synthetic EMF, independent of research files: offset page, open curve,
// filled triangle, two baselines and a non-screen reference DPI.
function plot(){
  const records=[]
  function rec(type,size){
    const buf=Buffer.alloc(size)
    buf.writeUInt32LE(type);buf.writeUInt32LE(size,4)
    records.push(buf)
    return buf
  }
  const header=rec(1,88)
  ;[109,59,290,139,2540,1270,7620,3810,0x464d4520,65536].forEach((n,i)=>header.writeUInt32LE(n,8+4*i))
  header.writeUInt16LE(5,56)
  ;[1000,1000,254,254].forEach((n,i)=>header.writeUInt32LE(n,72+4*i))
  const select=id=>rec(37,12).writeUInt32LE(id,8)
  select(0x80000004)
  for(const [kind,left] of [[87,110],[86,260]]){
    const shape=rec(kind,40),width=kind===87?80:30
    ;[left,60,left+width,100,3].forEach((n,i)=>shape.writeUInt32LE(n,8+4*i))
    ;[left,100,left+width/2,60,left+width,100].forEach((n,i)=>shape.writeInt16LE(n,28+2*i))
  }
  // EMF+ dual transparency: XOR, scaled dithered path, XOR. Clip reset
  // inside SaveDC must allow this path and restore the outer clip afterwards.
  const words=(type,size,...data)=>{
    const r=rec(type,size)
    data.forEach((n,i)=>r.writeUInt32LE(n,8+i*4))
    return r
  }
  const invert=()=>words(76,100,195,60,219,74,195,60,25,15,0x5a0049)
  const scale=k=>{
    const r=rec(36,36)
    r.writeFloatLE(k,8);r.writeFloatLE(k,20);r.writeUInt32LE(2,32)
  }
  rec(33,8);words(30,24,100,50,110,60);rec(33,8)
  words(98,12,1);words(75,16,0,5);select(0x80000004)
  invert();words(20,12,9);words(24,12,0xffffff);scale(.5)
  const brush=words(94,116,4,0,36,48,84,32,0,40,8,8,0x10001,0,32,0,0,0,0,0,0xffffff)
  for(let i=84;i<116;i+=4)brush[i]=0x55
  select(4);words(19,12,2);rec(59,8);words(27,16,390,120)
  const curve=words(88,40,0,0,0,0,3)
  ;[390,135,440,135,440,120].forEach((n,i)=>curve.writeInt16LE(n,28+2*i))
  words(54,16,440,150)
  const line=words(89,32,0,0,0,0,1)
  line.writeInt16LE(390,28);line.writeInt16LE(150,30)
  rec(61,8);rec(60,8);rec(62,24)
  words(19,12,1);select(0x80000004);scale(2);words(24,12,0);words(20,12,13)
  invert();words(34,12,0xffffffff)
  words(43,24,195,60,220,75);words(34,12,0xffffffff)
  words(76,100,195,60,219,74,195,60,25,15,0xaa0029)
  // The same cubic marker has separate fill and outline records. Coordinates
  // and stroke width use subpixel units until the inverse transform.
  const marker=x=>{
    const r=words(85,80,0,0,0,0,13)
    const xy=[6,0, 6,3, 3,6, 0,6, -3,6, -6,3, -6,0, -6,-3, -3,-6, 0,-6, 3,-6, 6,-3, 6,0]
    xy.forEach((n,i)=>r.writeInt16LE(8*(n+(i%2?90:x)),28+i*2))
  }
  rec(33,8);words(58,12,10);scale(.125)
  select(0x80000004);rec(59,8);marker(204);rec(60,8);rec(62,24)
  words(38,28,1,0,16,0,0);select(1);marker(224)
  scale(8);words(34,12,0xffffffff);words(40,12,1)
  // A clipped, transformed DIB and an independent SRCPAINT/SRCAND pair.
  // The fixture is deliberately tiny so that a vertical flip or a lost mask
  // changes the tested pixels even in the thumbnail.
  rec(33,8)
  rec(59,8);words(27,16,258,110)
  words(5,52,0,0,0,0,3,263,110,270,110,275,110)
  words(54,16,275,130);words(54,16,258,130);rec(61,8);rec(60,8);words(67,12,5)
  const xf=rec(36,36)
  xf.writeFloatLE(1,8);xf.writeFloatLE(1,20);xf.writeFloatLE(258,24);xf.writeFloatLE(110,28);xf.writeUInt32LE(2,32)
  function bitmap(x,y,w,h,depth,rop,colors=[]){
    const offset=120+4*colors.length
    return words(81,offset+8,0,0,0,0,x,y,0,0,2,2,80,offset-80,offset,8,0,rop,w,h,
      40,2,2,depth*65536+1,0,8,0,0,colors.length,0,...colors)
  }
  const pal=Array(256).fill(0);pal[1]=0xff0000;pal[2]=0x0000ff
  const indexed=bitmap(0,0,32,20,8,0xcc0020,pal)
  indexed.writeUInt16LE(0x0202,1144);indexed.writeUInt16LE(0x0101,1148)
  words(34,12,0xffffffff)
  const mask=bitmap(200,105,20,10,1,0xee0086,[0,0xffffff])
  mask[128]=mask[132]=0x80
  const pixels=bitmap(200,105,20,10,16,0x8800c6)
  pixels.writeUInt32LE(0x7fff03e0,120);pixels.writeUInt32LE(0x7fff03e0,124)
  rec(22,12).writeUInt32LE(24,8)
  for(const [handle,angle,x] of [[1,0,110],[2,900,242],[3,0,180]]){
    const font=rec(82,332)
    font.writeUInt32LE(handle,8);font.writeInt32LE(handle===3?-2:-14,12)
    font.writeInt32LE(angle,20);font.writeInt32LE(angle,24)
    font.writeInt32LE(400,28);font.write('Arial',40,'utf16le')
    select(handle)
    const text=rec(84,100)
    text.writeInt32LE(x,36);text.writeInt32LE(135,40)
    text.writeUInt32LE(4,44);text.writeUInt32LE(76,48);text.writeUInt32LE(84,72)
    text.write(handle===3?'    ':'TEST',76,'utf16le')
    for(let i=0;i<4;i++)text.writeUInt32LE(11,84+4*i)
  }
  rec(14,20).writeUInt32LE(20,16)
  header.writeUInt32LE(records.reduce((sum,r)=>sum+r.length,0),48)
  header.writeUInt32LE(records.length,52)
  return Buffer.concat(records)
}
async function run(){
  const browser=await chromium.launch({channel:'msedge',headless:true})
  try{
    const ctx=await browser.newContext({viewport:{width:1440,height:920},acceptDownloads:true})
    const errors=[],requests=[]
    ctx.on('request',r=>{if(/^https?:/.test(r.url()))requests.push([r.method(),r.url(),r.postData()])})
    const page=async()=>{
      const p=await ctx.newPage()
      p.on('pageerror',e=>errors.push(e.message))
      await p.goto(url.href,{timeout:60000})
      return p
    }
    let p=await page()
    await p.waitForFunction(()=>!!navigator.serviceWorker.controller,null,{timeout:120000})
    const assets=await p.evaluate(async()=>{
      const keys=await caches.keys()
      const cache=await caches.open(keys.find(k=>k.startsWith('figure-viewer:')))
      return (await cache.keys()).map(r=>r.url)
    })
    const files=JSON.parse((await fs.readFile(path.join(root,'offline-assets.js'),'utf8')).split('FILES=')[1])
    assert.deepEqual(assets.sort(),files.map(f=>new URL(f,url).href).sort())
    const client=await ctx.newCDPSession(p)
    const manifest=await client.send('Page.getAppManifest')
    assert(!manifest.errors.some(e=>e.critical),JSON.stringify(manifest.errors))
    console.log('manifest',manifest.url, 'cached',assets.length)
    await ctx.setOffline(true)
    await p.close()
    p=await page()
    const click=id=>p.click('#'+id)
    async function ready(){
      await p.waitForFunction(()=>document.getElementById('stop').hidden)
      assert(await p.locator('#paper').isVisible(),await p.locator('#status').innerText())
    }
    async function save(format,button='save'){
      await p.selectOption('#format',format)
      const [dl]=await Promise.all([p.waitForEvent('download',{timeout:30000}),click(button)])
      await ready()
      return fs.readFile(await dl.path())
    }
    await click('sample');await ready()
    const info=await p.locator('#info').innerText()
    assert.match(info,/Helvetica/);assert.match(info,/0\.65/)
    assert.match(await p.innerText('#auditResult'),/3\.39 pt/)
    await click('risk')
    assert.equal(await p.getAttribute('#risk','aria-pressed'),'true')
    const zoom=await p.innerText('#scale')
    await click('locate')
    assert.notEqual(await p.innerText('#scale'),zoom)
    await p.click('[data-column="180"]')
    assert.match(await p.innerText('#auditResult'),/7\.18 pt/)
    await p.click('#preflight summary')
    await p.fill('#minPt','20')
    assert.match(await p.innerText('#auditResult'),/(红框|Red) [1-9]/)
    await p.fill('#minPt','7')
    await p.click('#preflight summary')
    await click('risk')
    await click('fit')
    const csv=await save('png','auditCsv')
    assert.equal(csv.subarray(0,3).toString('hex'),'efbbbf')
    assert.match(csv.toString(),/"180","7","0.3","300","7\.17[0-9]","object"/)
    console.log('PASS offline width simulation, highlight, focus, thresholds and CSV')
    const png=await save('png')
    assert.equal(png.readUInt32BE(16),2667)
    assert.equal(png.readUInt32BE(20),1750)
    const epsi=await save('epsi')
    assert(epsi.includes('%%BeginPreview:')&&epsi.includes('%%EndPreview'))
    assert((await save('epsf')).toString('ascii',0,24).includes('EPSF'))
    await p.setInputFiles('#files',{name:'test.epsi',mimeType:'application/postscript',buffer:epsi})
    await ready()
    await p.click('#tabs>div:first-child button:first-child')
    await ready()
    await p.click('[data-mm="85"]')
    const tif=await save('tiff','submit')
    assert.equal(tif.readUInt32LE(18),1004)
    await p.click('[data-mm=""]')
    await click('clear')
    // 360 pt wide at 300 DPI. Two different labels and an antialiased rule.
    const reference=await p.evaluate(()=>{
      const c=document.createElement('canvas')
      c.width=1500;c.height=600
      const g=c.getContext('2d')
      g.fillStyle='white';g.fillRect(0,0,c.width,c.height)
      g.scale(300/72,300/72)
      g.fillStyle='black';g.font='14px Arial';g.fillText('Title',30,30)
      g.font='8.5px "Times New Roman"';g.fillText('Stress (MPa)',35,70)
      g.lineWidth=.45;g.beginPath();g.moveTo(35,96.4);g.lineTo(305,96.4);g.stroke()
      return c.toDataURL().split(',')[1]
    })
    await p.setInputFiles('#files',{name:'known.png',mimeType:'image/png',buffer:Buffer.from(reference,'base64')})
    await ready();await p.fill('#column','127')
    const values=(await save('png','auditCsv')).toString().trim().split('\n')[1].split('","')
    assert.ok(Math.abs(Number(values[6])-8.5)<=.5,values.join(' '))
    assert.ok(Math.abs(Number(values[8])-.45)<=.05,values.join(' '))
    console.log('PASS mixed-case minimum and thin raster rule at 300 DPI')
    await click('clear')
    await p.setInputFiles('#files',{name:'plot.emf',mimeType:'image/emf',buffer:plot()})
    await ready()
    const plotInfo=await p.locator('#info').innerText()
    assert.match(plotInfo,/50\.80 × 25\.40 mm/)
    const checks=await p.evaluate(()=>{
      const c=document.getElementById('image'),ctx=c.getContext('2d')
      function ink(x,y,w,h){
        const pixels=ctx.getImageData(x,y,w,h).data
        let dark=0
        for(let i=0;i<pixels.length;i+=4)if(pixels[i]<150)dark++
        return dark
      }
      return [c.width,c.height,ink(72,59,6,6),ink(259,49,5,5),ink(10,105,85,33),ink(186,58,35,76)]
    })
    assert.deepEqual(checks.slice(0,4),[300,150,0,25])
    assert(checks[4]>40&&checks[5]>40,'missing horizontal or rotated labels')
    const transparent=await save('tiff')
    const tag=id=>{
      for(let p=10;p<10+12*transparent.readUInt16LE(8);p+=12)
        if(transparent.readUInt16LE(p)===id)return transparent.readUInt32LE(p+8)
    }
    assert.deepEqual([tag(256),tag(257),tag(277),tag(338)],[600,300,4,2])
    assert.equal(zlib.inflateSync(transparent.subarray(tag(273),tag(273)+tag(279)))[3],0)
    await click('clear')
    console.log('PASS EMF frame, stroke, fill, scaled mask, cubic markers, clipped and masked DIBs, labels, whitespace, transparent TIFF')
    async function grayCheck(buffer,expected,width){
      await p.setInputFiles('#files',{name:'gray.tif',mimeType:'image/tiff',buffer})
      await ready()
      const actual=await p.evaluate(()=>{
        const img=document.getElementById('image')
        const pixels=img.getContext('2d').getImageData(0,0,img.width,img.height).data
        return [img.width,...Array.from(pixels).filter((_,i)=>i%4===0)]
      })
      assert.deepEqual(actual,[width,...expected])
      await click('clear')
    }
    await grayCheck(grayTiff([0,.25,.5,.75,1],5,1,1,true),[0,64,128,191,255],5)
    await grayCheck(grayTiff([-2,0,2,NaN],4,1,1,true),[0,128,255,0],4)
    const transforms=['123456','321654','654321','456123','142536','415263','635241','362514']
    for(let i=0;i<8;i++)
      await grayCheck(grayTiff([1,2,3,4,5,6],3,2,i+1),Array.from(transforms[i],Number),i<4?3:2)
    console.log('PASS floating grayscale, TIFF orientations 1–8')
    const input=ramp()
    await p.setInputFiles('#files',{name:'private-gray.png',mimeType:'image/png',buffer:input})
    await ready()
    const gray=await save('tiff')
    const offset=gray.readUInt32LE(18+12*5),raw=zlib.inflateSync(gray.subarray(offset))
    for(let i=0;i<65536;i++)assert.equal(raw.readUInt16LE(i*2),i)
    await p.setInputFiles('#files',{name:'private-roundtrip.tif',mimeType:'image/tiff',buffer:gray})
    await ready()
    const out=await save('png')
    assert.equal(out[24],16)
    const pos=out.indexOf('IDAT')
    const pixels=zlib.inflateSync(out.subarray(pos+4,pos+4+out.readUInt32BE(pos-4)))
    for(let i=0;i<65536;i++)assert.equal(pixels.readUInt16BE(2*i+1+(i>>8)),i)
    const zip=await save('png','batch')
    assert.equal(zip.toString('ascii',0,2),'PK')
    await p.locator('#list .file-close').first().click()
    await ready()
    assert.equal(await p.locator('#count').innerText(),'1')
    assert.equal(await p.locator('#name').textContent(),'private-roundtrip.tif')
    assert.equal(await p.locator('#tabs>div').count(),1)
    await p.locator('#list .file-close').click()
    assert(await p.locator('#start').isVisible())
    assert.equal(await p.locator('#list').evaluate(el=>el.childElementCount),0)
    // Force the separate large EPS interpreter while the network is disabled.
    await p.evaluate(()=>{
      const block=new Blob([('%'+'x'.repeat(1022)+'\n').repeat(1024)])
      const file=new File(['%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 200 90\n%%EndComments\n',
        ...Array(16).fill(block),'/MissingEquationFontXYZ findfont 20 scalefont setfont 10 40 moveto (test) show showpage\n%%EOF\n'],'private-big.eps')
      const input=document.querySelector('#files'),transfer=new DataTransfer()
      transfer.items.add(file);input.files=transfer.files
      input.dispatchEvent(new Event('change'))
    })
    await ready()
    assert.match(await p.innerText('#info'),/MissingEquationFontXYZ → Courier/)
    await p.selectOption('#resolution','96')
    await ready()
    assert.match(await p.innerText('#info'),/MissingEquationFontXYZ → Courier/)
    await p.locator('#list .file-close').click()
    console.log('PASS offline large EPS, font fallback after zoom')
    await p.waitForTimeout(300)
    assert.equal(p.workers().length,0)
    const parts=Object.values((await p.evaluate(async()=>{await import('./offline-assets.js');return globalThis.figurePacks.packs}))).flatMap(pack=>pack.parts)
    const allowed=new Set(assets.concat(parts.map(id=>new URL('engine-parts/'+id+'.bin',url).href),['','sw.js','offline-assets.js'].map(p=>new URL(p,url).href)))
    assert.deepEqual(requests.filter(([method,path,body])=>method!=='GET'||body||!allowed.has(path)),[])
    assert.deepEqual(errors,[])
    assert(!(await p.evaluate(()=>JSON.stringify(localStorage))).includes('private-'))
    console.log('PASS offline EPS, 85 mm, 65536 levels PNG/TIFF, ZIP, close individual files, worker cleanup, HTTP allowlist')
  }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})
