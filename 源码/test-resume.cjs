// SPDX-License-Identifier: AGPL-3.0-only
// Local server intentionally damages one part, then fails another until retry.
const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const fs=require('node:fs'),http=require('node:http'),path=require('node:path')
const root=path.resolve(__dirname,'../docs/app')
const manifest=fs.readFileSync(path.join(root,'offline-assets.js'),'utf8')
const {packs}=JSON.parse(manifest.split('globalThis.figurePacks=')[1].split('\n')[0])
const [large,small]=Object.values(packs).sort((a,b)=>b.size-a.size)
const bad=large.parts[0],fail=large.parts.at(-1),counts=new Map()
let recovering=false,upgrade=false
const server=http.createServer((req,res)=>{
  const name=new URL(req.url,'http://localhost').pathname.slice(1)||'index.html'
  const file=path.resolve(root,name)
  if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile()){
    res.writeHead(404).end();return
  }
  const id=path.basename(file,'.bin')
  counts.set(id,(counts.get(id)||0)+1)
  if(id===fail&&!recovering){res.writeHead(503).end();return}
  const mime={js:'text/javascript',html:'text/html; charset=utf-8',css:'text/css',wasm:'application/wasm',
    webmanifest:'application/manifest+json',png:'image/png'}[name.split('.').pop()]||'application/octet-stream'
  res.writeHead(200,{'Content-Type':mime,'Cache-Control':'no-store'})
  if(id===bad&&counts.get(id)===1){res.end('corrupt');return}
  if(upgrade&&name==='offline-assets.js'){
    res.end(manifest.replaceAll(manifest.match(/const BUILD="([^"]+)"/)[1],'upgrade-test'));return
  }
  fs.createReadStream(file).pipe(res)
})
async function run(){
  await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve))
  const browser=await chromium.launch({channel:'msedge',headless:true})
  try{
    const ctx=await browser.newContext()
    const p=await ctx.newPage()
    await p.goto('http://127.0.0.1:'+server.address().port+'/')
    await p.waitForFunction(()=>/缓存失败|安装失败/.test(document.getElementById('offline').textContent))
    assert.equal(counts.get(bad),2)
    assert.equal(counts.get(fail),3)
    assert.equal(await p.evaluate(()=>!!navigator.serviceWorker.controller),false)
    // A failed manual retry must not block subsequent checks indefinitely.
    await p.evaluate(()=>document.getElementById('updates').click())
    await p.waitForFunction(()=>/缓存失败|安装失败/.test(document.getElementById('offline').textContent))
    assert.equal(counts.get(fail),6)
    recovering=true
    await p.evaluate(()=>document.getElementById('updates').click())
    await p.waitForFunction(()=>!!navigator.serviceWorker.controller,null,{timeout:12000})
    assert.equal(counts.get(fail),7)
    console.log('PASS consecutive failed installs, retry without reload')
    assert.equal(counts.get(bad),2)
    for(const id of small.parts.concat(large.parts.slice(1,-1)))assert.equal(counts.get(id),1,id)
    assert(!counts.has('gs.wasm')&&!counts.has('mupdf-wasm.wasm'))
    await ctx.setOffline(true)
    await p.reload()
    await p.click('#sample')
    await p.waitForFunction(()=>!document.getElementById('paper').hidden&&document.getElementById('stop').hidden)
    console.log('PASS corrupt chunk, interrupted install, cached retry and offline EPS')
    // Advance the app's check interval without changing the system clock.
    await ctx.setOffline(false)
    upgrade=true
    await p.waitForFunction(()=>navigator.onLine&&!document.hidden)
    await p.evaluate(()=>{
      const now=Date.now()
      Date.now=()=>now+7*3600000
      document.dispatchEvent(new Event('visibilitychange'))
    })
    await p.waitForFunction(()=>document.getElementById('install').textContent==='更新就绪',null,{timeout:15000}).catch(async e=>{
      console.log('State',await p.evaluate(async()=>[document.querySelector('#offline').textContent,!!(await navigator.serviceWorker.getRegistration()).waiting,await caches.keys()]))
      throw e
    })
    assert.equal(await p.locator('#paper').isVisible(),true)
    assert.equal(await p.evaluate(async()=>!!(await navigator.serviceWorker.getRegistration()).waiting),true)
    await p.click('#lang')
    assert.equal(await p.textContent('#install'),'Update ready')
    console.log('PASS automatic PWA update waiting, current document retained')
    await p.close()
    const next=await ctx.newPage()
    await next.goto('http://127.0.0.1:'+server.address().port+'/')
    await next.waitForFunction(async()=>{
      const r=await navigator.serviceWorker.getRegistration()
      return !!r?.active&&!r.waiting&&(await caches.keys()).some(k=>k.endsWith(':upgrade-test'))
    })
    await ctx.setOffline(true)
    // Old bookmarks can contain both referral parameters and a language fragment.
    await next.evaluate(()=>history.replaceState(null,'','?ref=store#lang=en'))
    await next.reload()
    assert.equal(new URL(next.url()).hash,'#lang=en')
    await next.click('#sample')
    await next.waitForFunction(()=>!document.getElementById('paper').hidden&&document.getElementById('stop').hidden)
    console.log('PASS new PWA cache activated on reopen, offline rendering')
  }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1}).finally(()=>server.close())
