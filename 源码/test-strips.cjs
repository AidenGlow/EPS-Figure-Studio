// SPDX-License-Identifier: AGPL-3.0-only
// Exercise the actual export worker, reopen all outputs, compare across seams.
const web=require('./test-viewport.cjs')
const assert=require('node:assert/strict')
web(async({page})=>{
  const rows=await page.evaluate(async()=>{

    const input=new OffscreenCanvas(2401,1783),ctx=input.getContext('2d')
    for(let y=0;y<input.height;y++){ctx.fillStyle='rgba('+(y%256)+',40,160,'+(y%255)/255+')';ctx.fillRect(0,y,input.width,1)}
    const png=new File([await input.convertToBlob()],'test.png')
    const eps=new File(['%!PS-Adobe-3.0 EPSF-3.0\n%%BoundingBox: 0 0 600 520\n%%EndComments\n2 setlinewidth 0 0 moveto 600 520 lineto stroke /Helvetica findfont 68 scalefont setfont 20 240 moveto (Across strips) show showpage\n'],'test.eps')
    async function exportFile(file,fmt,alpha,stream){
      const worker=new Worker('./worker.js',{type:'module'})
      try{
        const parts=[]
        return await new Promise((resolve,reject)=>{
          worker.onerror=e=>reject(Error(e.message))
          worker.onmessage=({data:d})=>{
            if(d.error)return reject(Error(d.error))
            if(d.part){parts.push(d.part);worker.postMessage(true);return}
            if(d.bytes||d.stats)resolve({blob:d.blob||new Blob(d.bytes?[d.bytes]:parts),stats:d.stats})
          }
          worker.postMessage({file,fmt,dpi:300,opts:{alpha,stream}})
        })
      }finally{worker.terminate()}
    }
    async function decode(blob,fmt){
      const worker=new Worker('./worker.js',{type:'module'})
      const bitmap=await new Promise((resolve,reject)=>{
        worker.onmessage=({data:d})=>{if(d.error)reject(Error(d.error));if(d.bitmap)resolve(d.bitmap)}
        worker.postMessage({file:new File([blob],'result.'+fmt),dpi:300,opts:{thumb:true,budget:8e6}})
      }).finally(()=>worker.terminate())
      const canvas=new OffscreenCanvas(bitmap.width,bitmap.height),c=canvas.getContext('2d')
      c.drawImage(bitmap,0,0);bitmap.close()
      return c.getImageData(0,0,canvas.width,canvas.height).data
    }
    const result=[]
    for(const f of [png,eps])for(const fmt of ['png','tif'])for(const alpha of [true,false]){
      const base=await exportFile(f,fmt,alpha,false),strip=await exportFile(f,fmt,alpha,alpha?'disk':'blob')
      const a=await decode(base.blob,fmt),b=await decode(strip.blob,fmt)
      let errors=0,max=0
      for(let i=0;i<a.length;i++)if(a[i]!==b[i]){errors++;max=Math.max(max,Math.abs(a[i]-b[i]))}
      result.push([f.name,fmt,alpha,strip.stats,errors,max,a.length,b.length])
    }
    return result
  })
  console.log(rows)
  for(const [,,,stats,errors,,len,size] of rows){assert(stats.bands>1);assert.equal(len,size);assert.equal(errors,0)}
}).catch(e=>{console.error(e);process.exitCode=1})
