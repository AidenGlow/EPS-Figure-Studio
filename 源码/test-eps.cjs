// SPDX-License-Identifier: AGPL-3.0-only
// node 源码/test-eps.cjs [optional local EPS file or sample directory]   (Playwright + Edge)
const fs=require('node:fs'),path=require('node:path'),http=require('node:http')
const assert=require('node:assert/strict')
const root=path.resolve(__dirname,'../docs/app')
const box='%%BoundingBox: -20 10 81 61\n%%HiResBoundingBox: -19.75 10.5 80.25 60.5'
function eps(head,tail='',extra=''){
  return Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n'+head+'\n%%EndComments\n'+extra+
    '1 0 0 setrgbcolor -19.75 10.5 100 50 rectfill\n0 0 1 setrgbcolor -19.75 10.5 10 10 rectfill\nshowpage\n%%Trailer\n'+tail+'\n%%EOF\n')
}
function wrap(ps,invalid=false){
  const header=Buffer.alloc(30)
  header.writeUInt32LE(0xc6d3d0c5)
  header.writeUInt32LE(header.length,4)
  header.writeUInt32LE(ps.length+(invalid?500:0),8)
  header.writeUInt16LE(65535,28)
  return Buffer.concat([header,ps,Buffer.from('\n%%BoundingBox: 0 0 900 800\n')])
}
const trailer=eps('%%BoundingBox: (atend)\n%%HiResBoundingBox: (atend)',box)
const frame=Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: -30 -20 170 80\n%%EndComments\n'+
  '1 0 0 setrgbcolor 0 0 80 40 rectfill\nshowpage\n%%EOF\n')
function drawing(body){
  return Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 240 90\n%%EndComments\n'+body+'\nshowpage\n%%EOF\n')
}
// Minimal Type 3 delta glyph. The PDF drawing device cannot re-emit this font.
const type3=drawing('10 dict begin /FontType 3 def /FontMatrix [.001 0 0 .001 0 0] def\n'+
  '/FontBBox [0 0 900 900] def /Encoding StandardEncoding def\n'+
  '/BuildChar {pop pop 1000 0 0 0 900 900 setcachedevice 0 0 moveto 450 900 lineto 900 0 lineto closepath fill} bind def\n'+
  'currentdict end /TestDelta exch definefont 52 scalefont setfont 90 20 moveto (D) show')
const scaledType3=Buffer.from(type3.toString('ascii')
  .replace('%%BoundingBox:', '%%Creator: Matplotlib (test fixture)\n%%BoundingBox:')
  .replace('/FontType 3 def /FontMatrix [.001 0 0 .001 0 0]', '/FontMatrix [0.00048828125 0 0 0.00048828125 0 0]')
  .replace('/Encoding StandardEncoding', '/FontType 3 def /Encoding StandardEncoding')
  .replace('52 scalefont', '16 scalefont'))
const cases=[
  ['scaled-type3.eps',scaledType3,[240,90]],
  ['type3.eps',type3,[240,90]],
  ['missing.eps',drawing('/MissingEquationFontXYZ findfont 20 scalefont setfont 8 32 moveto (x) show'),[240,90]],
  ['symbol.eps',drawing('/Symbol findfont 28 scalefont setfont 8 32 moveto (ax+b=p DWS) show'),[240,90]],
  ['curves.eps',drawing('gsave 20 20 200 50 rectclip .4 setlinewidth [3 1] 0 setdash 0 0 1 setrgbcolor\n'+
    '0 1 29999 { 30000 div 240 mul 0 moveto 1 10 3 65 5 90 rcurveto stroke } for grestore\n'+
    '1 0 0 setrgbcolor 90 30 60 30 rectfill'),[240,90]],
  ['frame.eps',frame,[200,100]],
  ['fraction.eps',eps('%%BoundingBox: 0 0 101 51\n%%HiResBoundingBox: 0 0 100.5 50.5'),[100.5,50.5]],
  ['placeholder.eps',eps('%%BoundingBox: 0 0 0 0',box)],
  ['long-header.eps',eps('%%Title: '+ 'x'.repeat(6000)+'\n'+box)],
  ['mid-trailer.eps',eps('%%BoundingBox: (atend)',box,'%'+ 'x'.repeat(6000)+'\n')],
  ['preview.epsi',eps(box,'','%%BeginPreview: 8 1 1 1\n% FF\n%%EndPreview\n%'+ 'x'.repeat(6000)+'\n')],
  ['offset.eps',eps(box)],
  ['trailer.eps',trailer],
  ['wrapped.epsf',wrap(trailer)],
  ['prefix.eps',Buffer.concat([Buffer.from([239,187,191,4,13,10]),eps(box)])],
  ['classic.epsi',Buffer.from(eps(box,'','%%BeginPreview: 1 1 1 1\n% 80\n%%EndPreview\n').toString().replaceAll('\n','\r'))],
  ['nested.eps',eps(box,'','%%BeginDocument: child.eps\n%%BoundingBox: 0 0 12 9\n%%EndDocument\n')],
  ['late.eps',eps('%%BoundingBox: (atend)',box,'%'+ 'x'.repeat(150000)+'\n')],
  ['no-marker.eps',Buffer.from(eps('%%BoundingBox: (atend)',box,
    '%%BeginDocument: child.eps\n%%Trailer\n%%HiResBoundingBox: 0 0 5 7\n%%EndDocument\n')
    .toString().replace('showpage\n%%Trailer','showpage'))],
  // Measure the outer artwork with a 1 pt guard. Do not accept the child's 5x7 box.
  ['child-only.eps',eps('%%BoundingBox: (atend)','','%%BeginDocument: child.eps\n%%BoundingBox: 0 0 5 7\n%%EndDocument\n'),[102.5,52]],
  ['empty-no-box.eps',Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n%%EndComments\nshowpage\n'),null],
  ['damaged.eps',wrap(trailer,true),null],
  ['sample.eps',fs.readFileSync(path.join(root,'sample.eps')),[640,420]],
  ['curve.eps',fs.readFileSync(path.resolve(__dirname,'../示例/02 李萨如曲线.eps')),[640,420]]
]
module.exports=cases
// Reopen the exported artwork in a fresh worker. Header-only checks miss misplaced artwork.
async function roundTrips(page){
  const results=await page.evaluate(async ([text,formula])=>{
    const file=new File([text],'frame.eps')
    async function processFile(input){
      const worker=new Worker('./worker.js',{type:'module'})
      let timeout
      try{return await new Promise((resolve,reject)=>{
        timeout=setTimeout(()=>reject(Error('EPS timed out')),60000)
        worker.onerror=e=>reject(Error(e.message))
        worker.onmessage=({data})=>{
          if(data.error)reject(Error([input.file.name,input.fmt||'read',JSON.stringify(input.opts),data.error].join(' ')))
          else if(data.bytes||data.bitmap)resolve(data)
        }
        worker.postMessage({dpi:72,...input})
      })}finally{clearTimeout(timeout);worker.terminate()}
    }
    const checks=[]
    const misplaced=new File(['%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 500 500 600 600\n%%EndComments\n-20 10 120 45 rectfill showpage\n'],'misplaced.eps')
    const first=await processFile({file:misplaced})
    first.bitmap.close()
    if(!first.meta.blank)throw Error('Expected blank diagnostic')
    const retry=await processFile({file:misplaced,epsInfo:{checkBlank:first.meta.declared}})
    retry.bitmap.close()
    if(!retry.meta.autoRecovered||retry.meta.blank||retry.meta.w!==122||retry.meta.h!==47)throw Error('Disjoint recovery')
    const {alternative}=await import('./eps-fonts.js')
    for(const [name,target] of [['DejaVuSans-Bold','Helvetica-Bold'],['Georgia-Italic','Times-Italic'],['Consolas','Courier'],['CambriaMath'],['MT-Extra'],['DejaVuSans/invalid']])
      if(alternative(name)!==target)throw Error('Unexpected alternative for '+name)
    const raster=new OffscreenCanvas(200,100)
    const rc=raster.getContext('2d')
    rc.fillStyle='red';rc.fillRect(30,40,80,40)
    const png=new File([await raster.convertToBlob()],'source.png')
    const marks=[{type:'box',a:[.08,.08],b:[.22,.24],color:'#0000ff'}]
    for(const [fmt,opts,area,source=file,shapes=[]] of [
      ['eps',{}],['epsf',{width:85,pad:2}],['epsi',{},[.1,.2,.6,.7]],
      ['eps',{width:85,angle:1}],['epsf',{fx:true}],['epsi',{angle:3,fy:true}],
      ['epsi',{},undefined,png],['eps',{width:85},undefined,file,marks]
    ]){
      const {bytes}=await processFile({file:source,fmt,opts,area,shapes})
      const header=new TextDecoder().decode(bytes.subarray(0,1024))
      const {meta,bitmap}=await processFile({file:new File([bytes],'back.'+fmt)})
      const {width,height}=bitmap,ctx=new OffscreenCanvas(width,height).getContext('2d')
      ctx.drawImage(bitmap,0,0);bitmap.close()
      const sample=(x,y)=>[...ctx.getImageData(Math.floor(width*x),Math.floor(height*y),1,1).data].slice(0,3)
      const rotated=!!opts.angle
      const x=rotated ? .44 : opts.fx ? .68 : .32,y=rotated ? .32 : .57
      checks.push({fmt,pt:[meta.w,meta.h],border:sample(.98,.02),interior:sample(x,y),
        other:sample(rotated?x:1-x,rotated?1-y:y),images:meta.images,
        preview:header.includes('%%BeginPreview:'),box:header.match(/^%%BoundingBox: (.*)$/m)?.[1]})
    }
    for(const [fmt,opts] of [['pdf',{}],['pdf',{width:85}],['eps',{width:85}]]){
      const {bytes}=await processFile({file:new File([formula],'formula.eps'),fmt,opts})
      const {meta,bitmap}=await processFile({file:new File([bytes],'formula.'+fmt)})
      const ctx=new OffscreenCanvas(bitmap.width,bitmap.height).getContext('2d')
      ctx.drawImage(bitmap,0,0);bitmap.close()
      if(meta.images!==0||!meta.fonts?.includes('Type3')||ctx.getImageData(113,50,1,1).data[0]>20)
        throw Error('Lost Type 3 glyph on '+fmt+' export')
    }
    const broken=new File(['%!PS-Adobe-3.0 EPSF-3.0\n%%EndComments\ninitgraphics -20 10 120 45 rectfill showpage\n'],'recover.eps')
    const recovered=await processFile({file:broken,epsMode:'recover'})
    const ctx=new OffscreenCanvas(122,47).getContext('2d')
    ctx.drawImage(recovered.bitmap,0,0);recovered.bitmap.close()
    if(recovered.meta.w!==122||recovered.meta.h!==47||ctx.getImageData(60,20,1,1).data[1]>10||ctx.getImageData(0,0,1,1).data[1]<240)
      throw Error('Recovered EPS bounds or ink shifted')
    const {bytes}=await processFile({file:new File([formula],'formula.eps'),fmt:'pdf',opts:{},epsMode:'outline'})
    const outline=await processFile({file:new File([bytes],'outlined.pdf')})
    const ink=new OffscreenCanvas(outline.bitmap.width,outline.bitmap.height).getContext('2d')
    ink.drawImage(outline.bitmap,0,0);outline.bitmap.close()
    if(outline.meta.images||outline.meta.fonts?.length||ink.getImageData(113,50,1,1).data[0]>20)
      throw Error('Formula outline lost or rasterized')
    return checks
  },[frame.toString(),type3.toString()])
  console.log('EPS round trips',JSON.stringify(results))
  const mm=72/25.4
  const expected=[[200,100],[85*mm,44.5*mm],[120,70],[85*mm,170*mm],[200,100],[100,200],[200,100],[85*mm,42.5*mm]]
  for(const [i,r] of results.entries()){
    assert(r.pt.every((v,k)=>Math.abs(v-expected[i][k])<.011),'EPS page size '+JSON.stringify(r))
    assert.equal(r.box,'0 0 '+expected[i].map(Math.ceil).join(' '))
    assert.equal(r.preview,r.fmt==='epsi')
    assert.deepEqual(r.border,[255,255,255])
    assert.deepEqual(r.interior,[255,0,0])
    if(i!==2)assert.deepEqual(r.other,[255,255,255])
    assert.equal(r.images,i>=6?1:0)
  }
}
async function main(){
  const {chromium}=require('playwright')
  const server=http.createServer((req,res)=>{
    const file=path.resolve(root,'.'+new URL(req.url,'http://localhost').pathname)
    if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile())return res.writeHead(404).end()
    res.setHeader('Content-Type',({'.js':'text/javascript','.html':'text/html','.wasm':'application/wasm'})[path.extname(file)]||'application/octet-stream')
    fs.createReadStream(file).pipe(res)
  })
  const browser=await chromium.launch({channel:'msedge',headless:true})
  try{
    await new Promise(r=>server.listen(0,'127.0.0.1',r))
    const origin='http://127.0.0.1:'+server.address().port
    const page=await browser.newPage({serviceWorkers:'block'})
    const errors=[]
    page.on('pageerror',e=>errors.push(e.message))
    await page.route('**/*',r=>r.request().url().startsWith(origin+'/')?r.continue():r.abort())
    await page.goto(origin+'/index.html')
    assert.deepEqual(errors,[])
    assert(await page.evaluate(()=>typeof document.getElementById('files').onchange==='function'))
    await roundTrips(page)
    for(const input of process.argv.slice(2)){
      const fixtures=fs.statSync(input).isDirectory()
      if(fixtures){
        for(const name of fs.readdirSync(input).filter(f=>/\.eps[iF]?$/i.test(f))){
          const data=fs.readFileSync(path.join(input,name))
          const sample=data.subarray(0,1024).toString('ascii')
          const match=sample.match(/findfont ([\d.]+) scalefont.*\r?\n([\d.]+) setlinewidth/)
          const known=/^%%BoundingBox: 0 0 360 144$/m.test(sample)&&match
          cases.push([name,data,known?[360,144]:[],known&&[+match[1],+match[2]]])
        }
      }else cases.push(['local.eps',fs.readFileSync(input),[]])
    }
    let failures=0
    for(const [name,data,size=[100,50],known] of cases){
      const result=await page.evaluate(async({name,b64})=>{
        const file=new File([Uint8Array.from(atob(b64),c=>c.charCodeAt(0))],name)
        const worker=new Worker('./worker.js',{type:'module'})
        try{return await new Promise((resolve,reject)=>{
          const timeout=setTimeout(()=>reject(Error('timeout')),60000)
          worker.onerror=e=>reject(Error(e.message))
          let preview
          worker.onmessage=({data})=>{
            if(data.bytes){
              const view=new DataView(data.bytes.buffer,data.bytes.byteOffset)
              clearTimeout(timeout)
              return resolve({...preview,png:[view.getUint32(16),view.getUint32(20)]})
            }
            if(data.error){clearTimeout(timeout);return resolve({error:data.error})}
            if(!data.bitmap)return
            const {width:w,height:h}=data.bitmap
            const ctx=new OffscreenCanvas(w,h).getContext('2d')
            ctx.drawImage(data.bitmap,0,0);data.bitmap.close()
            const rgb=(x,y)=>[...ctx.getImageData(x,y,1,1).data].slice(0,3)
            preview={w,h,pt:[data.meta.w,data.meta.h],font:data.meta.small,line:data.meta.line,a:rgb(4,h-5),b:rgb(w-4,4)}
            if(name==='child-only.eps')preview.recovered=data.meta.autoRecovered
            if(['symbol.eps','curves.eps','missing.eps'].includes(name)){
              preview.sub=data.meta.substitutions||[]
              preview.regions=data.meta.fontRegions?.length||0
              preview.missing=data.meta.missing
              preview.mid=rgb(w/2,h/2)
              preview.ink=ctx.getImageData(0,0,w,h).data.filter((v,i)=>i%4===0&&v<200).length
              preview.curve=rgb(45,45)
            }
            if(name==='trailer.eps'||name==='curve.eps')worker.postMessage({file,dpi:144,fmt:'png'})
            else{clearTimeout(timeout);resolve(preview)}
          }
          worker.postMessage({file,dpi:72})
        })}finally{worker.terminate()}
      },{name,b64:data.toString('base64')})
      console.log(name,JSON.stringify(result))
      try{
        if(!size){assert.match(result.error||'',/EPS/);continue}
        assert(!result.error)
        if(name==='child-only.eps')assert(result.recovered&&result.a[2]===255&&result.b[1]===0)
        if(name==='missing.eps'){
          assert.deepEqual(result.sub,['MissingEquationFontXYZ → Courier'])
          assert(result.regions>0,'Missing font location lost')
        }
        if(name==='symbol.eps'){
          assert.deepEqual(result.missing,[])
          assert.deepEqual(result.sub,[])
          assert(result.ink>200)
        }
        if(name==='curves.eps'){
          assert.deepEqual(result.mid,[255,0,0])
          assert.deepEqual(result.b,[255,255,255])
          assert(result.curve[2]>result.curve[0])
          assert(Math.abs(result.line-.4)<.001)
        }
        if(name==='scaled-type3.eps')assert(Math.abs(result.font-16)<.01,'Type 3 size')
        if(known){
          assert(Math.abs(result.font-known[0])<.01,'font size')
          assert(Math.abs(result.line-known[1])<.01,'line width')
        }
        if(size.length){
          assert.deepEqual([result.w,result.h],size.map(Math.round))
          assert.deepEqual(result.pt,size)
        }
        if(name==='trailer.eps'||name==='curve.eps')assert.deepEqual(result.png,size.map(v=>2*v))
        if(size[0]===100){
          assert.deepEqual(result.a,[0,0,255]);assert.deepEqual(result.b,[255,0,0])
          assert.deepEqual(result.pt,size)
        }
      }catch(error){console.error('FAIL',name,error.message);failures++}
    }
    assert.deepEqual(errors,[])
    assert.equal(failures,0,'EPS regression failures: '+failures)
    console.log('PASS',cases.length,'input checks, 8 EPS round trips and 3 Type 3 exports')
  }finally{server.close();await browser.close()}
}
if(require.main===module)main().catch(e=>{console.error(e);process.exitCode=1})
