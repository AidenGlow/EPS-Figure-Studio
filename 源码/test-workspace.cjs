// SPDX-License-Identifier: AGPL-3.0-only
const web=require('./test-viewport.cjs'),assert=require('node:assert/strict')
web(async({page,load,ready})=>{
  await page.setViewportSize({width:1190,height:778})
  const eps=Buffer.from('%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 600 600\n%%EndComments\n1 0 0 setrgbcolor 0 0 300 600 rectfill 0 0 1 setrgbcolor 300 0 300 600 rectfill showpage\n')
  await load('bands.eps',eps);await ready()
  const box=()=>page.locator('#view').boundingBox(), normal=await box()
  await page.click('#markMode')
  assert.equal(await page.inputValue('#mode'),'arrow')
  await page.click('#readMode')
  await page.click('#focusMode')
  const focus=await box()
  assert(focus.width>1100&&focus.height>700)
  await page.keyboard.press('Escape')
  assert.deepEqual(normal,await box())
  await page.click('#sidebars');assert((await box()).width>1100)
  await page.click('#convertMode');assert.deepEqual(normal,await box())
  await page.click('#actual');assert.equal(await page.textContent('#scale'),'100%')
  await page.click('#fit')
  console.log('PASS modes, focus, panes, 1:1',normal,focus)
  // Substitute the chooser only. Chromium writes to a real private filesystem.
  await page.evaluate(async()=>{
    window.root=await navigator.storage.getDirectory()
    window.showSaveFilePicker=async({suggestedName})=>root.getFileHandle(suggestedName,{create:true})
    window.showDirectoryPicker=async()=>root
  })
  await page.selectOption('#format','png')
  await page.selectOption('#dpi','600')
  await page.click('#disk')
  await page.waitForFunction(()=>document.querySelector('#stop').hidden)
  const msg=await page.textContent('#status')
  assert.match(msg,/已保存/)
  const result=await page.evaluate(async()=>{
    const f=await (await root.getFileHandle('bands.png')).getFile(),bmp=await createImageBitmap(f)
    const c=new OffscreenCanvas(2,5000),ctx=c.getContext('2d')
    ctx.drawImage(bmp,2499,0,2,5000,0,0,2,5000)
    const d=ctx.getImageData(0,0,2,5000).data
    let errors=0
    for(let i=0;i<d.length;i+=8)if(d[i]!==255||d[i+2]||d[i+4]||d[i+6]!==255||d[i+3]!==255||d[i+7]!==255)errors++
    const size=[bmp.width,bmp.height,errors];bmp.close();return size
  })
  assert.deepEqual(result,[5000,5000,0])
  console.log('PASS direct 25 MP, all 5000 rows',msg)
  // Make the sink slow enough for deterministic cancellation after its first write.
  await page.evaluate(async()=>{
    window.originalPicker=window.showSaveFilePicker
    window.showSaveFilePicker=async()=>({async createWritable(){
      const file=await root.getFileHandle('cancel.png',{create:true})
      const before=await file.createWritable()
      await before.write('original');await before.close()
      const target=await file.createWritable()
      return {
        async write(part){await target.write(part);window.writing=true;await new Promise(r=>setTimeout(r,500))},
        async abort(){await target.abort();window.aborted=true},
        close:()=>target.close()
      }
    }})
  })
  await page.click('#disk')
  await page.waitForFunction(()=>window.writing)
  await page.click('#stop')
  await page.waitForFunction(()=>window.aborted)
  assert.equal(await page.evaluate(async()=>{
    window.showSaveFilePicker=window.originalPicker
    return (await (await root.getFileHandle('cancel.png')).getFile()).text()
  }),'original')
  console.log('PASS cancellation preserves destination')
  await load('second.eps',eps);await ready()
  await page.click('#pairMode');await ready();assert(await page.isVisible('#pair'))
  await page.click('#readMode');await ready();assert(!await page.isVisible('#pair'))
  await page.selectOption('#dpi','300')
  await page.selectOption('#format','tif')
  await page.evaluate(()=>document.querySelector('#outdir').click())
  await page.waitForFunction(()=>document.querySelector('#batch').textContent.includes('目录'))
  await page.click('#batch')
  await page.waitForFunction(()=>document.querySelector('#stop').hidden)
  const sizes=await page.evaluate(async()=>{
    const out=[]
    for await(const [name,h] of root.entries())if(name.endsWith('.tif'))out.push((await h.getFile()).size)
    return out
  })
  assert.equal(sizes.length,2)
  assert(sizes.every(n=>n>18000000))
  console.log('PASS compare and batch directory TIFF',sizes)
  for(const width of [1440,1040,820,390]){
    await page.setViewportSize({width,height:800})
    const overflow=await page.evaluate(()=>document.body.scrollWidth-innerWidth)
    assert.equal(overflow,0)
  }
  console.log('PASS narrow and wide layouts')
}).catch(e=>{console.error(e);process.exitCode=1})
