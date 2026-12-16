import {assess,csvRow} from './audit.js'
import {alternative,exactFace} from './eps-fonts.js'
import {DetailLayer} from './viewport.js'
// SPDX-License-Identifier: AGPL-3.0-only
import {settings,offline,limits,read,write,PreviewCache} from './session.js'
import {svgPDF,metafile} from './bridge.js'
import {encode} from './encode.js'
import {language} from './language.js'
import {formats,ext,dimensions,previewScale,marks,full,layout} from './graphics.js'
const $=id=>document.getElementById(id)
const view=$('view'), image=$('image'), overlay=$('marks'), mode=$('mode'), compare=$('compare')
const documents=new Map(),paths=new WeakMap()
const substitutions=new WeakMap()
const recoveryInfo=new WeakMap(),approvedFonts=new WeakMap()
let repaired=new WeakMap()
let fontFiles=[],fontIndex=0,matching=false
let pdfBytes=0,latest=null
function release(){
  documents.clear();pdfBytes=0;latest=null;cache.clear()
}
function remember(input,blob,replacements,info){
  if(!input||documents.has(input)||limits().low||ext(input)!=='eps'||blob.size>16*1048576)return
  while(documents.size>=4||pdfBytes+blob.size>16*1048576){
    const key=documents.keys().next().value
    pdfBytes-=documents.get(key).size;documents.delete(key)
  }
  const pdf=new File([blob],'render.pdf',{type:'application/pdf'})
  if(replacements?.length)substitutions.set(pdf,replacements)
  if(info)recoveryInfo.set(pdf,info)
  documents.set(input,pdf);pdfBytes+=blob.size
}
const entries=[], urls=new Set(),cache=new PreviewCache(),handles=new WeakMap()
let edits=[],state={},serial=0,background,autoTimer,where=-1,failed=[],directory=null,detailDpi=150
const checked=id=>$(id).checked
const number=(id,base=0)=>$(id).value===''?base:Number($(id).value)
const item=()=>entries[current]
let current=0,page=0,meta=null,task=null,toast,drag,scale=1,x=0,y=0,autoFit=true
const file=()=>entries[current]?.file
const ref=()=>entries[Number(compare.value)]?.file
function tileable(){
  return file()&&['eps','pdf'].includes(ext(file()))&&!ref()
}
const detail=new DetailLayer($('tiles'),$('detailStatus'),()=>{
  if(!meta||task||!tileable()||!meta.vector)return
  const original=file()
  return {x,y,w:image.width*scale,h:image.height*scale,vw:view.clientWidth,vh:view.clientHeight,
    low:limits().low,base:image.width*72/meta.w,ptW:meta.w,ptH:meta.h,cap:number('resolution'),visual:visual(),
    source:{file:documents.get(original)||original,index:page,epsMode:$('epsMode').value,fontFiles,
      approved:approvedFonts.get(original),epsInfo:repaired.get(original)||recoveryInfo.get(documents.get(original))}}
},(...args)=>trAudit(...args))
const clamp=n=>Math.min(1,Math.max(0,n))
const mm=pt=>(pt*25.4/72).toFixed(2)
const error=s=>{throw new Error(s)}
const tick=() => new Promise(r=>setTimeout(r,0))
const dpiOptions=[72,96,150,300,600,1200]
for(const format of formats) {
  $('format').add(new Option(format,format.toLowerCase()))
  const tag=document.createElement('span')
  tag.textContent=format
  $('formats').append(tag)
}
$('format').value='png'
for(const key of ['dpi','resolution']) {
  for(const dpi of dpiOptions) $(key).add(new Option(dpi+' DPI',dpi))
  $(key).value=key==='dpi'?300:150
}
$('privacy').onclick=$('about').onclick=()=>$('help').showModal()
$('close').onclick=()=>$('help').close()
$('resolution').add(new Option('自动','0'),0)
$('resolution').value='0'
const launch=new URLSearchParams(location.hash.slice(1))
const outputFormat=launch.get('format')
if(['png','jpg','pdf','svg','tiff'].includes(outputFormat)){
  $('format').value=outputFormat
  const dpi=Number(launch.get('dpi')),width=Number(launch.get('width'))
  if(dpiOptions.includes(dpi))$('dpi').value=dpi
  if(width>=0.1&&width<=2000)$('width').value=width
  $('preset').textContent='→ '+outputFormat.toUpperCase()+
    (['pdf','svg'].includes(outputFormat)?'':' · '+$('dpi').value+' DPI')+
    ($('width').value?' · '+$('width').value+' mm':'')
}
$('share').onclick=async()=>{
  const url=new URL('./',location.href)
  if(document.documentElement.lang==='en')url.hash='lang=en'
  try{
    await navigator.clipboard.writeText(url.href)
    $('shared').textContent='链接已复制'
  }catch{$('shared').textContent=url.href}
}
settings();offline()
function message(text='',busy=false) {
  clearTimeout(toast)
  $('status').textContent=text
  $('notice').hidden=!text
  $('stop').hidden=!busy
  if(text&&!busy) toast=setTimeout(()=>message(),6500)
}
function controls(){
  $('matchFonts').disabled=!!task||matching
  $('alternatives').disabled=!!task||matching
  $('epsMode').disabled=!!task
  $('chooseFonts').disabled=!!task
  $('clearFonts').disabled=!!task||(!fontFiles.length&&!entries.some(e=>approvedFonts.has(e.file)))
  for(const key of ['readMode','markMode','pairMode','actual','disk','topSave','turn','flip','vertical','submit','save','copy','fit','minus','plus','mode']) $(key).disabled=!meta||!!task
  $('copy').disabled ||= !navigator.clipboard?.write || !window.ClipboardItem
  $('retry').disabled=!!task||!failed.length
  $('bar').hidden=!entries.length
  $('auditCsv').disabled=!!task||!limitsAudit()
  $('batch').disabled=!!task||entries.length<2
  $('batchHint').hidden=entries.length<2
  $('prev').disabled=!!task||page<1
  $('next').disabled=!!task||!meta||page+1>=meta.pages
  $('undo').disabled=!!task||!edits.length
  compare.disabled=entries.length<2
  $('page').textContent=(page+1)+' / '+(meta?.pages||'–')
}
function cancel() {
  detail.reset()
  background?.abort();clearTimeout(autoTimer)
  const old=task
  task=null
  old?.abort()
  if(old&&!meta&&!$('paper').hidden)blank()
  drag=null
  message()
  controls()
}
$('stop').onclick=()=>{cancel();message('已取消，可点击文件重新预览')}
async function action(label,fn) {
  cancel()
  const ctrl=task=new AbortController()
  controls();message(label,true)
  let timer
  const active=()=>{
    clearTimeout(timer)
    timer=setTimeout(()=>{if(task===ctrl){cancel();message('任务超时，请尝试较小的文件或降低 DPI')}},180000)
  }
  ctrl.signal.addEventListener('progress',active)
  active()
  try {
    const msg=await fn(ctrl.signal)
    if(task===ctrl) message(msg)
  } catch(e) {
    if(task===ctrl) message(e.name==='AbortError'?'已取消':'处理失败 · '+(e.message||'请检查文件格式').slice(0,200))
  } finally {
    clearTimeout(timer)
    ctrl.signal.removeEventListener('progress',active)
    if(task===ctrl){task=null;controls();thumbnails();if(meta&&tileable())detail.schedule()}
  }
}
function localURL(blob) {
  const url=URL.createObjectURL(blob)
  urls.add(url);return url
}
function revoke(url){URL.revokeObjectURL(url);urls.delete(url)}
// SVG is decoded in image mode only. Never attach user markup to the DOM.
async function decodeSVG(file,dpi,preview,signal,audit=false) {
  if(file?.physical)return {bitmap:await createImageBitmap(file),meta:file.physical}
  if(!file||ext(file)!=='svg')return
  const url=localURL(new Blob([file],{type:'image/svg+xml'})), img=new Image()
  const abort=()=>img.removeAttribute('src')
  signal.addEventListener('abort',abort,{once:true})
  try {
    img.src=url
    await img.decode()
    signal.throwIfAborted()
    const meta={vector:true,w:img.naturalWidth*.75,h:img.naturalHeight*.75,pages:1}
    // naturalWidth rounds CSS pixels. Recover precise page units where provided.
    const header=await file.slice(0,16384).text()
    const root=header.match(/<svg\b[^>]*>/i)?.[0]||''
    const unit={pt:1,mm:72/25.4,cm:72/2.54,in:72,px:.75}
    for(const [,key,val,dim] of root.matchAll(/\s(width|height)\s*=\s*["']([\d.]+)(pt|mm|cm|in|px)["']/g)){
      const value=Number(val)*unit[dim]
      if(value>0&&Math.abs(value-meta[key[0]])<1)meta[key[0]]=value
    }
    signal.throwIfAborted()
    const [w,h]=dimensions(meta,dpi)
    const factor=preview?Math.max(previewScale(w,h),audit?Math.min(360/dpi,1800/Math.max(w,h)):0):1
    if(!preview&&(w*h>limits().cap||Math.max(w,h)>16384))error('SVG 整页过大，请降低 DPI')
    const canvas=document.createElement('canvas')
    canvas.width=Math.max(1,Math.floor(w*factor));canvas.height=Math.max(1,Math.floor(h*factor))
    canvas.getContext('2d').drawImage(img,0,0,canvas.width,canvas.height)
    return {bitmap:await createImageBitmap(canvas),meta}
  } finally {
    signal.removeEventListener('abort',abort);abort();revoke(url)
  }
}
async function job(opts,signal,prefix='',sink=null) {
  signal.throwIfAborted()
  opts.opts??={}
  const sourceFile=opts.file
  opts.approved=approvedFonts.get(opts.file)
  opts.refApproved=approvedFonts.get(opts.ref)
  opts.epsInfo??=repaired.get(opts.file)
  opts.refInfo=repaired.get(opts.ref)
  opts.epsMode=$('epsMode').value
  const outline=opts.epsMode==='outline'&&['pdf','eps','epsi','epsf','svg'].includes(opts.fmt)
  async function prepare(f){
    if(!outline&&!opts.epsInfo?.checkBlank&&documents.has(f))return documents.get(f)
    if(!f)return
    if(['wmf','emf'].includes(ext(f)))return metafile(f)
    if(ext(f)==='svg'&&['eps','epsf','epsi','pdf','svg'].includes(opts.fmt)&&!opts.ref&&!opts.shapes?.length&&(!opts.opts.vision||opts.opts.vision==='original'))
      return svgPDF(f)
    return f
  }
  opts.file=await prepare(opts.file)
  const originalRef=opts.ref
  opts.ref=await prepare(originalRef)
  if(originalRef&&opts.ref!==originalRef)opts.refInfo=recoveryInfo.get(opts.ref)
  if(sourceFile&&documents.get(sourceFile)===opts.file){
    opts.opts={...opts.opts,epsPage:true}
    opts.cachedSubstitutions=substitutions.get(opts.file)
    opts.epsInfo=recoveryInfo.get(opts.file)
  }
  if([opts.file,opts.ref].some(f=>f&&ext(f)==='eps'))opts.fontFiles=fontFiles
  signal.throwIfAborted()
  opts.svg=await decodeSVG(opts.file,opts.dpi,!opts.fmt,signal,!opts.fmt&&!opts.opts.thumb)
  opts.refSvg=await decodeSVG(opts.ref,opts.dpi,!opts.fmt,signal)
  signal.throwIfAborted()
  const worker=new Worker('./worker.js',{type:'module'})
  let abort,timer
  try {
    return await new Promise((resolve,reject)=>{
      abort=()=>reject(signal.reason)
      signal.addEventListener('abort',abort,{once:true})
      const watchdog=()=>{
        clearTimeout(timer)
        timer=setTimeout(()=>reject(Error('处理超时，请检查文件或网络')),60000)
      }
      watchdog()
      worker.onerror=e=>reject(Error(e.message||'渲染组件加载失败，请刷新页面'))
      worker.onmessage=({data})=>{
        if(data.part){
          watchdog()
          sink.write(data.part).then(()=>{if(!signal.aborted)worker.postMessage(true)},reject)
          return
        }
        if(data.overview){
          const b=data.overview
          try{
            if(!signal.aborted&&!meta&&opts.quickPreview){
              image.width=b.width;image.height=b.height
              image.getContext('2d').drawImage(b,0,0)
              const factor=Math.max(.01,Math.min((view.clientWidth-36)/b.width,(view.clientHeight-36)/b.height))
              Object.assign($('paper').style,{width:b.width+'px',height:b.height+'px',
                transform:'translate('+((view.clientWidth-b.width*factor)/2)+'px,'+((view.clientHeight-b.height*factor)/2)+'px) scale('+factor+')'})
              $('paper').hidden=false
              $('hint').textContent=trAudit('正在细化预览…','Refining preview…')
            }
          }finally{b.close()}
          return
        }
        if(data.engine){watchdog();signal.dispatchEvent(new Event('progress'))}
        if(data.pdf){
          if(!signal.aborted&&!opts.ref&&!opts.epsInfo?.checkBlank)remember(sourceFile,data.pdf,data.substitutions,data.epsInfo)
          return
        }
        if(data.text){if(!opts.opts.thumb&&!opts.opts.quiet)message(prefix+data.text,true)}
        else if(data.error) reject(Error(data.error))
        else resolve(data)
      }
      const transfers=[opts.svg?.bitmap,opts.refSvg?.bitmap].filter(Boolean)
      if(opts.zip) transfers.push(...Object.values(opts.zip).map(b=>b.buffer))
      worker.postMessage(opts,transfers)
    })
  } finally {
    worker.terminate();clearTimeout(timer);signal.removeEventListener('abort',abort)
  }
}
function closeEntry(i){
  if(entries.length===1)return reset()
  const active=item(),reference=entries[Number(compare.value)],busy=!!task
  cancel()
  const [removed]=entries.splice(i,1)
  release();failed=[]
  if(removed===active){
    const next=Math.min(i,entries.length-1)
    return select(next,entries[next].page||0)
  }
  current=entries.indexOf(active)
  list(false,reference)
  if(reference===removed)where=-1
  controls()
  if(busy||reference===removed)preview('',true,reference===removed)
  else{thumbnails();if(meta&&tileable())detail.schedule()}
}
function closeButton(i,file){
  const button=document.createElement('button')
  button.type='button';button.className='file-close'
  button.textContent='×';button.title='关闭'
  button.setAttribute('aria-label','关闭 '+file.name)
  button.onclick=()=>closeEntry(i)
  return button
}
let listedIds=[],listedIndex=-1
function highlightEntry(i,active){
  const row=$('list').children[i],pick=$('tabs').children[i].firstElementChild
  row.classList.toggle('active',active)
  pick.classList.toggle('active',active)
  row.firstElementChild.setAttribute('aria-current',String(active))
  pick.setAttribute('aria-current',String(active))
}
function rebuildFiles(){
  const tabs=document.createDocumentFragment(),rows=document.createDocumentFragment()
  entries.forEach(({file,thumb},i)=>{
    const button=document.createElement('button'), text=document.createElement('span')
    button.title=text.textContent=file.name
    button.onclick=()=>select(i,entries[i].page||0)
    const row=document.createElement('div')
    row.className='file-row';row.classList.toggle('active',i===current)
    button.className='file-open';button.setAttribute('aria-current',String(i===current))
    const icon=document.createElement(thumb?'img':'b')
    if(thumb){icon.src=thumb;icon.alt=''}
    else icon.textContent=ext(file).toUpperCase()
    button.append(icon,text)
    row.append(button,closeButton(i,file))
    rows.append(row)
    const tab=document.createElement('div'),pick=document.createElement('button')
    pick.textContent=pick.title=file.name;pick.classList.toggle('active',current===i)
    pick.onclick=()=>select(i,entries[i].page||0)
    pick.setAttribute('aria-current',String(i===current))
    tab.append(pick,closeButton(i,file));tabs.append(tab)
  })
  $('tabs').replaceChildren(tabs)
  $('list').replaceChildren(rows)
}
function list(reveal=true,reference=null) {
  $('bar').hidden=$('tasks').hidden=!entries.length
  if(!entries.length)delete $('work').dataset.manual
  if(!$('work').dataset.manual&&$('dock').value!=='left')
    $('work').classList.toggle('fold',innerWidth<=1000&&entries.length===1)
  compare.hidden=entries.length<2
  if(!entries.length){focusView(false);foldPanels(false)}
  $('count').textContent=entries.length
  $('work').hidden=!entries.length;$('start').hidden=!!entries.length
  // Reuse decoded thumbnails, keyboard focus and scroll positions on page/tab switches.
  const changed=listedIds.length!==entries.length||entries.some((entry,i)=>entry.id!==listedIds[i])
  if(changed){
    rebuildFiles()
    listedIds=entries.map(entry=>entry.id)
  }else if(entries.length&&current!==listedIndex){
    highlightEntry(listedIndex,false)
    highlightEntry(current,true)
  }
  if(changed||current!==listedIndex){
    const choices=document.createDocumentFragment()
    choices.append(new Option('差异对比','-1'))
    entries.forEach(({file},i)=>{if(i!==current)choices.append(new Option('对比 · '+file.name,i))})
    compare.replaceChildren(choices)
  }
  listedIndex=current
  compare.selectedIndex=0
  if(reference)compare.value=String(entries.indexOf(reference))
  if(!reveal)return
  $('tabs').children[current]?.scrollIntoView({block:'nearest',inline:'nearest'})
  $('list').children[current]?.scrollIntoView({block:'nearest',inline:'nearest'})
}
function reset() {
  cancel()
  entries.length=edits.length=0
  release();failed=[];directory=null;state={}
  $('progress').replaceChildren();$('annotation').value='';$('outdir').textContent='选择输出目录'
  $('report').classList.remove('floating');$('glass').hidden=true
  for(const url of urls)revoke(url)
  current=page=0
  blank();list()
  $('batch').textContent='批量导出 ZIP';$('vision').value='original'
  $('name').textContent=$('status').textContent=$('hint').textContent=''
}
$('clear').onclick=reset
window.addEventListener('pagehide',reset)
function blank(){
  detail.reset()
  meta=null;focusMark=null;showRisk=false;refreshAudit()
  $('findings').replaceChildren()
  $('paper').hidden=true
  image.width=overlay.width=1;image.height=overlay.height=1
  $('info').replaceChildren()
  $('estimate').textContent=$('details').textContent=''
  controls()
}
function fileLimit(f){
  return (ext(f)==='eps'&&!limits().low?96:50)*1048576
}
function add(files){
  const start=entries.length
  for(const f of files){
    if(entries.length===40)break
    if(!f.name.includes('.')||!formats.some(fmt=>fmt.toLowerCase()===ext(f))||f.size>fileLimit(f))continue
    if(!checked('recursive')&&(paths.get(f)||f.webkitRelativePath)?.split('/').length>2)continue
    entries.push({file:f,id:++serial,handle:handles.get(f),pages:new Map()})
  }
  const count=entries.length-start
  if(!count)return message(trAudit('未添加图片，请检查格式、大小和数量（最多 40 个）。','No files added. Check format, size and count (40 max).')+
    (limits().low?' 50 MiB':trAudit(' EPS 96 MiB，其他 50 MiB',' EPS 96 MiB, others 50 MiB')))
  failed=[]
  select(start,0,count<files.length?'已跳过 '+(files.length-count)+' 个不支持或超限的文件':'')
}
for(const [cls,id] of [['open','files'],['folders','folder']]){
  document.querySelectorAll('.'+cls).forEach(b=>b.onclick=()=>$(id).click())
  $(id).onchange=e=>{add([...e.target.files].sort((a,b)=>a.name.localeCompare(b.name,undefined,{numeric:true})));e.target.value=''}
}
window.ondragover=e=>{e.preventDefault();document.body.classList.add('drag')}
window.ondragleave=e=>{if(!e.relatedTarget)document.body.classList.remove('drag')}
window.ondrop=async e=>{
  e.preventDefault();document.body.classList.remove('drag')
  const plain=[...e.dataTransfer.files],roots=[...e.dataTransfer.items].map(i=>i.webkitGetAsEntry?.()).filter(Boolean)
  if(!roots.some(r=>r.isDirectory))return add(plain)
  const files=[]
  async function visit(entry,depth){
    if(files.length>=40||depth>24)return
    if(entry.isFile){
      if(!formats.some(f=>f.toLowerCase()===ext(entry)))return
      const file=await new Promise((resolve,reject)=>entry.file(resolve,reject))
      paths.set(file,entry.fullPath.replace(/^\/+/,''));files.push(file)
    }else if(!depth||checked('recursive')){
      const reader=entry.createReader()
      while(files.length<40){
        const children=await new Promise((resolve,reject)=>reader.readEntries(resolve,reject))
        if(!children.length)break
        for(const child of children)await visit(child,depth+1)
      }
    }
  }
  try{
    for(const root of roots)await visit(root,0)
    add(files.sort((a,b)=>a.name.localeCompare(b.name,undefined,{numeric:true})))
  }catch{message('无法读取拖入目录，请使用打开文件夹')}
}
$('sample').onclick=()=>action('打开示例…',async signal=>{
  const r=await fetch('./sample.eps',{signal})
  if(!r.ok)error('示例暂时无法访问')
  const data=await r.blob()
  signal.throwIfAborted()
  add([new File([data],'频率响应.eps')])
})
function select(i,p=0,msg='') {
  current=i;page=p;item().page=p;mode.value='pan'
  if(!item().pages.has(page))item().pages.set(page,{edits:[],angle:0,fx:false,fy:false})
  state=item().pages.get(page);edits=state.edits
  detailDpi=150;where=-1
  list();preview(msg)
}
$('prev').onclick=()=>select(current,page-1)
$('next').onclick=()=>select(current,page+1)
$('resolution').onchange=()=>{detailDpi=150;preview()}
compare.onchange=()=>{where=-1;preview()}
function optionsForExport(){
  return {width:number('width'),pad:number('pad'),quality:Math.max(1,Math.min(100,number('quality',95))),
    precision:checked('precision'),trim:checked('trim'),alpha:checked('alpha'),lossless:checked('lossless'),cap:limits().cap}
}
function visual(){
  return {angle:state.angle,fx:state.fx,fy:state.fy,vision:$('vision').value,
    threshold:number('tolerance'),equal:checked('equal'),highlight:checked('diff'),mix:number('blend')/100}
}
function preview(msg='',preserve=false,invalidate=false) {
  const target=item(),reference=ref(),old=image.width
  if(!target)return
  clearTimeout(blendTimer);glass.hidden=true
  const dpi=number('resolution')||detailDpi
  const opts={...visual(),budget:tileable()?(limits().low?700000:1300000):limits().budget}
  const key=JSON.stringify([target.id,page,dpi,entries[number('compare')]?.id,opts])
  const cached=cache.get(key)
  $('pair').hidden=!reference
  // Retain zoom independently from the pixels of a superseded source.
  $('hint').classList.remove('idle')
  if(invalidate||!preserve||!meta){blank();$('hint').textContent='正在打开图片…'}
  $('name').textContent=file().name
  return action('本地渲染中…',async signal=>{
    try{
      const original=file()
      const quickPreview=!!(tileable()&&!meta&&!opts.angle&&!opts.fx&&!opts.fy&&opts.vision==='original')
      let result=cached||await job({file:original,index:page,dpi,ref:reference,opts,quickPreview},signal)
      if(!cached&&!signal.aborted&&!reference&&ext(original)==='eps'&&result.meta.blank&&result.meta.declared&&!repaired.has(original)){
        // The first worker is gone. Only accept a second render if its ink
        // was entirely outside the declared box and it is now visible.
        try{
          const retry=await job({file:original,dpi,opts,epsInfo:{checkBlank:result.meta.declared}},signal)
          if(!signal.aborted&&!retry.meta.blank&&retry.meta.autoBox){
            result.bitmap.close();result=retry
            repaired.set(original,{autoRecovered:true,autoBox:retry.meta.autoBox})
            if(documents.has(original)){pdfBytes-=documents.get(original).size;documents.delete(original)}
            target.thumb=null;latest=null;cache.clear()
          }else retry.bitmap.close()
        }catch{/* Keep the original preview and diagnostic on a failed probe. */}
      }
      if(signal.aborted){if(!cached)result.bitmap.close();return}
      const b=result.bitmap
      meta=result.meta;focusMark=null;fontIndex=0;refreshAudit()
      image.width=overlay.width=b.width;image.height=overlay.height=b.height
      image.getContext('2d').drawImage(b,0,0)
      if(!cached&&!cache.put(key,result))b.close()
      if(!reference&&!page&&!target.thumb)setThumb(target,image)
      $('paper').hidden=false
      if(preserve&&!autoFit){scale*=old/image.width;transform()}else fit()
      report();paint()
      $('where').textContent=meta.boxes?.length||0
      return msg
    } finally {
      if(!signal.aborted&&!meta){blank();$('hint').textContent='未生成预览，点击文件可重试'}
    }
  })
}
function setThumb(entry,b){
  const t=document.createElement('canvas');t.width=96;t.height=72
  const ratio=Math.min(96/b.width,72/b.height),w=b.width*ratio,h=b.height*ratio
  t.getContext('2d').drawImage(b,(96-w)/2,(72-h)/2,w,h)
  entry.thumb=t.toDataURL()
  const img=new Image();img.src=entry.thumb;img.alt=''
  $('list').children[entries.indexOf(entry)]?.querySelector('.file-open > :first-child')?.replaceWith(img)
}
async function thumbnails(){
  background?.abort()
  if(task||$('work').matches('.fold,.panelsOff')||document.body.classList.contains('focused')||document.hidden)return
  const ctrl=background=new AbortController()
  for(const entry of entries){
    if(entry.thumb||entry.broken)continue
    try{
      await new Promise(r=>setTimeout(r,120))
      if(ctrl.signal.aborted)return
      const {bitmap}=await job({file:entry.file,dpi:24,opts:{thumb:true,budget:24000}},ctrl.signal)
      if(!ctrl.signal.aborted)setThumb(entry,bitmap)
      bitmap.close()
    }catch{if(ctrl.signal.aborted)return;entry.broken=true}
  }
}
let auditResult=null,focusMark=null,showRisk=false
const trAudit=(zh,en)=>document.documentElement.lang==='en'?en:zh
function limitsAudit(){
  const fields=['column','minPt','minLine','minDpi']
  return fields.every(id=>$(id).value!==''&&$(id).validity.valid)?fields.map(number):null
}
function refreshAudit(){
  const a=meta?.audit,settings=limitsAudit()
  $('audit').hidden=!entries.length
  auditResult=a&&settings?assess(a,...settings):null
  $('auditCsv').disabled=!!task||!settings
  $('risk').disabled=!auditResult
  $('locate').disabled=!auditResult?.first
  $('locateFont').hidden=!meta?.fontRegions?.length
  $('risk').setAttribute('aria-pressed',String(showRisk))
  $('risk').textContent=showRisk?trAudit('取消高亮','Hide risks'):trAudit('高亮风险','Highlight')
  const box=$('auditResult'),r=auditResult
  if(!r){box.textContent=settings?'':trAudit('请核对栏宽及期刊阈值','Check width and limits');return}
  const value=(n,est)=>n==null?trAudit('未检出','Unknown'):(est?trAudit('估算 ','Est. '):'')+n.toFixed(2)+' pt'
  box.textContent=[
    trAudit('最小字号 ','Smallest ')+value(r.size,a.estimatedText)+' · '+trAudit('红框 ','Red ')+r.small.length,
    trAudit('最细线宽 ','Thinnest ')+value(r.stroke,a.estimatedLine)+' · '+trAudit('橙框 ','Orange ')+r.fine.length,
    r.density==null?trAudit('位图 DPI 未知或不适用','Raster DPI unknown or N/A'):(r.low?'⚠ ':'')+Math.round(r.density)+' DPI',
    (r.reviewSize?trAudit('字号估值接近阈值，请复核。','Font estimate near limit. '):'')+(a.partial?trAudit('仅部分区域。','Partial. '):'')+trAudit('估算及未检出项请人工复核','Verify estimates and unknowns')
  ].join('\n')
}
function paintAudit(ctx){
  if(!auditResult||$('report').hidden||(!focusMark&&!showRisk))return
  ctx.save()
  const pad=Math.max(2,2/scale)
  ctx.lineWidth=Math.max(1.2,pad*.8)
  function rect([l,t,w,h],color){
    ctx.strokeStyle=color;ctx.fillStyle=color+'20'
    const box=[l*image.width-pad,t*image.height-pad,w*image.width+2*pad,h*image.height+2*pad]
    ctx.fillRect(...box);ctx.strokeRect(...box)
  }
  if(showRisk){
    auditResult.fine.forEach(r=>rect(r,'#ed8000'))
    auditResult.small.forEach(r=>rect(r,'#ed154c'))
  }
  if(focusMark)rect(focusMark,'#0096bb')
  ctx.restore()
}
$('risk').onclick=()=>{focusMark=null;showRisk=!showRisk;refreshAudit();paint()}
$('locate').onclick=()=>focusAudit(auditResult.first)
$('locateFont').onclick=()=>focusAudit(meta.fontRegions[fontIndex++%meta.fontRegions.length])
function focusAudit(mark){
  focusMark=mark
  const [l,t,w,h]=focusMark
  autoFit=false
  scale=Math.max(scale,Math.min(16,view.clientWidth*.75/(Math.max(.01,w)*image.width),view.clientHeight*.35/(Math.max(.01,h)*image.height)))
  x=view.clientWidth/2-(l+w/2)*image.width*scale
  y=view.clientHeight/2-(t+h/2)*image.height*scale
  transform();paint()
}
for(const b of document.querySelectorAll('[data-column]'))b.onclick=()=>{$('column').value=b.dataset.column;refreshAudit();paint()}
for(const id of ['column','minDpi','minLine','minPt'])$(id).addEventListener('input',()=>{refreshAudit();paint()})
$('auditCsv').onclick=()=>{
  const settings=limitsAudit(),files=entries.map(e=>e.file)
  if(!settings||!files.length||task)return
  const label=trAudit('批量体检 · 首页','Batch checks · first page')
  action(label,async signal=>{
    const rows=[csvRow(['File','Page','Width_mm','Min_pt','Min_line_pt','Min_DPI','Smallest_pt','Text_method','Thinnest_pt','Line_method','Effective_DPI','Small_regions','Thin_regions','Low_DPI','Partial','Error'])]
    const fmt=n=>n==null?'':n.toFixed(3)
    for(const [i,file] of files.entries()){
      signal.throwIfAborted()
      signal.dispatchEvent(new Event('progress'))
      message(label+' '+(i+1)+' / '+files.length,true)
      try{
        const {meta:m}=await job({file,index:0,dpi:360,opts:{auditOnly:true,budget:2.6e6,quiet:true}},signal)
        const a=m.audit,r=assess(a,...settings)
        const method=(n,est)=>n==null?'unknown':est?'estimate':'object'
        rows.push(csvRow([file.name,1,...settings,fmt(r.size),method(r.size,a.estimatedText),fmt(r.stroke),method(r.stroke,a.estimatedLine),fmt(r.density),r.small.length,r.fine.length,r.density==null?'':r.low,a.partial,'']))
      }catch(e){
        signal.throwIfAborted()
        rows.push(csvRow([file.name,1,...settings,...Array(9).fill(''),e.message]))
      }
    }
    signal.throwIfAborted()
    download(new TextEncoder().encode('\uFEFF'+rows.join('\r\n')),'figure-audit.csv')
    return label+' · CSV'
  })
}
function report() {
  if(!meta)return
  $('info').replaceChildren()
  const {w,h,vector,images,small,fonts,res,previewDpi,diff}=meta
  const row=(title,value)=>{
    const dt=document.createElement('dt'),dd=document.createElement('dd')
    dt.textContent=title;dd.textContent=value;$('info').append(dt,dd)
  }
  row('文件',ext(file()).toUpperCase()+' · '+(file().size/1024).toFixed(1)+' KiB')
  row(diff!=null?trAudit('比较画布','Comparison grid'):vector?'页面尺寸':'原始像素',vector?mm(w)+' × '+mm(h)+' mm':w+' × '+h+' px')
  if(previewDpi)row('实际预览',previewDpi.toFixed(1)+' DPI')
  if(images!=null)row('位图对象',String(images)+trAudit(' 个',''))
  if(Number.isFinite(res))row('最低位图分辨率','约 '+Math.round(res)+' DPI')
  if(Number.isFinite(small))row(trAudit('对象最小字号','Min object font'),'约 '+small.toFixed(1)+' pt')
  if(fonts)row('解析字体',fonts)
  if(meta.renderHint)row('渲染提示',meta.renderHint)
  if(meta.autoRecovered)row('渲染提示',trAudit('EPS 边界缺失或内容在画布外，已自动重算，请核对留白。','Missing or misplaced EPS bounds recovered. Check margins.'))
  if(meta.protectedOrigin)row('渲染提示',trAudit('已保留 EPS 重置坐标前的画布原点。','Preserved EPS origin across coordinate reset.'))
  if(meta.substitutions?.some(s=>/math|symbol|stix|mt-?extra|^cm(?:sy|mi|ex|r|bx)|euler|msam|msbm/i.test(s.split(' → ')[0])))
    row('渲染提示',trAudit('公式字体已被替换，请先匹配原字体并核对符号和上下标，再转曲或投稿。','Math font substituted. Match the original and check symbols and scripts before outlining or submission.'))
  if(meta.substitutions?.length)row('EPS 字体替换',meta.substitutions.join(' · ')+trAudit('（请核对公式，可在设置中补充字体）',' (Check equations. Add fonts in Settings.)'))
  if(meta.colors)row('色彩',meta.colors+(meta.depth?' · '+meta.depth+' bit':''))
  if(meta.floating)row('浮点预览','0–1 线性灰阶，超出范围按有限值拉伸')
  if(meta.density)row(diff!=null?trAudit('比较 DPI','Comparison DPI'):'文件 DPI',meta.density.toFixed(1))
  if(meta.coverage!=null)row('位图覆盖',meta.coverage.toFixed(1)+'%')
  if(meta.missing)row('未嵌入或未知',meta.missing.join(', ')||'无')
  if(Number.isFinite(meta.line))row('最细描边',meta.line.toFixed(2)+' pt')
  if(!vector){
    row('85 / 180 mm',Math.round(w*25.4/85)+' / '+Math.round(w*25.4/180)+' DPI')
    row('300 DPI 宽度',(w*25.4/300).toFixed(2)+' mm')
  }
  if(meta.bounds){
    const [l,t,u,v]=meta.bounds
    const factor=vector?25.4/72:1
    row('白边 左上右下',[l*w,t*h,(1-l-u)*w,(1-t-v)*h].map(n=>Math.max(0,n*factor).toFixed(1)).join(' / ')+(vector?' mm':' px'))
  }
  if(diff!=null)row('预览差异',(diff*100).toFixed(2)+'% · '+meta.changed+' px · '+image.width+' × '+image.height)
}
function preflight(){
  const {w,vector,res,line,small,missing}=meta
  const fraction=area()[2]*(checked('trim')&&area()===full&&meta.bounds?meta.bounds[2]:1)
  const box=$('findings');box.replaceChildren()
  const warn=text=>{const li=document.createElement('li');li.textContent=text;box.append(li)}
  const target=number('width')-number('pad')*2
  const effective=target>0?(vector?res*w*fraction*25.4/(72*target):w*fraction*25.4/target):(vector?res:number('dpi'))
  const factor=target>0?target*72/(25.4*w*fraction):1
  if(meta.vector&&ext(file())==='svg')warn('SVG 文字与线条需人工核对')
  if(Number.isFinite(effective))warn((effective<number('minDpi')?'⚠ ':'✓ ')+'有效分辨率 '+Math.round(effective)+' DPI')
  if(number('dpi')<number('minDpi'))warn('⚠ 导出 DPI 低于目标')
  if(missing?.length)warn('⚠ 请核对字体嵌入')
  const auditWidth=target>0?target/fraction:vector?w*25.4/72:w*25.4/number('dpi')
  const audit=meta.audit&&assess(meta.audit,auditWidth,number('minPt'),number('minLine'),number('minDpi'))
  if(audit?.small.length||Number.isFinite(small)&&small*factor<number('minPt'))warn('⚠ 排版后字号过小')
  if(audit?.reviewSize)warn(trAudit('字号估值接近阈值，请复核。','Font estimate near limit. Please verify.'))
  if(Number.isFinite(line)&&line*factor<number('minLine'))warn('⚠ 排版后线宽过细')
  if(!Number.isFinite(small)||!Number.isFinite(line)||!missing)warn('部分文字、嵌入或线宽需人工核对')
  if(!box.children.length)warn('已测项目未发现异常')
  if(vector)warn('以可解析对象为准，转换可能替换字体')
}
function transform(){
  if(meta&&!task&&tileable())detail.schedule()
  const style=$('paper').style
  style.width=image.width+'px';style.height=image.height+'px'
  style.transform='translate('+x+'px,'+y+'px) scale('+scale+')'
  const percent=Math.round(scale*100)+'%'
  if($('scale').textContent!==percent)$('scale').textContent=percent
}
function fit(){
  if(!meta)return
  autoFit=true
  if(focusMark){focusMark=null;paint()}
  scale=Math.min((view.clientWidth-36)/image.width,(view.clientHeight-36)/image.height)
  x=(view.clientWidth-image.width*scale)/2;y=(view.clientHeight-image.height*scale)/2
  transform()
}
new ResizeObserver(()=>{if(autoFit)fit();else if(meta&&tileable())detail.schedule()}).observe(view)
function zoom(k,u=view.clientWidth/2,v=view.clientHeight/2){
  if(!meta)return
  autoFit=false
  const next=Math.max(.01,Math.min(64,scale*k))
  x=u-(u-x)*next/scale;y=v-(v-y)*next/scale;scale=next
  transform();autoDetail()
}
function autoDetail(){
  clearTimeout(autoTimer)
  if(tileable()||number('resolution')||!meta?.vector||task||image.width*image.height>=limits().budget*.98)return
  const need=meta.previewDpi*scale*devicePixelRatio
  const next=dpiOptions.find(v=>v>=need)||1200
  if(next>detailDpi)autoTimer=setTimeout(()=>{
    if(!task&&meta){detailDpi=next;preview('',true)}
  },350)
}
$('fit').onclick=view.ondblclick=fit
$('plus').onclick=()=>zoom(1.2)
$('minus').onclick=()=>zoom(1/1.2)
view.addEventListener('wheel',e=>{
  if(!meta)return
  e.preventDefault()
  const rect=view.getBoundingClientRect()
  const step=e.ctrlKey?1.04:1.15
  zoom(e.deltaY>0?1/step:step,e.clientX-rect.left,e.clientY-rect.top)
},{passive:false})
function point(e){
  const r=image.getBoundingClientRect()
  return [clamp((e.clientX-r.left)/r.width),clamp((e.clientY-r.top)/r.height)]
}
function area(){
  const crop=edits.findLast(s=>s.type==='crop')
  if(!crop)return full
  const {a,b}=crop
  return [Math.min(a[0],b[0]),Math.min(a[1],b[1]),Math.abs(a[0]-b[0]),Math.abs(a[1]-b[1])]
}
function shapes(){return edits.filter(s=>s.type!=='crop')}
function paint() {
  $('annotation').hidden=mode.value!=='text'
  overlay.style.filter=$('vision').value==='gray'?'grayscale(1)':''
  if(!meta)return
  updateMode()
  view.classList.toggle('draw',mode.value!=='pan')
  drawOverlay()
  options()
}
// Pointer movement only changes the draft. Recompute the export and inspection panels on commit.
let overlayFrame=0
function drawOverlay(){
  if(overlayFrame){cancelAnimationFrame(overlayFrame);overlayFrame=0}
  const ctx=overlay.getContext('2d')
  ctx.clearRect(0,0,image.width,image.height)
  paintAudit(ctx)
  const all=drag?.shape?[...edits,drag.shape]:edits
  const crop=all.findLast(s=>s.type==='crop')
  marks(ctx,all.filter(s=>s.type!=='crop'||s===crop))
  const last=all.at(-1)
  let hint=ref()?(checked('diff')?'红色为差异 · 对照图取首页':'叠加比例 '+$('blend').value+'%'):mode.value==='pan'?'滚轮缩放 · 拖动平移 · 双击适应':'在图上拖动以'+mode.selectedOptions[0].text
  if(last?.type==='measure') {
    const {a,b}=last
    const len=Math.hypot((a[0]-b[0])*meta.w,(a[1]-b[1])*meta.h)
    hint=meta.vector?mm(len)+' mm · '+(len*$('dpi').value/72).toFixed(1)+' px（导出）':len.toFixed(1)+' px · '+(len*25.4/(meta.density||96)).toFixed(2)+' mm'+(meta.density?'':' (96 DPI)')
  }
  if(checked('trim')&&area()===full&&meta.bounds){
    const [l,t,w,h]=meta.bounds
    ctx.save();ctx.strokeStyle='#1368fa';ctx.lineWidth=Math.max(1,image.width/900)
    ctx.setLineDash([8,6]);ctx.strokeRect(l*image.width,t*image.height,w*image.width,h*image.height);ctx.restore()
  }
  $('hint').classList.toggle('idle',!ref()&&mode.value==='pan'&&last?.type!=='measure')
  if($('hint').textContent!==hint)$('hint').textContent=hint
}
view.onpointerdown=e=>{
  if(!meta||task||drag||e.button!==0)return
  view.setPointerCapture(e.pointerId)
  const a=point(e)
  if(mode.value==='text'){
    if(!$('annotation').value.trim())return message('请先输入标注文字')
    edits.push({type:'text',a,b:a,color:$('ink').value,text:$('annotation').value})
    paint();controls();return
  }
  drag={id:e.pointerId,x:e.clientX-x,y:e.clientY-y,shape:mode.value==='pan'?null:{type:mode.value,a,b:a,color:$('ink').value}}
  const old=area()
  if(mode.value==='crop'&&old!==full){
    const [l,t,w,h]=old
    const side=(val,lo,span,size)=>Math.abs(val-lo)*size<10?0:Math.abs(val-lo-span)*size<10?1:-1
    const i=side(a[0],l,w,image.width*scale),j=side(a[1],t,h,image.height*scale)
    if((i>=0||a[0]>=l&&a[0]<=l+w)&&(j>=0||a[1]>=t&&a[1]<=t+h))drag.resize={old,i,j,a}
  }
}
view.onpointermove=e=>{
  if(e.pointerId!==drag?.id)return
  if(!drag.shape){autoFit=false;x=e.clientX-drag.x;y=e.clientY-drag.y;transform();return}
  const p=point(e)
  if(drag.resize){
    const {old,i,j,a}=drag.resize,[l,t,w,h]=old
    if(i<0&&j<0)drag.shape=moved(old,p[0]-a[0],p[1]-a[1])
    else drag.shape={type:'crop',a:[i===0?p[0]:l,j===0?p[1]:t],b:[i===1?p[0]:l+w,j===1?p[1]:t+h]}
  }else drag.shape.b=p
  if(!overlayFrame)overlayFrame=requestAnimationFrame(()=>{
    overlayFrame=0
    if(drag?.shape&&meta)drawOverlay()
  })
}
view.onpointerup=e=>{
  if(e.pointerId!==drag?.id)return
  const shape=drag.shape
  drag=null
  if(shape){
    const {a,b,type}=shape
    const dx=Math.abs(a[0]-b[0]),dy=Math.abs(a[1]-b[1])
    if(type==='crop'?dx&&dy:dx||dy)edits.push(shape)
    paint();controls()
  }
}
view.onpointercancel=()=>{drag=null;paint()}
function focusView(enabled){
  document.body.classList.toggle('focused',enabled)
  $('focusMode').setAttribute('aria-pressed',String(enabled))
  if(enabled)background?.abort()
  else if(entries.length)thumbnails()
}
function foldPanels(enabled){
  $('work').classList.toggle('panelsOff',enabled)
  $('sidebars').setAttribute('aria-pressed',String(enabled))
  if(enabled)background?.abort()
  else if(entries.length)thumbnails()
}
function updateMode(){
  const marking=!['pan','crop'].includes(mode.value)
  const comparing=!!ref(),hideUndo=!marking&&!edits.length
  $('ink').hidden=!marking
  $('undo').hidden=hideUndo
  pressed('readMode',!marking&&!comparing)
  pressed('markMode',marking)
  pressed('pairMode',comparing)
}
function pressed(key,active){
  const el=$(key),value=String(active)
  if(el.getAttribute('aria-pressed')!==value)el.setAttribute('aria-pressed',value)
}
$('actual').onclick=()=>zoom(1/scale)
$('focusMode').onclick=()=>focusView(!document.body.classList.contains('focused'))
$('sidebars').onclick=()=>foldPanels(!$('work').classList.contains('panelsOff'))
$('readMode').onclick=()=>{
  mode.value='pan'
  if(ref()){compare.value='-1';compare.dispatchEvent(new Event('change'))}
  else paint()
}
$('markMode').onclick=()=>{mode.value='arrow';paint();mode.focus()}
$('pairMode').onclick=()=>{
  if(entries.length<2){
    const input=$('files')
    function finish(){
      input.removeEventListener('change',choose)
      input.removeEventListener('cancel',finish)
    }
    function choose(){
      finish()
      if(entries.length>1){compare.value='0';compare.dispatchEvent(new Event('change'))}
    }
    input.addEventListener('change',choose)
    input.addEventListener('cancel',finish)
    input.click();return
  }
  compare.selectedIndex=ref()?0:1;compare.dispatchEvent(new Event('change'))
}
$('convertMode').onclick=()=>{
  foldPanels(false)
  $('exportPanel').scrollIntoView({block:'start'})
  $('format').focus({preventScroll:true})
}
mode.onchange=paint
$('undo').onclick=()=>{edits.pop();paint();controls()}
function moved([l,t,w,h],dx,dy){
  const x=Math.min(1-w,clamp(l+dx)),y=Math.min(1-h,clamp(t+dy))
  return {type:'crop',a:[x,y],b:[x+w,y+h]}
}
function options(){
  if(!meta)return
  const fmt=$('format').value,dpi=number('dpi'),opts=optionsForExport()
  preflight()
  const docOut=['pdf','svg','eps','epsf','epsi'].includes(fmt)
  const vector=docOut&&meta.vector&&!['emf','wmf'].includes(ext(file()))&&!ref()&&!shapes().length&&$('vision').value==='original'
  let region=area(),advice=''
  if(opts.trim&&region===full&&meta.bounds)region=meta.bounds
  try{
    const {w,h}=layout(meta,dpi,region,opts)
    if(!vector&&w*h>opts.cap){
      const supported=['png','tif','tiff'].includes(fmt)&&!ref()&&!shapes().length&&
        !state.angle&&!state.fx&&!state.fy&&!opts.pad&&$('vision').value==='original'
      const max=limits().low?48e6:120e6
      advice=!supported||Math.max(w,h)>16384||w*h>max?trAudit('超出常规预算，请减小尺寸。','Reduce output size.'):
        w*h>opts.cap*2?trAudit('请直接保存到文件或降低 DPI。','Save directly or reduce DPI.'):
        trAudit('大图分带输出。','Banded export. ')
      if(supported&&meta.vector)advice+=trAudit('矢量边缘的抗锯齿可能略有差异。','Vector antialiasing may vary slightly.')
    }
    $('disk').title=w*h>opts.cap?trAudit('大图分带导出，矢量边缘的抗锯齿可能略有差异','Large image bands may slightly affect vector antialiasing'):trAudit('直接保存到所选文件','Save directly to a chosen file')
    $('estimate').textContent=(opts.trim?'≈ ':'')+(w*25.4/dpi).toFixed(1)+' × '+(h*25.4/dpi).toFixed(1)+' mm'+(vector?'':' · '+w+' × '+h+' px')
  }catch(e){$('estimate').textContent=e.message}
  $('details').textContent=advice+(vector?'尽量保留矢量内容。':docOut?'内嵌位图。':'')+
    (['jpeg','jpg'].includes(fmt)||fmt==='webp'&&!opts.lossless?'有损压缩。':'')+
    (fmt==='gif'?'最多 256 色。':'')+(['gif','webp'].includes(fmt)?'不写入 DPI。':'')+
    (['emf','wmf'].includes(fmt)?'图元内嵌位图。':'')+
    (meta.depth>8&&(meta.floating||!opts.precision||!opts.alpha||opts.trim||opts.pad||opts.width||area()!==full||shapes().length||ref()||state.angle||state.fx||state.fy||$('vision').value!=='original'||!['png','tif','tiff'].includes(fmt))?'⚠ 编辑、缩放或转码将降为 8 位。':'')+
    ($('vision').value!=='original'?'导出包含模拟色彩。':'')
  $('save').textContent='导出'+(area()!==full?'选区':ref()?'差异图':'当前图片')
}
for(const id of ['format','dpi','width','pad','trim','alpha','precision','quality','lossless','minDpi','minLine','minPt'])
  $(id).addEventListener('input',paint)
for(const b of document.querySelectorAll('[data-mm]'))b.onclick=()=>{$('width').value=b.dataset.mm;paint()}
function filename(f,fmt,i=''){
  return i+f.name.replace(/\.[^.]+$/,'').replace(/[\\/:*?"<>|\x00-\x1f]/g,'_').slice(0,120)+'.'+fmt
}
function download(bytes,name) {
  const link=document.createElement('a')
  const url=localURL(new Blob([bytes]))
  record(name.split('.').pop())
  link.href=url;link.download=name;link.click()
  setTimeout(()=>revoke(url),15000)
}
async function single(fmt,signal,sink=null,stream=false) {
  const opts={file:file(),index:page,dpi:number('dpi'),fmt,ref:ref(),area:area(),shapes:shapes(),opts:{...optionsForExport(),...visual(),sourcePixels:meta.vector?0:meta.w*meta.h}}
  const key=JSON.stringify([item().id,entries[number('compare')]?.id,opts])
  if(!sink&&latest?.key===key)return latest.data
  if(stream)opts.opts.stream=sink?'disk':'blob'
  // Visible pixels live on #image. Discard only repeatable preview buffers.
  if(stream&&!opts.opts.trim&&!['pdf','svg','eps','epsf','epsi'].includes(fmt)){
    const {w,h}=layout(meta,opts.dpi,opts.area,opts.opts)
    if(limits().low||w*h>=4e6){cache.clear();latest=null}
  }
  const data=await job(opts,signal,'',sink)
  if(data.stats)return data
  if(!signal.aborted&&data.bytes.length<=8*1048576&&!limits().low)latest={key,data}
  return data
}
$('disk').hidden=!window.showSaveFilePicker
$('disk').onclick=()=>action('正在保存…',async signal=>{
  const fmt=$('format').value
  const handle=await showSaveFilePicker({suggestedName:filename(file(),fmt,ref()?'差异_':area()!==full?'选区_':'')})
  signal.throwIfAborted()
  const sink=await handle.createWritable()
  try{
    const {bytes,stats}=await single(fmt,signal,sink,true)
    signal.throwIfAborted()
    if(bytes)await sink.write(bytes)
    signal.throwIfAborted()
    await sink.close()
    record(fmt)
    return stats?'已保存 · '+stats.bands+' 个条带':'已保存'
  }catch(e){await sink.abort().catch(()=>{});throw e}
})
$('topSave').onclick=()=>$('save').click()
$('save').onclick=()=>action('正在导出…',async signal=>{
  const fmt=$('format').value
  const {bytes,blob}=await single(fmt,signal,null,true)
  signal.throwIfAborted()
  download(blob||bytes,filename(file(),fmt,ref()?'差异_':area()!==full?'选区_':''))
  return '已生成文件，请查看浏览器下载'
})
$('copy').onclick=()=>action('正在复制…',async signal=>{
  const blob=single('png',signal).then(({bytes})=>new Blob([bytes],{type:'image/png'}))
  await navigator.clipboard.write([new ClipboardItem({'image/png':blob})])
  return '已复制到剪贴板'
})

function record(fmt){
  const recent=read('history',[])
  recent.unshift([new Date().toLocaleString(),fmt.toUpperCase(),number('dpi')+' DPI',number('width')?number('width')+' mm':'',number('pad')+' mm'].filter(Boolean).join(' · '))
  write('history',recent.slice(0,15));showHistory()
}
function showHistory(){
  $('history').replaceChildren()
  for(const text of read('history',[])){
    const li=document.createElement('li');li.textContent=text;$('history').append(li)
  }
}
$('forget').onclick=()=>{write('history',[]);showHistory()}
showHistory()
$('submit').onclick=()=>{
  $('format').value='tiff'
  if(!number('width'))$('width').value=85
  if(number('dpi')<300)$('dpi').value=300
  options();$('save').click()
}
$('copyReport').onclick=async()=>{
  try{await navigator.clipboard.writeText([file().name,$('column').value+' mm',$('auditResult').innerText,$('info').innerText,$('findings').textContent].join('\n'));message('已复制报告')}
  catch{message('无法写入剪贴板，请检查权限')}
}
function dock(){
  const panel=$('report'),side=$('dock').value
  panel.classList.toggle('floating',side==='float')
  const parent=side==='left'?document.querySelector('.library'):document.querySelector('.settings')
  if(side==='left'){parent.append(panel);$('work').classList.remove('fold')}
  else parent.prepend(panel)
  if(side!=='float'){panel.style.left=panel.style.top=''}
}
$('dock').onchange=dock;dock()
$('toggleReport').onclick=()=>{
  const hidden=$('work').matches('.panelsOff')||$('report').hidden||($('work').matches('.fold')&&$('dock').value==='left')
  foldPanels(false);$('report').hidden=!hidden;dock();paint()
  if(hidden)$('report').scrollIntoView({block:'nearest'})
}
$('gallery').onclick=()=>{
  $('work').dataset.manual='1'
  if($('work').matches('.panelsOff')){foldPanels(false);$('work').classList.add('fold')}
  $('work').classList.toggle('fold')
  if($('work').classList.contains('fold'))background?.abort()
  else thumbnails()
}
$('report').querySelector('h2').onpointerdown=e=>{
  const panel=$('report'),r=panel.getBoundingClientRect()
  $('dock').value='float';dock()
  window.onpointermove=p=>{
    panel.style.left=Math.max(0,Math.min(innerWidth-panel.offsetWidth,p.clientX-e.clientX+r.left))+'px'
    panel.style.top=Math.max(0,Math.min(innerHeight-60,p.clientY-e.clientY+r.top))+'px'
  }
  window.onpointermove(e)
  window.onpointerup=p=>{
    window.onpointermove=window.onpointerup=null
    $('dock').value=p.clientX<60?'left':p.clientX>innerWidth-60?'right':'float'
    $('dock').dispatchEvent(new Event('change'))
  }
}
$('grip').onpointerdown=e=>{
  const left=$('dock').value==='left'
  const start=$('report').parentElement.offsetWidth
  window.onpointermove=p=>$('work').style.setProperty(left?'--left':'--right',Math.min(innerWidth*.4,Math.max(220,start+(left?1:-1)*(p.clientX-e.clientX)))+'px')
  window.onpointerup=()=>{window.onpointermove=window.onpointerup=null}
}
$('grip').ondblclick=()=>{$('work').style.removeProperty('--left');$('work').style.removeProperty('--right')}
function memory(){
  const l=limits()
  $('memoryInfo').textContent='预览缓存 '+Math.round(cache.used/1048576)+' / '+l.cache+' MiB · PDF '+(pdfBytes/1048576).toFixed(1)+' MiB · '+trAudit('分块 ','Tiles ')+(detail.used/1048576).toFixed(1)+' / '+(l.low?8:24)+' MiB · '+l.cap/1e6+' MP'
}
$('prefs').addEventListener('click',memory)
$('memory').onchange=()=>{release();memory();if(meta)preview()}
function changeImage(delta){
  if(!entries.length)return
  const i=(current+delta+entries.length)%entries.length
  select(i,entries[i].page||0)
}
$('back').onclick=()=>changeImage(-1)
$('forward').onclick=()=>changeImage(1)
$('vision').onchange=()=>preview('',true)
function rotate(kind){
  const turn=kind==='angle'
  if(turn){
    state.angle=(state.angle+1)%4
    ;[state.fx,state.fy]=[state.fy,state.fx]
  }else state[kind]=!state[kind]
  for(const s of edits)for(const k of ['a','b']){
    const [u,v]=s[k];s[k]=turn?[1-v,u]:kind==='fx'?[1-u,v]:[u,1-v]
  }
  preview()
}
$('turn').onclick=()=>rotate('angle')
$('flip').onclick=()=>rotate('fx')
$('vertical').onclick=()=>rotate('fy')
for(const key of ['diff','equal','tolerance'])$(key).onchange=()=>preview('',true)
let blendTimer
$('blend').oninput=()=>{
  $('diff').checked=false;clearTimeout(blendTimer)
  blendTimer=setTimeout(()=>{if(ref())preview('',true)},160)
}
function jump(step){
  const boxes=meta?.boxes
  if(!boxes?.length)return message('未找到差异')
  where=where<0?(step>0?0:boxes.length-1):(where+step+boxes.length)%boxes.length
  const [l,t,r,b]=boxes[where]
  autoFit=false
  scale=Math.min(12,.78*view.clientWidth/((r-l)*image.width),.78*view.clientHeight/((b-t)*image.height))
  x=(view.clientWidth-(l+r)*image.width*scale)/2
  y=(view.clientHeight-(t+b)*image.height*scale)/2
  transform()
  $('where').textContent=(where+1)+' / '+boxes.length
}
$('before').onclick=()=>jump(-1);$('after').onclick=()=>jump(1)
const glass=$('glass')
let lens=false,pointer
$('lens').onclick=()=>{lens=!lens;$('lens').classList.toggle('active',lens);glass.hidden=true}
function magnify(e){
  if(!meta||!e||!lens&&!e.shiftKey||drag){glass.hidden=true;return}
  const [u,v]=point(e),r=view.getBoundingClientRect(),ctx=glass.getContext('2d')
  const span=glass.width/(3*scale)
  glass.hidden=false
  glass.style.left=e.clientX-r.left-108+'px';glass.style.top=e.clientY-r.top-108+'px'
  ctx.fillStyle='white';ctx.fillRect(0,0,216,216)
  const draw=c=>ctx.drawImage(c,u*image.width-span/2,v*image.height-span/2,span,span,0,0,216,216)
  draw(image)
  detail.drawLens(ctx,u,v,span/image.width,span/image.height)
  draw(overlay)
}
view.addEventListener('pointermove',e=>{pointer=e;magnify(e)})
view.onpointerleave=()=>{pointer=null;glass.hidden=true}
window.addEventListener('keyup',e=>{if(e.key==='Shift'&&!lens)glass.hidden=true})
window.addEventListener('keydown',e=>{
  if(document.querySelector('dialog[open]')||e.target.matches('input,textarea'))return
  const k=e.key.toLowerCase(),ctrl=e.ctrlKey||e.metaKey
  if(ctrl&&k==='o'){e.preventDefault();$(e.shiftKey?'folder':'files').click();return}
  if(entries.length&&(k==='f11'||(k==='escape'&&document.body.classList.contains('focused')))){
    e.preventDefault();if(!e.repeat)$('focusMode').click();return
  }
  if(!meta||task)return
  if(k==='b'&&e.altKey){e.preventDefault();$('sidebars').click();return}
  if(k==='shift'&&pointer){magnify({clientX:pointer.clientX,clientY:pointer.clientY,shiftKey:true});return}
  const shortcuts={s:'save',z:'undo','0':'fit','1':'actual','+':'plus','=':'plus','-':'minus',c:'copy'}
  if(ctrl&&shortcuts[k]&&!(k==='c'&&String(getSelection()))){e.preventDefault();$(shortcuts[k]).click();return}
  if(k==='escape'){
    if(drag)drag=null
    else for(let i=edits.length-1;i>=0;i--)if(edits[i].type==='crop')edits.splice(i,1)
    mode.value='pan';paint();controls()
  }
  if(k==='f5'){e.preventDefault();$('refresh').click()}
  if(e.target.matches('select'))return
  if(k.startsWith('arrow')&&area()!==full){
    e.preventDefault()
    const [w,h]=dimensions(meta,number('dpi')),n=e.shiftKey?10:1
    edits.push(moved(area(),(k==='arrowright'?n:k==='arrowleft'?-n:0)/w,(k==='arrowdown'?n:k==='arrowup'?-n:0)/h))
    paint();controls();return
  }
  if(['arrowleft','arrowright','pageup','pagedown'].includes(k)){
    e.preventDefault();changeImage(['arrowleft','pageup'].includes(k)?-1:1)
  }
})
async function linked(list){
  const files=[]
  for(const h of list.slice(0,40)){
    const f=await h.getFile()
    handles.set(f,h);files.push(f)
  }
  if(files.length)add(files)
}
$('linked').onclick=async()=>{
  $('preferences').close()
  if(!window.showOpenFilePicker)return message('当前浏览器无法关联，请使用普通打开')
  try{await linked(await showOpenFilePicker({multiple:true}))}
  catch(e){if(e.name!=='AbortError')message(e.message)}
}
window.launchQueue?.setConsumer(p=>{if(p.files?.length)linked(p.files).catch(e=>message(e.message))})
let checking=false
async function reload(force=false,replacement){
  const entry=item()
  if(!entry||checking||task&&!force)return
  if(!entry.handle&&!replacement){if(force)$('reopen').click();return}
  checking=true
  try{
    const fresh=replacement||await entry.handle.getFile()
    if(entry!==item()||task&&!force||!force&&fresh.lastModified===entry.file.lastModified&&fresh.size===entry.file.size)return
    if(fresh.name!==entry.file.name||fresh.size>fileLimit(fresh))error(trAudit('请选择同名文件，上限 ','Select a file with the same name, max ')+fileLimit(fresh)/1048576+' MiB')
    const old=entry.file
    if(paths.has(old))paths.set(fresh,paths.get(old))
    for(const job of failed)if(job.file===old)job.file=fresh
    entry.file=fresh;entry.thumb=null;entry.broken=false;entry.id=++serial
    refreshPreview('已刷新')
  }catch(e){if(force)message(e.message)}
  finally{checking=false}
}
$('refresh').onclick=()=>reload(true)
$('epsMode').onchange=refreshEps
function suggestions(){
  return [...new Set((meta?.substitutions||[]).map(s=>s.split(' → ')[0]).filter(alternative))]
}
function showSuggestions(){
  const active=approvedFonts.get(file()),names=active||suggestions()
  $('alternatives').hidden=$('alternativeHint').hidden=!names.length
  $('alternatives').textContent=active?trAudit('撤销近似替代','Undo fallback'):trAudit('对此文件使用建议字体','Use suggested fonts for this file')
  $('alternativeHint').textContent=trAudit('近似替代可能改变字宽，请优先匹配原字体。','Approximate widths. Try matching originals first. ')+names.map(n=>n+' → '+alternative(n)).join(' · ')
}
$('prefs').addEventListener('click',showSuggestions)
$('alternatives').onclick=()=>{
  if(!file()||task||matching)return
  if(approvedFonts.has(file()))approvedFonts.delete(file())
  else if(suggestions().length)approvedFonts.set(file(),suggestions())
  showSuggestions()
  refreshEps()
}
$('matchFonts').onclick=async()=>{
  const result=$('matchResult'),source=file(),before=fontFiles
  const need=new Set((meta?.substitutions||[]).map(s=>s.split(' → ')[0]))
  if(!need.size)return result.textContent=trAudit('未检测到当前图片的字体替换。','No reported font substitutions.')
  if(!window.queryLocalFonts)return result.textContent=trAudit('浏览器不支持本机字体匹配，请手动选择 TTF。','Local fonts unavailable. Select TTF files manually.')
  result.textContent=''
  matching=true;controls()
  try{
    const fonts=await window.queryLocalFonts()
    const files=[...before]
    let total=files.reduce((n,f)=>n+f.size,0)
    for(const font of fonts){
      if(!need.has(font.postscriptName)||files.length>=12)continue
      let blob
      try{blob=await exactFace(await font.blob(),font.postscriptName,16*1048576-total)}catch{continue}
      if(!blob)continue
      files.push(blob);total+=blob.size;need.delete(font.postscriptName)
    }
    if(file()!==source||fontFiles!==before||task)return
    if(files.length>before.length){
      const added=new Set((meta.substitutions||[]).map(s=>s.split(' → ')[0]).filter(n=>!need.has(n)))
      for(const entry of entries){
        const left=approvedFonts.get(entry.file)?.filter(n=>!added.has(n))
        if(left?.length)approvedFonts.set(entry.file,left)
        else approvedFonts.delete(entry.file)
      }
      setFonts(files,true)
    }
    result.textContent=trAudit('已新增匹配字体 ','Matched fonts added ')+(files.length-before.length)
  }catch{result.textContent=trAudit('未能读取本机字体，可手动选择 TTF。','Could not read local fonts. Select TTF files manually.')}
  finally{matching=false;controls()}
}
$('chooseFonts').onclick=()=>$('fontFiles').click()
$('clearFonts').onclick=()=>setFonts([])
$('fontFiles').onchange=async e=>{
  const files=[...e.target.files]
  e.target.value=''
  if(!files.length)return
  try{
    if(files.length>12||files.reduce((size,f)=>size+f.size,0)>16*1048576)throw Error()
    for(const f of files){
      if(f.size<12||new DataView(await f.slice(0,4).arrayBuffer()).getUint32(0)!==0x10000)throw Error()
    }
    setFonts(files)
  }catch{$('fontHint').textContent='请选择标准 TTF 字体，最多 12 个，合计不超过 16 MiB。'}
}
function setFonts(files,keepAlternatives=false){
  if(!keepAlternatives)for(const entry of entries)approvedFonts.delete(entry.file)
  fontFiles=files
  $('alternatives').hidden=$('alternativeHint').hidden=true
  $('matchResult').textContent=''
  $('fontCount').textContent=files.length
  $('clearFonts').disabled=!files.length
  $('fontHint').textContent='仅本页有效，按字体内部名称匹配。请选择允许嵌入的可信字体，最多 12 个，共 16 MiB。'
  refreshEps()
}
function refreshPreview(msg=''){
  const reference=entries[Number(compare.value)]
  cancel();release();list(false,reference)
  preview(msg,true,true)
}
function refreshEps(){
  repaired=new WeakMap()
  if(!entries.some(e=>ext(e.file)==='eps'))return
  for(const entry of entries)if(ext(entry.file)==='eps'){
    entry.thumb=null;entry.broken=false;entry.id=++serial
  }
  refreshPreview()
}
$('reopen').onchange=e=>{if(e.target.files.length)reload(true,e.target.files[0]);e.target.value=''}
setInterval(()=>{if(!document.hidden&&checked('watch')&&item()?.handle)reload()},2000)
document.addEventListener('visibilitychange',()=>{
  if(document.hidden){background?.abort();detail.reset();release()}
  else{thumbnails();if(meta&&tileable())detail.schedule()}
})

function safePath(task,fmt){
  const parents=(paths.get(task.file)||task.file.webkitRelativePath)?.split('/').slice(0,-1)||[]
  const safe=parents.map(s=>s.replace(/[\x00-\x1f\\:*?"<>|]/g,'_').replace(/^\.+$/,'_')).filter(Boolean)
  const dir=checked('foldersTree')&&safe.length?safe.join('/')+'/':''
  return dir+filename(task.file,fmt,String(task.n+1).padStart(3,'0')+'_')
}
async function openDestination(dir,path,signal){
  const parts=path.split('/'),name=parts.pop()
  for(const segment of parts)dir=await dir.getDirectoryHandle(segment,{create:true})
  // Never silently replace an existing export.
  for(let i=0;i<1000;i++){
    const unique=i?name.replace(/(\.[^.]+)$/,' ('+i+')$1'):name
    try{await dir.getFileHandle(unique);continue}catch(e){if(e.name!=='NotFoundError')throw e}
    signal.throwIfAborted()
    const handle=await dir.getFileHandle(unique,{create:true})
    return await handle.createWritable()
  }
  error('同名文件过多')
}
async function saveJob(dir,path,params,signal){
  // Lazily create the destination on first output. Keep the collision policy.
  let target,opening
  const sink={async write(bytes){
    signal.throwIfAborted()
    opening??=openDestination(dir,path,signal)
    target??=await opening
    signal.throwIfAborted()
    await target.write(bytes)
  }}
  try{
    params.opts.stream='disk'
    const {bytes}=await job(params,signal,'',sink)
    if(bytes)await sink.write(bytes)
    signal.throwIfAborted()
    await target.close()
  }catch(e){
    if(opening&&!target)target=await opening.catch(()=>null)
    if(target)await target.abort().catch(()=>{})
    throw e
  }
}
$('outdir').onclick=async()=>{
  if(directory){directory=null;$('outdir').textContent='选择输出目录';$('batch').textContent='批量导出 ZIP';return}
  if(!window.showDirectoryPicker)return message('当前浏览器请使用 ZIP 下载')
  try{
    directory=await showDirectoryPicker({mode:'readwrite'})
    $('outdir').textContent='改用 ZIP 下载'
    $('batch').textContent='批量写入所选目录'
  }catch(e){if(e.name!=='AbortError')message(e.message)}
}
function batch(tasks,split=false){
  const fmt=$('format').value,dpi=number('dpi'),opts=optionsForExport(),dir=split?null:directory
  const low=limits().low
  const concurrency=!dir&&limits().parallel&&dpi<=600&&(!opts.width||opts.width*dpi/25.4<=4200)&&tasks.every(t=>t.file.size<=8*1024**2)&&!tasks.some(t=>['svg','eps','tiff','tif'].includes(ext(t.file)))?2:1
  $('progress').replaceChildren()
  $('progress').parentElement.open=true
  const rows=tasks.map(t=>{
    const row=document.createElement('li')
    row.textContent=t.file.name+' · …';$('progress').append(row);return row
  })
  failed=[]
  return action('开始批量处理…',async signal=>{
    cache.clear();latest=null
    const zip=Object.create(null),pending=new Set(tasks)
    let cursor=0,size=0,done=0
    async function next(){
      while(cursor<tasks.length){
        signal.throwIfAborted()
        const i=cursor++,t=tasks[i],name=safePath(t,fmt)
        rows[i].textContent=name+' · …'
        message((done+1)+' / '+tasks.length+' · '+concurrency+' × Worker',true)
        try{
          const params={file:t.file,index:t.index||0,fmt,dpi,opts:{...opts,quiet:true}}
          if(dir)await saveJob(dir,name,params,signal)
          else{
            const {bytes}=await job(params,signal)
            signal.throwIfAborted()
            if(size+bytes.length>(low?50:100)*1048576)error('ZIP 容量已满，请分批或直接写入目录')
            size+=bytes.length;zip[name]=bytes
          }
          rows[i].textContent=name+' ✓';pending.delete(t)
        }catch(e){
          signal.throwIfAborted()
          rows[i].textContent=name+' · '+e.message
        }
        done++
        await tick()
      }
    }
    await Promise.all(Array.from({length:concurrency},next))
    signal.throwIfAborted()
    failed=[...pending]
    if(failed.length===tasks.length)error(rows[0].textContent)
    if(!dir){
      if(failed.length)zip['errors.txt']=new TextEncoder().encode(rows.filter((_,i)=>pending.has(tasks[i])).map(el=>el.textContent).join('\n'))
      const {bytes}=await job({zip},signal);signal.throwIfAborted()
      download(bytes,'EPS Figure Studio_'+fmt+'.zip')
    }else record(fmt)
    return failed.length?'失败 '+failed.length+' 项，见进度列表':'批量处理完成'
  })
}
$('batch').onclick=()=>batch(entries.map(({file},n)=>({file,n})))
$('retry').onclick=()=>batch(failed)
$('more').onclick=()=>{
  $('split').disabled=!meta||ext(file())!=='pdf'||meta.pages>200||!!task
  $('sheet').disabled=entries.length<2||!!task
  $('compose').showModal()
}
$('split').onclick=()=>{
  $('compose').close()
  batch(Array.from({length:meta.pages},(_,n)=>({file:file(),index:n,n})),true)
}
$('sheet').onclick=()=>{
  $('compose').close()
  action('正在拼版…',async signal=>{
    const dpi=number('dpi'),w=Math.round(number('sheetWidth')*dpi/25.4)
    const cols=Math.min(entries.length,Math.max(1,Math.min(6,Math.floor(number('cols',2)))))
    const rows=Math.ceil(entries.length/cols),gap=Math.max(4,Math.round(w*.015))
    const cw=Math.floor((w-gap*(cols+1))/cols),ch=Math.round(cw*.8),h=rows*(ch+gap)+gap
    if(w*h>limits().cap||cw<40||Math.max(w,h)>16384)error('请调整拼版尺寸或 DPI')
    const sheet=new OffscreenCanvas(w,h),ctx=sheet.getContext('2d')
    ctx.fillStyle='white';ctx.fillRect(0,0,w,h)
    const label=Math.max(10,Math.round(cw*.055))
    ctx.font='bold '+label+'px Arial';ctx.fillStyle='#142338'
    for(const [i,{file}] of entries.entries()){
      const x=gap+i%cols*(cw+gap),y=gap+Math.floor(i/cols)*(ch+gap)
      const {bitmap}=await job({file,dpi:1200,opts:{budget:Math.min(limits().budget,cw*ch*2),thumb:true}},signal)
      const s=Math.min(cw/bitmap.width,(ch-label*1.4)/bitmap.height)
      ctx.drawImage(bitmap,x+(cw-bitmap.width*s)/2,y+label*1.4,bitmap.width*s,bitmap.height*s)
      ctx.fillText('('+(i>=26?'a':'')+String.fromCharCode(97+i%26)+')',x,y+label)
      bitmap.close()
    }
    const bytes=await encode(sheet,'png',dpi)
    signal.throwIfAborted();download(bytes,'figure-panel.png')
    return '拼版完成'
  })
}
language(launch.get('lang'))
$('lang').addEventListener('click',()=>{refreshAudit();if(meta){report();paint()}})
