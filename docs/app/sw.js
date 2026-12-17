// SPDX-License-Identifier: AGPL-3.0-only
// Only build-time paths are cached. Never cache navigations by URL or user data.
importScripts('./offline-assets.js','./engines.js')
const scope=self.registration.scope
const prefix='figure-viewer:'+scope+':'
const key=prefix+BUILD
const allowed=new Set(FILES.map(file=>new URL(file,scope).href))
self.addEventListener('install',event=>event.waitUntil((async()=>{
  const cache=await caches.open(key)
  const packs=Object.keys(self.figurePacks.packs)
  // Installation is complete only after every engine has been verified.
  // Keep downloaded blocks on failure, leaving the previous worker active.
  const shell=FILES.filter(file=>!packs.includes(file))
  await cache.addAll(shell.map(file=>new Request(new URL(file,scope),{cache:'reload',credentials:'omit'})))
  await Promise.all(packs.map(async file=>{
    const name=file.includes('/gs/')?'Ghostscript':'MuPDF'
    await self.figureEngine(file,(done,total)=>{
      self.clients.matchAll({includeUncontrolled:true,type:'window'}).then(clients=>{
        for(const c of clients)if(c.url.startsWith(scope))c.postMessage({engine:name,done,total})
      })
    })
    if(!await cache.match(new URL(file,scope).href))throw Error('离线缓存空间不足')
  }))
})()))
self.addEventListener('activate',event=>event.waitUntil((async()=>{
  await Promise.all((await caches.keys()).filter(k=>k.startsWith(prefix)&&k!==key).map(k=>caches.delete(k)))
  await clients.claim()
})()))
self.addEventListener('fetch',event=>{
  if(event.request.method!=='GET')return
  const path=new URL(event.request.url)
  if(path.origin!==location.origin)return
  if(path.pathname===new URL(scope).pathname)path.pathname+='index.html'
  path.search=''
  path.hash=''
  if(!allowed.has(path.href))return
  event.respondWith(caches.open(key).then(async cache=>(await cache.match(path.href))||fetch(event.request)))
})
