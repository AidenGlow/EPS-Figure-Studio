const plot = document.querySelector('#plot')
const modes = document.querySelector('#modes')
const zoom = document.querySelector('#zoom')
const caption = document.querySelector('#kind')
const png = caption.textContent
const english = document.documentElement.lang === 'en'
const sources = {png: plot.src, svg: new URL('response.svg', plot.src).href}
for (const button of modes.querySelectorAll('button')) {
  button.onclick = () => {
    for (const other of modes.querySelectorAll('button')) other.setAttribute('aria-pressed', String(other === button))
    const type = button.dataset.type
    plot.src = sources[type]
    caption.textContent = type === 'png' ? png : (english ? 'SVG · Vector paths' : 'SVG · 矢量路径')
  }
}
zoom.setAttribute('aria-label', english ? 'Zoom to 4×' : '放大至 4 倍')
zoom.onclick = () => {
  const enlarged = plot.classList.toggle('enlarged')
  zoom.setAttribute('aria-pressed', String(enlarged))
  zoom.textContent = enlarged ? (english ? 'Fit' : '还原') : '4×'
  zoom.setAttribute('aria-label', zoom.textContent)
}
modes.hidden = zoom.hidden = false
