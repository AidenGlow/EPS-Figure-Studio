// SPDX-License-Identifier: AGPL-3.0-only
const $=id=>document.getElementById(id)
export function read(key,fallback){
  try{return JSON.parse(localStorage.getItem('fig.'+key))??fallback}catch{return fallback}
}
export function write(key,value){try{localStorage.setItem('fig.'+key,JSON.stringify(value))}catch{}}
export function settings(){
  for(const id of ['themeMode','dpi','resolution','format','memory','quality','lossless','minDpi','minPt','minLine','dock','recursive','watch','foldersTree']){
    const el=$(id),attr=el.type==='checkbox'?'checked':'value',initial=el[attr]
    el[attr]=read(id,initial)
    if(el.tagName==='SELECT'&&el.selectedIndex<0)el.value=initial
    el.addEventListener('change',()=>write(id,el[attr]))
  }
  const dark=matchMedia('(prefers-color-scheme:dark)')
  const theme=()=>document.documentElement.classList.toggle('dark',$('themeMode').value==='system'?dark.matches:$('themeMode').value==='dark')
  dark.addEventListener('change',theme);$('themeMode').onchange=theme;theme()
  $('theme').onclick=()=>{
    $('themeMode').value=document.documentElement.classList.contains('dark')?'light':'dark'
    $('themeMode').dispatchEvent(new Event('change'))
  }
  $('prefs').onclick=()=>$('preferences').showModal()
}
export function limits(){
  const gb=navigator.deviceMemory||4,cpus=navigator.hardwareConcurrency||2
  const low=$('memory').value==='low'||gb<4||cpus<4
  return {low,budget:low?2e6:gb>=8?8e6:5e6,cap:low?12e6:24e6,cache:low?12:gb>=8?72:40,parallel:!low&&gb>=8&&cpus>=6}
}
export class PreviewCache{
  items=new Map()
  used=0
  get(key){
    const data=this.items.get(key)
    if(data){this.items.delete(key);this.items.set(key,data)}
    return data
  }
  put(key,data){
    this.remove(key)
    const size=data.bitmap.width*data.bitmap.height*4
    if(size>limits().cache*1048576)return false
    while(this.items.size>=12||this.used+size>limits().cache*1048576)this.remove(this.items.keys().next().value)
    this.items.set(key,data);this.used+=size
    return true
  }
  remove(key){
    const data=this.items.get(key)
    if(!data)return
    this.used-=data.bitmap.width*data.bitmap.height*4;data.bitmap.close();this.items.delete(key)
  }
  clear(){for(const key of this.items.keys())this.remove(key)}
}
export function offline(){
  let prompt,reg,activation,ready=false,checking=false,lastCheck=Date.now()
  const installed=()=>matchMedia('(display-mode: standalone)').matches
  function status(detail){
    if(reg?.waiting){
      $('install').textContent='更新就绪'
      $('offline').textContent='已有更新，关闭所有工作台窗口后重新打开即可生效。'
      return
    }
    $('install').textContent=ready?(prompt&&!installed()?'安装应用':'离线就绪'):'离线设置'
    $('offline').textContent=detail
  }
  window.addEventListener('beforeinstallprompt',e=>{e.preventDefault();prompt=e;if(ready)status('已缓存程序与引擎，可安装到桌面。')})
  $('install').onclick=async()=>{
    if(!reg?.waiting&&prompt&&!installed()){const p=prompt;prompt=null;await p.prompt();await p.userChoice;status('可断网打开此页面。')}
    else $('preferences').showModal()
  }
  const done=()=>{ready=true;status('本机已缓存程序与引擎。可断网重开，或从浏览器菜单安装到桌面。')}
  async function check(manual=false){
    if(checking||reg?.installing)return
    if(!manual&&(!reg?.active||reg.waiting||document.hidden||!navigator.onLine||Date.now()-lastCheck<6*3600000))return
    checking=true
    try{
      if(!reg?.active){
        if(reg?.installing){status('正在下载离线资源…');return}
        updates.clear()
        return await register()
      }
      await reg.update()
      lastCheck=Date.now()
      if(manual)status(reg.waiting||reg.installing?'新版本准备中，请在资源下载后关闭所有工作台窗口再打开。':'已检查，当前为最新版本。')
    }catch{if(manual)status('检查失败，请联网重试。')}
    finally{checking=false}
  }
  $('updates').onclick=()=>check(true)
  if(!navigator.serviceWorker){status('浏览器未启用离线支持');return}
  const updates=new Map()
  // Never take over a running editing session. The browser activates the
  // verified waiting worker when the last controlled client closes.
  window.addEventListener('online',()=>check(!reg?.active))
  document.addEventListener('visibilitychange',()=>check())
  setInterval(()=>check(),6*3600000)
  navigator.serviceWorker.addEventListener('message',({data})=>{
    if(!data?.engine||ready)return
    updates.set(data.engine,data.engine+' '+data.done+'/'+data.total)
    status('离线组件下载中 · '+[...updates.values()].join(' · '))
  })
  function register(){
    status('正在下载离线资源…')
    return navigator.serviceWorker.register('./sw.js',{scope:'./',updateViaCache:'none'}).then(r=>{
      reg=r
      const track=()=>{
        const next=r.installing
        next?.addEventListener('statechange',()=>{
          if(next.state==='redundant'&&!r.active)status('缓存失败，请检查网络和可用空间并重试。')
          if(next.state==='installed'&&r.active)status('已有更新，关闭所有工作台窗口后重新打开即可生效。')
          if(next.state==='redundant'&&r.active)status('检查失败，请联网重试。')
        })
      }
      track();r.onupdatefound=track
      // ready stays pending if installation fails. Do not hold the
      // check lock while waiting for the first successful activation.
      activation??=navigator.serviceWorker.ready.then(done)
    }).catch(()=>status('离线安装失败，请检查网络后重试。'))
  }
  check(true)
}
