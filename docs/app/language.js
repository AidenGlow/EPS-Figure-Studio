// SPDX-License-Identifier: AGPL-3.0-only
import {read,write} from './session.js'
const labels={
  "导出": "Export",
  "请先输入标注文字": "Enter annotation text first",
  "标注颜色": "Color",
  "工作台": "Workspace",
  "顺时针旋转图片": "Rotate clockwise",
  "SVG 文字与线条需人工核对": "Verify SVG labels and lines manually",
  "未找到差异": "No differences found",
  "已复制报告": "Report copied",
  "图元内嵌位图。": "Bitmap inside metafile.",
  "最多 256 色。": "Up to 256 colors.",
  "关闭当前图片": "Close figure",
  "正在拼版…": "Composing…",
  "已复制到剪贴板": "Copied",
  "拼版完成": "Panel grid ready",
  "已检查，当前为最新版本。": "The web app is up to date.",
  "当前浏览器无法关联，请使用普通打开": "Use Open files in this browser",
  "已缓存程序与引擎，可安装到桌面。": "Offline assets ready. Install to desktop.",
  "可断网打开此页面。": "Available offline.",
  "正在下载离线资源…": "Caching assets…",
  "缓存失败，请检查网络和可用空间并重试。": "Check network and storage, then retry.",
  "检查失败，请联网重试。": "Connect to the internet to check again.",
  "科研图阅网页版 · 在线打开 EPS、PDF、SVG 与科研图片转换": "Research Figure Viewer · Open and convert EPS, PDF, SVG",
  "科研图阅": "Figure Viewer",
  "网页版": "Web",
  "准备离线资源…": "Preparing offline…",
  "设置": "Settings",
  "本地处理": "On device",
  "Windows 版 ↗": "Windows ↗",
  "在线打开 EPS、PDF、SVG 和 TIFF": "Open EPS, PDF, SVG and TIFF online",
  "EPS 打开教程": "EPS guide",
  "PDF 转 TIFF 与尺寸计算": "PDF to TIFF calculator",
  "复制工具链接": "Copy app link",
  "链接已复制": "Link copied",
  "科研图片工作台": "Research figures",
  "预览、对比与批量转换": "Preview, compare and batch convert",
  "把图片拖到这里": "Drop figures here",
  "可一次打开多个文件，原图留在你的设备上": "Open multiple files. Images stay on this device.",
  "打开图片": "Open files",
  "打开文件夹": "Open folder",
  "试用 EPS 示例 →": "Try an EPS example →",
  "支持打开": "Input formats",
  "请在支持 JavaScript 和 WebAssembly 的现代浏览器中打开。": "Use a modern browser with JavaScript and WebAssembly.",
  "缩略图": "Thumbnails",
  "刷新": "Refresh",
  "放大镜": "Loupe",
  "拼版与拆分": "Panels & pages",
  "体检": "Inspect",
  "文件": "Files",
  "清空": "Clear",
  "＋ 添加": "＋ Add",
  "文件夹": "Folder",
  "适应": "Fit",
  "移动": "Pan",
  "框选导出": "Crop",
  "测距": "Measure",
  "矩形标注": "Rectangle",
  "箭头标注": "Arrow",
  "文字标注": "Text",
  "撤销": "Undo",
  "高亮": "Highlight",
  "等宽": "Match width",
  "上一处": "Previous",
  "下一处": "Next",
  "原色": "Original",
  "灰度": "Gray",
  "红色盲": "Protanopia",
  "绿色盲": "Deuteranopia",
  "蓝色盲": "Tritanopia",
  "预览": "Preview",
  "图片体检": "Inspection",
  "靠右": "Right",
  "靠左": "Left",
  "浮动": "Float",
  "整图排版预检":"Full image checks","批量体检 CSV":"Batch CSV","栏宽 mm":"Width mm",
  "定位最小字号":"Find smallest","高亮风险":"Highlight","期刊阈值与导出检查":"Journal limits & export checks",
  "投稿检查": "Submission checks",
  "最低 DPI": "Min DPI",
  "最小字号 pt": "Min type (pt)",
  "最细线宽 pt": "Min stroke (pt)",
  "自定义参考值，非期刊官方标准。缺失信息须人工核对。": "Custom thresholds only. Verify missing data manually.",
  "复制报告": "Copy report",
  "转换与导出": "Convert & export",
  "输出格式": "Format",
  "导出 DPI": "Output DPI",
  "目标宽度 mm": "Width (mm)",
  "原图": "Original",
  "裁切、留白与压缩": "Crop, padding & compression",
  "自动裁白边": "Trim white edges",
  "四周留白 mm": "Padding (mm)",
  "保留透明背景": "Keep transparency",
  "JPEG / WebP 质量": "JPEG / WebP quality",
  "PNG / TIFF 原色保留": "PNG / TIFF source pixels",
  "无损 WebP": "Lossless WebP",
  "导出当前图片": "Export image",
  "复制为 PNG": "Copy PNG",
  "一键投稿 TIFF": "Submission TIFF",
  "批量导出 ZIP": "Batch ZIP",
  "批量处理每个文件的首页或首帧，不含选区、标注和差异。": "First pages or frames only. No selections, annotations or comparisons.",
  "批量设置与进度": "Batch options & progress",
  "保留目录结构": "Keep folders",
  "选择输出目录": "Output folder",
  "仅重试失败项": "Retry failed",
  "取消": "Cancel",
  "科研图阅 · 浏览器本地运行": "Figure Viewer · Runs locally",
  "网页源码 ↗": "Web source ↗",
  "使用说明": "Help",
  "工作台设置": "Preferences",
  "完成": "Done",
  "外观": "Appearance",
  "跟随系统": "System",
  "浅色": "Light",
  "深色": "Dark",
  "监视外部保存并自动刷新": "Reload linked files on change",
  "打开并关联本机文件": "Link local files",
  "自动刷新仅适用于授权关联的文件，普通打开可用刷新重新选择。": "Auto refresh requires a file handle. Use Refresh to reselect a regular file.",
  "读入子目录": "Include subfolders",
  "内存策略": "Memory",
  "自动": "Auto",
  "节省内存": "Low memory",
  "检查网页更新": "Check for updates",
  "处理记录 · 仅保存参数": "History · parameters only",
  "清除记录": "Clear history",
  "关闭": "Close",
  "按文件列表顺序拼版，取每个文件的首页，自动添加 (a)、(b)… 标签。": "Use the first page of each file in list order, with automatic panel labels.",
  "每行图片数": "Columns",
  "整图宽度 mm": "Width (mm)",
  "拼版并导出 PNG": "Export panel grid as PNG",
  "按页拆分 PDF 并导出 ZIP": "Split PDF pages into ZIP",
  "拆分使用当前输出格式和 DPI，不包含标注。": "Uses current format and DPI without annotations.",
  "使用说明与隐私": "Help & privacy",
  "GitHub Pages 提供网页、示例和渲染程序。离线资源就绪后可断网重开。只建议打开可信文件。": "GitHub Pages serves static assets. Reopen offline once cached. Only open trusted files.",
  "图片和文件名不会上传。转换在本机浏览器内完成，网页不持久保存图片。清空或离开页面会终止任务并释放引用。你主动保存的下载和剪贴板内容由系统管理。": "Files and names stay local. Clearing or leaving ends jobs and releases references. Downloads and clipboard items remain under your control.",
  "滚轮缩放，拖动平移，双击适应窗口。选择框选、测距或标注后拖动画布。再打开一张图可对比，可用滑块叠加或高亮差异。编辑仅在当前会话保留。": "Scroll to zoom, drag to pan, double click to fit. Choose a tool to annotate or measure. Compare two files using blend or highlights. Edits last for this session.",
  "PDF 可以翻页，TIFF 和动图取首帧。画布编辑输出为 8 位，JPEG 有损，GIF 限 256 色。字体替代、透明度和色彩可能影响结果。复杂图元和超大图片请用 Windows 版。": "Browse PDF pages. TIFF and animation use the first frame. Canvas output is 8-bit. JPEG is lossy and GIF uses up to 256 colors. Complex metafiles may require Windows.",
  "最多 40 个文件，每个 50 MiB。栅格导出上限 2400 万像素，ZIP 内容合计上限 100 MiB。预览根据设备限制像素，实际 DPI 见体检栏。PDF、EPS 的矢量裁切可能保留框外对象，请勿用于遮盖敏感内容。": "40 files, 50 MiB each. Up to 24 MP per raster export and 100 MiB per ZIP. Vector crops can retain objects outside the frame. Never use them for redaction.",
  "Ctrl + O 打开，Ctrl + S 保存，Ctrl + C 复制，Ctrl + Z 撤销，Ctrl + 0 适应。Shift 临时放大。方向键微调选区，按住 Shift 每次移动 10 像素。Page Up / Down 翻图。": "Ctrl+O open, Ctrl+S save, Ctrl+C copy, Ctrl+Z undo, Ctrl+0 fit. Hold Shift for the loupe. Nudge with arrows, Shift for 10 px. Page Up/Down switches files.",
  "© 2026 AidenGlow。可按 AGPLv3 修改和再分发，不提供担保。": "© 2026 AidenGlow. You may modify and redistribute under AGPLv3. No warranty.",
  "完整源码、依赖及许可 ↗": "Source and licenses ↗",
  "离线设置": "Offline",
  "离线就绪": "Offline ready",
  "安装应用": "Install",
  "差异对比": "Compare",
  "页面尺寸": "Page size",
  "原始像素": "Pixels",
  "实际预览": "Preview",
  "位图对象": "Images",
  "最低位图分辨率": "Min. resolution",
  "最小字号": "Min. type",
  "解析字体": "Fonts",
  "色彩": "Color",
  "文件 DPI": "Source DPI",
  "位图覆盖": "Image area",
  "未嵌入或未知": "Missing / unknown",
  "无": "None",
  "最细描边": "Min. stroke",
  "300 DPI 宽度": "Width at 300 DPI",
  "白边 左上右下": "L/T/R/B margins",
  "预览差异": "Difference",
  "导出差异图": "Export comparison",
  "导出选区": "Export selection",
  "部分文字、嵌入或线宽需人工核对": "Check type, embedding and lines manually",
  "已测项目未发现异常": "No issues detected in measured items",
  "滚轮缩放 · 拖动平移 · 双击适应": "Scroll to zoom · Drag to pan · Double-click to fit",
  "红色为差异 · 对照图取首页": "Changes in red · First page used for reference",
  "原始尺寸": "Original",
  "输入文字后点图": "Type and place text",
  "顺时针旋转": "Rotate clockwise",
  "水平翻转": "Flip horizontally",
  "垂直翻转": "Flip vertically",
  "本地渲染中…": "Rendering…",
  "正在打开图片…": "Opening…",
  "正在导出…": "Exporting…",
  "本机已缓存程序与引擎。可断网重开，或从浏览器菜单安装到桌面。": "Offline assets ready. Install from the browser menu.",
  "已生成文件，请查看浏览器下载": "Saved to browser downloads",
  "以可解析对象为准，转换可能替换字体": "Fonts may be substituted during conversion",
  "尽量保留矢量内容。": "Preserves supported vectors.",
  "有损压缩。": "Lossy compression.",
  "内嵌位图。": "Embedded bitmap.",
  "批量处理完成": "Batch complete",
  "改用 ZIP 下载": "Switch to ZIP",
  "批量写入所选目录": "Export to folder"
}
const fragments={'处理中':'Working','有效分辨率':'Effective resolution','预览缓存':'Preview cache','已刷新':'Reloaded','⚠ 请核对字体嵌入':'⚠ Check font embedding','⚠ 排版后字号过小':'⚠ Small text','⚠ 排版后线宽过细':'⚠ Thin lines','⚠ 导出 DPI 低于目标':'⚠ DPI below target','对比 · ':'Compare · ','在图上拖动以':'Drag to use ','处理失败 · ':'Failed · ','正在本机解析页面…':'Parsing locally…','正在本机加载 Ghostscript 并处理 ':'Ghostscript · ','叠加比例':'Blend','约 ':'≈ ',' 个':' objects','不写入 DPI。':'No density tag.','有损压缩。':'Lossy compression.','导出包含模拟色彩。':'Simulated colors included.'}
export function language(locale){
  let original=new WeakMap();const button=document.getElementById('lang')
  let english=locale==='en'||read('english',false)
  function render(node){
    if(node.nodeType===3){
      if(node.parentElement?.closest('#name,#list,#tabs,#progress,#lang,script,style'))return
      const t=node.nodeValue
      if(!english){
        if(original.has(node))node.nodeValue=original.get(node)
        return
      }
      if(!/[\u4e00-\u9fff]/.test(t)||original.has(node))return
      let value=Object.hasOwn(labels,t.trim())?t.replace(t.trim(),labels[t.trim()]):t
      for(const [a,b] of Object.entries(fragments))value=value.replaceAll(a,b)
      if(t!==value){original.set(node,t);node.nodeValue=value}
    }else if(node.nodeType===1){
      for(const attr of ['title','placeholder','aria-label']){
        const a=node.getAttributeNode(attr)
        if(!a)continue
        if(!english&&original.has(a))a.value=original.get(a)
        if(english&&Object.hasOwn(labels,a.value)){original.set(a,a.value);a.value=labels[a.value]}
        else if(english&&attr==='aria-label'&&a.value.startsWith('关闭 ')){
          original.set(a,a.value);a.value=labels['关闭']+a.value.slice(2)
        }
      }
      for(const child of node.childNodes)render(child)
    }
  }
  const monitor=new MutationObserver(list=>{if(english)for(const m of list)for(const child of m.addedNodes)render(child)})
  const links=Array.from(document.querySelectorAll('a[data-en]'),a=>[a,a.getAttribute('href')])
  function apply(){
    for(const [a,href] of links)a.href=english?a.dataset.en:href
    document.documentElement.lang=english?'en':'zh-CN'
    button.textContent=english?'中文':'EN'
    render(document.documentElement)
  }
  button.onclick=()=>{english=!english;write('english',english);apply();if(!english)originalReset()}
  function originalReset(){original=new WeakMap();monitor.takeRecords()}
  apply();monitor.observe(document.body,{subtree:true,childList:true})
}
