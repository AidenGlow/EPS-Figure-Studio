// SPDX-License-Identifier: AGPL-3.0-only
// Run with Node + Playwright in a Windows checkout. No external requests.
const fs=require('node:fs'),path=require('node:path'),http=require('node:http')
const assert=require('node:assert/strict')
async function web(experiment){
  const root=path.resolve(__dirname,'../docs/app')
  const server=http.createServer((req,res)=>{
    const file=path.resolve(root,'.'+new URL(req.url,'http://localhost').pathname)
    if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile())return res.writeHead(404).end()
    res.setHeader('Content-Type',({'.html':'text/html','.css':'text/css','.js':'text/javascript','.wasm':'application/wasm'})[path.extname(file)]||'application/octet-stream')
    fs.createReadStream(file).pipe(res)
  })
  const browser=await require('playwright').chromium.launch({channel:'msedge',headless:true})
  try{
    await new Promise(r=>server.listen(0,'127.0.0.1',r))
    const page=await browser.newPage({serviceWorkers:'block'})
    const url='http://127.0.0.1:'+server.address().port
    await page.route('**/*',r=>r.request().url().startsWith(url+'/')?r.continue():r.abort())
    await page.goto(url+'/index.html')
    const errors=[]
    page.on('pageerror',e=>errors.push(e.message))
    const eps=Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 2000 2000\n%%EndComments\n1 0 0 setrgbcolor 950 950 100 100 rectfill showpage\n')
    const load=(name,buffer=eps)=>page.setInputFiles('#files',{name,buffer,mimeType:'application/postscript'})
    const ready=()=>page.waitForFunction(()=>document.querySelector('#stop').hidden&&!document.querySelector('#paper').hidden)
    const zoom=async()=>{
      await page.evaluate(()=>{for(let i=0;i<12;i++)document.querySelector('#plus').click()})
      await detail()
    }
    const detail=async()=>{
      await page.waitForTimeout(200)
      await page.waitForFunction(()=>!document.querySelector('#detailStatus').hidden&&/局部高清|Detail/.test(document.querySelector('#detailStatus').textContent))
    }
    if(experiment){
      await experiment({page,browser,load,ready,zoom,detail})
      assert.deepEqual(errors,[])
      return
    }
    const count=()=>page.locator('#tiles canvas').count()
    const center=()=>page.evaluate(()=>{
      const r=document.querySelector('#view').getBoundingClientRect()
      const x=r.x+r.width/2,y=r.y+r.height/2
      for(const c of document.querySelectorAll('#tiles canvas')){
        const b=c.getBoundingClientRect()
        if(x>=b.left&&x<b.right&&y>=b.top&&y<b.bottom)return [...c.getContext('2d').getImageData((x-b.left)*c.width/b.width,(y-b.top)*c.height/b.height,1,1).data]
      }
      throw Error(JSON.stringify({x,y,blocks:[...document.querySelectorAll('#paper,#tiles,#tiles canvas')].map(c=>[c.id,c.getBoundingClientRect().toJSON()])}))
    })
    await page.evaluate(()=>{
      window.passes=[]
      new MutationObserver(()=>window.passes.push(document.querySelector('#image').width)).observe(document.querySelector('#image'),{attributes:true,attributeFilter:['width']})
    })
    await load('red.eps');await ready()
    const passes=await page.evaluate(()=>window.passes.filter(n=>n>1))
    assert(passes.length>=2&&passes[0]<passes.at(-1),JSON.stringify(passes))
    await zoom()
    assert.deepEqual(await center(),[255,0,0,255])
    console.log('PASS progressive widths',passes,'center, zoom',await count())
    const r=await page.locator('#view').boundingBox()
    const x=r.x+r.width/2,y=r.y+r.height/2
    await page.keyboard.down('Shift');await page.mouse.move(x,y)
    assert.deepEqual(await page.locator('#glass').evaluate(c=>[...c.getContext('2d').getImageData(108,108,1,1).data]),[255,0,0,255])
    await page.keyboard.up('Shift')
    await page.mouse.move(x,y);await page.mouse.down()
    await page.mouse.move(x-280,y+180,{steps:20});await page.mouse.up();await detail()
    assert.deepEqual(await center(),[255,255,255,255])
    await page.click('#fit');await page.waitForTimeout(300)
    assert.equal(await count(),0)
    await page.click('#prefs');await page.selectOption('#memory','low');await page.keyboard.press('Escape')
    await ready();await zoom()
    assert(await count()<=8)
    await page.waitForTimeout(5500)
    assert.equal(page.workers().length,0)
    assert.deepEqual(await center(),[255,0,0,255])
    console.log('PASS idle worker release with visible tiles retained')
    await page.click('#fit')
    await page.evaluate(()=>{for(let i=0;i<10;i++)document.querySelector('#plus').click()})
    await page.waitForTimeout(140)
    await load('blue.eps',Buffer.from(eps.toString().replace('1 0 0 setrgbcolor','0 0 1 setrgbcolor')))
    await ready();await zoom()
    assert.deepEqual(await center(),[0,0,255,255])
    assert(await count()<=8)
    console.log('PASS drag, fit, low-memory cap, rapid file switch')
    await page.selectOption('#resolution','72');await ready();await zoom()
    assert.match(await page.innerText('#detailStatus'),/72 DPI/)
    await page.click('#turn');await ready();await zoom()
    assert.deepEqual(await center(),[0,0,255,255])
    await page.selectOption('#resolution','0');await ready()
    await page.click('#clear')
    if(process.argv[2]){
      await page.setInputFiles('#files',process.argv[2])
      await ready();await zoom();assert.deepEqual(await center(),[255,0,0,255])
      await page.click('#next')
      await ready();await zoom();assert.deepEqual(await center(),[0,0,255,255])
      console.log('PASS PDF page 1 and 2')
      await page.click('#clear')
    }
    if(process.argv[3]){
      await page.click('#prefs');await page.selectOption('#memory','auto');await page.keyboard.press('Escape')
      await page.setInputFiles('#files',process.argv[3])
      await ready()
      const size=await page.locator('#image').evaluate(c=>[c.width,c.height])
      assert(size[0]*size[1]<=1305000)
      await zoom()
      assert.deepEqual(await center(),[255,0,0,255])
      assert(await count()<=24)
      console.log('PASS large EPS, overview and visible tiles',size,await count())
      await page.click('#clear')
    }
    await page.waitForTimeout(350)
    assert.equal(await count(),0)
    assert.equal(page.workers().length,0)
    assert.deepEqual(errors,[])
    console.log('PASS DPI, rotation, clear, no workers')
  }finally{server.close();await browser.close()}
}
module.exports=web
if(require.main===module)web().catch(e=>{console.error(e);process.exitCode=1})
