// SPDX-License-Identifier: AGPL-3.0-only
// node test-tiles.cjs <folder with small EPS files and the huge.eps test pattern>
const fs=require('node:fs'),path=require('node:path'),http=require('node:http')
// Generate synthetic inputs in a new, explicit test directory.
if(process.argv[2]==='write'){
  const folder=path.resolve(process.argv[3])
  fs.mkdirSync(folder)
  for(const [name,data] of require('./test-eps.cjs'))
    if(['type3.eps','offset.eps','curves.eps'].includes(name))fs.writeFileSync(path.join(folder,name),data,{flag:'wx'})
  fs.writeFileSync(path.join(folder,'huge.eps'),'%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 2000 2000\n%%EndComments\n1 0 0 setrgbcolor 990 990 20 20 rectfill showpage\n',{flag:'wx'})
  process.exit(0)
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
    await page.evaluate(()=>document.body.innerHTML='<input type=file id="eps">')
    const folder=path.resolve(process.argv[2])
    for(const name of fs.readdirSync(folder).filter(n=>/\.eps$/i.test(n))){
      await page.locator('#eps').setInputFiles(path.join(folder,name))
      const stats=await page.evaluate(async name=>{
        const file=document.querySelector('#eps').files[0]
        function job(worker,options){
          return new Promise((resolve,reject)=>{
            const timer=setTimeout(()=>reject(Error('tile timeout')),45000)
            worker.onerror=e=>{clearTimeout(timer);reject(Error(e.message))}
            worker.onmessage=({data})=>{
              if(data.error){clearTimeout(timer);reject(Error(data.error))}
              if(data.bitmap){clearTimeout(timer);resolve(data.bitmap)}
            }
            worker.postMessage(options)
          })
        }
        const worker=new Worker('./worker.js',{type:'module'})
        try{
          if(name==='huge.eps'){
            const t=performance.now(),ctx=new OffscreenCanvas(512,512).getContext('2d')
            const center=await job(worker,{file,dpi:720,tile:[9744,9744,512,512]})
            ctx.drawImage(center,0,0);center.close()
            const p=ctx.getImageData(256,256,1,1).data
            if(p[0]!==255||p[1]||p[2])throw Error('center lost')
            const cold=performance.now()-t,t2=performance.now()
            const corner=await job(worker,{dpi:720,tile:[0,0,512,512]})
            ctx.drawImage(corner,0,0);corner.close()
            if(ctx.getImageData(256,256,1,1).data[1]!==255)throw Error('corner lost')
            return {cold,warm:performance.now()-t2}
          }
          const other=new Worker('./worker.js',{type:'module'})
          let bitmap
          const start=performance.now()
          try{bitmap=await job(other,{file,dpi:216,opts:{thumb:true}})}finally{other.terminate()}
          const full=performance.now()-start
          const {width:w,height:h}=bitmap,step=384
          const ctx=new OffscreenCanvas(w,h).getContext('2d',{willReadFrequently:true})
          ctx.drawImage(bitmap,0,0);bitmap.close()
          const a=ctx.getImageData(0,0,w,h).data
          ctx.clearRect(0,0,w,h)
          const t=performance.now()
          for(let y=0;y<h;y+=step)for(let x=0;x<w;x+=step){
            const tile=[x,y,Math.min(step,w-x),Math.min(step,h-y)]
            const piece=await job(worker,{file:x||y?undefined:file,dpi:216,tile})
            ctx.drawImage(piece,x,y);piece.close()
          }
          const tiles=performance.now()-t,b=ctx.getImageData(0,0,w,h).data
          let sum=0,count=0,border=0,changed=0
          for(let y=0;y<h;y++)for(let x=0;x<w;x++){
            const p=4*(y*w+x)
            const d=Math.abs(a[p]-b[p])+Math.abs(a[p+1]-b[p+1])+Math.abs(a[p+2]-b[p+2])
            if(b[p+3]!==255)throw Error('gap')
            if(d)changed++
            sum+=d
            if(x>0&&x%step<2||y>0&&y%step<2||x%step>=step-2||y%step>=step-2){count++;border+=d}
          }
          return {full,tiles,mae:sum/(w*h*3),seam:border/(3*Math.max(count,1)),changed}
        }finally{worker.terminate()}
      },name)
      console.log(name,JSON.stringify(stats))
      if(stats.mae>.25||stats.seam>1)throw Error('Tile mismatch')
    }
  }finally{server.close();await browser.close()}
}
web().catch(e=>{console.error(e);process.exitCode=1})
