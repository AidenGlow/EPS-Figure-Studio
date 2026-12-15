// SPDX-License-Identifier: AGPL-3.0-only
// Run against the same files as test-consistency.ps1. No external network.
const assert=require('node:assert/strict'),path=require('node:path')
const [folder,a,b]=process.argv.slice(2)
require('./test-viewport.cjs')(async({page,ready})=>{
  const pair=async files=>{
    await page.reload()
    await page.setInputFiles('#files',files)
    await ready()
    await page.selectOption('#compare',{index:1})
    await ready()
    await page.waitForFunction(()=>document.querySelector('#info').innerText.includes(' px · '))
  }
  const local=(...names)=>names.map(n=>path.join(folder,n))
  const info=()=>page.innerText('#info')
  await pair(local('left.png','right.png'))
  for(const [threshold,count] of [[0,5],[10,3],[30,1],[50,0]]){
    await page.selectOption('#tolerance',String(threshold))
    await ready()
    const msg=await info()
    console.log('threshold',threshold,msg.split('\n').at(-1))
    assert(msg.includes('· '+count+' px · 128 × 80'))
    if(!threshold)assert.equal(await page.innerText('#where'),'2')
  }
  await pair(local('left.png','wide.png'))
  assert((await info()).includes('· 320 px · 132 × 80'))
  for(const name of ['objects','mixed']){
    await page.reload()
    await page.setInputFiles('#files',local(name+'.pdf'))
    await ready()
    await page.locator('#column').fill('127')
    const line=(await page.textContent('#auditResult')).split('\n')[0]
    console.log(name,line)
    const size=parseFloat(line.match(/[0-9.]+(?= pt)/)[0])
    assert(Math.abs(size-(name==='objects'?10:6))<.55)
    if(name==='mixed'){
      assert.match(line,/估算|Est\./)
      await page.click('#preflight summary')
      await page.fill('#minPt','6')
      assert.match(await page.textContent('#auditResult'),/接近阈值|near limit/)
    }
  }
  if(a&&b){
    // Instrument only this test worker. Hash row-major 0/1 bytes before painting outlines.
    await page.route('**/inspect.js',async route=>{
      const response=await route.fetch()
      const body=(await response.text()).replace('  let count=0','  const testBits=new Uint8Array(w*h);let count=0')
        .replace('        count++','        testBits[y*w+x]=1;count++')
        .replace('return {canvas:output,diff:', 'return {canvas:output,testBits,diff:')
      await route.fulfill({response,body})
    })
    await page.route('**/worker.js',async route=>{
      const response=await route.fetch()
      const body=(await response.text()).replace('    compared=result',
        "    console.log('Mask '+Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',stats.testBits)),v=>v.toString(16).padStart(2,'0')).join(''));delete stats.testBits;compared=result")
      await route.fulfill({response,body})
    })
    const hashes=[]
    page.on('console',msg=>{if(/^Mask [a-f0-9]{64}$/.test(msg.text()))hashes.push(msg.text().slice(5))})
    await pair([a,b])
    await page.locator('#equal').check()
    await ready()
    const msg=(await info()).split('\n').find(s=>s.includes(' px · '))
    console.log('EPS pair',msg)
    assert.match(msg,/· [1-9]\d* px · 3626 × 1720/)
    await page.selectOption('#format','png')
    const download=page.waitForEvent('download',{timeout:90000})
    await page.click('#save')
    const file=await download,bytes=require('node:fs').readFileSync(await file.path())
    assert.equal(bytes.readUInt32BE(16),3626)
    assert.equal(bytes.readUInt32BE(20),1720)
    await file.delete()
    assert(hashes.length>=2)
    console.log('Mask',hashes.at(-1))
    assert.equal(hashes.at(-1),hashes.at(-2))
    if(process.argv[5])assert.equal(hashes.at(-1),process.argv[5])
  }
  console.log('PASS')
}).catch(e=>{console.error(e);process.exitCode=1})
