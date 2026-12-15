// SPDX-License-Identifier: AGPL-3.0-only
// Generate deterministic EPS fixtures without redistributing third-party artwork.
// node test-eps-matrix.cjs write <folder> | node test-eps-matrix.cjs web
const fs=require('node:fs'),path=require('node:path'),http=require('node:http')
const fonts=['Symbol','Helvetica','Times-Roman','Courier','Helvetica-Bold']
function sample(i){
  const variant=i%10,style=Math.floor(i/10)%10,name=fonts[Math.floor(i/100)]
  const x=(i%17)-8+(variant===2?.25:0),y=(i%11)-5
  const box=[x,y,x+240,y+120].join(' ')
  const header=variant===1?'%%BoundingBox: (atend)':variant===2?'%%HiResBoundingBox: '+box:'%%BoundingBox: '+box
  const ps=['%!PS-Adobe-3.0 EPSF-3.0',header,'%%EndComments',
    variant===3?'%%BeginPreview: 8 1 1 1\n% AA\n%%EndPreview':'',
    variant===4?'%%BeginDocument: inner.eps\n%%BoundingBox: 0 0 12 16\n%%EndDocument':'',
    x+' '+y+' translate', '/'+name+' findfont '+(9+style)+' scalefont setfont',
    '12 92 moveto (ax+b=p) show','gsave 10 8 220 68 rectclip',
    (style+1)/10+' setlinewidth 0 0 1 setrgbcolor [4 2] 0 setdash',
    '0 1 '+(i%23+2)+' { 3 mul 0 exch moveto 60 70 110 -20 240 65 rcurveto stroke } for',
    'grestore 1 0 0 setrgbcolor 104 46 32 28 rectfill showpage',
    '%%Trailer',variant===1?'%%BoundingBox: '+box:'','%%EOF','']
  let bytes=Buffer.from(ps.join(variant===5?'\r':variant===6?'\r\n':'\n'))
  if(variant===7||variant===8)bytes=Buffer.concat([Buffer.from(variant===7?[4,10]:[239,187,191]),bytes])
  if(variant===9){
    const h=Buffer.alloc(30)
    h.writeUInt32LE(0xc6d3d0c5);h.writeUInt32LE(30,4);h.writeUInt32LE(bytes.length,8)
    h.writeUInt16LE(65535,28);bytes=Buffer.concat([h,bytes])
  }
  return bytes
}
async function web(){
  const root=path.resolve(__dirname,'../docs/app')
  const server=http.createServer((req,res)=>{
    const file=path.resolve(root,'.'+new URL(req.url,'http://localhost').pathname)
    if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile())return res.writeHead(404).end()
    res.setHeader('Content-Type',({'.html':'text/html','.js':'text/javascript','.wasm':'application/wasm'})[path.extname(file)]||'application/octet-stream')
    fs.createReadStream(file).pipe(res)
  })
  const browser=await require('playwright').chromium.launch({channel:'msedge',headless:true})
  try{
    await new Promise(r=>server.listen(0,'127.0.0.1',r))
    const page=await browser.newPage({serviceWorkers:'block'})
    const url='http://127.0.0.1:'+server.address().port
    await page.route('**/*',r=>r.request().url().startsWith(url+'/')?r.continue():r.abort())
    await page.goto(url+'/index.html')
    const failures=await page.evaluate(async cases=>{
      let i=0
      const errors=[]
      async function run(){
        while(i<cases.length){
          const n=i++,file=new File([Uint8Array.from(atob(cases[n]),c=>c.charCodeAt(0))],n+'.eps')
          let timer
          const worker=new Worker('./worker.js',{type:'module'})
          try{
            const {bitmap,meta}=await new Promise((resolve,reject)=>{
              timer=setTimeout(()=>reject(Error('timeout')),60000)
              worker.onmessage=({data})=>{if(data.error)reject(Error(data.error));if(data.bitmap)resolve(data)}
              worker.onerror=e=>reject(Error(e.message))
              worker.postMessage({file,dpi:72})
            })
            const ctx=new OffscreenCanvas(240,120).getContext('2d')
            ctx.drawImage(bitmap,0,0);bitmap.close()
            const p=ctx.getImageData(120,60,1,1).data
            const style=Math.floor(n/10)%10
            if(p[0]!==255||p[1]||p[2]||meta.w!==240||meta.h!==120||
                !(Math.abs(meta.small-9-style)<.01)||!(Math.abs(meta.line-(style+1)/10)<.001))
              throw Error(JSON.stringify([meta.w,meta.h,meta.small,meta.line,...p]))
          }catch(e){errors.push([n,e.message])}
          finally{clearTimeout(timer);worker.terminate()}
        }
      }
      await run()
      return errors
    },Array.from({length:500},(_,i)=>sample(i).toString('base64')))
    if(failures.length)throw Error(failures.length+' failures '+JSON.stringify(failures.slice(0,8)))
    console.log('PASS 500 EPS worker previews, dimensions, color, font sizes and stroke widths')
  }finally{server.close();await browser.close()}
}
if(process.argv[2]==='write'){
  fs.mkdirSync(process.argv[3],{recursive:true})
  for(let i=0;i<500;i++)fs.writeFileSync(path.join(process.argv[3],i+'.eps'),sample(i),{flag:'wx'})
}else if(process.argv[2]==='web')web().catch(e=>{console.error(e);process.exitCode=1})
else throw Error('Specify write <folder> or web')
