# 科研图阅网页版

[打开在线工作台](https://aidenglow.github.io/EPS-Reader/app/) · [完整网页源码](https://github.com/AidenGlow/EPS-Reader/tree/main/docs/app) · [AGPLv3](LICENSE)

© 2026 AidenGlow。网页工作台及桌面版的自有软件、构建脚本、应用图标和示例，包括历史版本，按 [GNU AGPL 第 3 版](LICENSE)（AGPL-3.0-only）授权，可依条款修改和再分发，不提供担保。官网其他页面和用户文件不在此授权范围内。见[中英文授权声明](../../LICENSING.md)和下方第三方组件说明。

## 本地运行

在仓库根目录执行 `python -m http.server 8000 --bind 127.0.0.1 --directory docs`，用现代浏览器访问 <http://127.0.0.1:8000/app/>。无需 Node 构建或后端。直接双击 HTML 无法加载模块。正式部署使用 GitHub Pages 的 main 分支 /docs 目录，需提供 JavaScript 和 WebAssembly 的正确 MIME 类型。

## 安装与离线使用

首次打开时，Ghostscript 与 MuPDF 从同站点下载压缩分块。每块最多 512 KiB，按 SHA-256 校验，通过校验后再解压并验证完整组件。断网后可在设置中点击检查更新或刷新页面，复用浏览器尚未清除的进度。看到「离线就绪」后可以断网使用。分块缓存仅包含程序资源。

1. 在同一浏览器中访问[工作台](https://aidenglow.github.io/EPS-Reader/app/)，正常首次下载约 17 MiB，解压后离线资源约 26 MiB。看到「离线就绪」后，可断网重新打开工作台。浏览器支持时可点击「安装应用」或使用浏览器的安装菜单。若浏览器清除了网站数据，需要再次联网。
2. 支持文件处理的浏览器可以在安装后把系统传入的文件交给应用，文件关联由系统和浏览器确认。网页版不修改 Windows 注册表，也不代替用户指定默认应用。设置中可检查网页更新。检测到新版本后，请等资源加载完成，保存工作并关闭所有工作台窗口，再重新打开。
3. 普通打开、拖入及文件夹读取使用本机文件。需要监视 MATLAB 等程序的外部保存时，请用「设置 → 打开并关联本机文件」，允许读取。支持该接口的浏览器会在可见窗口空闲时，每两秒检查当前关联文件的时间和大小。普通打开可用刷新重新选择同名文件。刷新、切图和切页时请复核标注位置。

## 图片工作台

- TIFF 预览识别方向标记 1–8。支持常见单通道条带式 32 位浮点 TIFF 的线性灰阶预览。0 到 1 以外的数值按有限极值拉伸，导出预览为 8 位，保留源文件用于定量分析。无 ICC 的 CMYK 使用近似换算，不用于印刷校色。含物理画框的 WMF 按文件头单位显示尺寸。


- 支持 EPS、EPSF、EPSI、PDF、静态 SVG、PNG、JPG / JPEG、TIF / TIFF、BMP、GIF、WebP、部分 EMF 和 WMF。常见 EMF 和 EMF+ Dual 科研图使用标准 GDI 记录，按物理画框和参考设备换算尺寸，区分折线与填充多边形，并按字距与基线方向绘制 Unicode 文字。其他图元使用兼容解码器。图元导出到 PDF 等文档时嵌入位图，输出 EMF / WMF 时内嵌 24 位 DIB。复杂的 GDI、EMF+、特殊字体及不支持的记录可能有差异。多页 PDF 可翻页或按页拆分，批量处理首页或首帧，动画与多页 TIFF 不作完整序列输出。
- 标签和缩略图可切换文件。滚轮缩放，拖动平移，双击适应。自动预览按需提升清晰度，也可固定为 72、96、150、300、600、1200 DPI。Shift 临时放大，Ctrl + 0 适应，Page Up / Down 切图。框选后可拖动手柄或内部，方向键移动一个按原图导出 DPI 计算的像素，按住 Shift 移动十个。Ctrl + C 复制 PNG，Ctrl + S 保存，Ctrl + Z 撤销。剪贴板需浏览器授权。
- 颜色、文字、矩形、箭头、测距和选区按文件及页码保留到当前会话结束。没有分辨率时，位图测距以 96 DPI 估算。色觉模拟是屏幕预估，当前页导出包含所选效果。对照图取首页，可等宽或拉伸对齐，使用叠加滑块或高亮，差异框按网格估算相邻区域。任一 RGB 通道相差超过 30 判为变化。
- 体检可换边、拖动浮动和复制报告。字体嵌入只检查可识别的 PDF 对象。EPS 先转成 PDF，可能发生字体替换。覆盖率为图像框网格估算，白边为预览估算。在「期刊阈值与导出检查」中可修改参考阈值，不替代具体期刊的投稿规范。转曲、复杂变换、混合色彩及选区需人工复核。
- 宽度可选 85 mm、180 mm 或手动输入，包含四周留白。裁白边按低分辨率白底采样估计，极浅细节需要核对。一键投稿输出 TIFF，在宽度未填时使用 85 mm，DPI 至少为 300。提高位图 DPI 不会增加原始细节。拼版按列表顺序使用各文件的首页，自动添加子图标签。PDF 拆分限 200 页。
- EPS、PDF、SVG 之间转换尽量保留路径。SVG 的矢量转换通过本地 jsPDF 与 svg2pdf.js 完成，过滤活动内容和外部资源，不支持所有字体、样式和特效。SVG 预览按浏览器图片模式解码。**矢量裁切可能保留框外对象，不可用于遮盖敏感内容。** 旋转、翻转、比较、模拟和加标注的文件通过 8 位画布导出。图元和位图没有自动描摹。
- 未编辑且原尺寸时，开启透明及原色保留可直接处理部分 8 / 16 位 PNG 和 TIFF，包括灰度、RGB、ICC 数据及部分 CMYK TIFF。支持常规非交错 PNG 和按条带存储的原始、Deflate 或 LZW TIFF。复杂方向、EXIF、分平面、浮点、调色板、图层等不保证保留。部分 JPEG 可直接提取 ICC 或将 CMYK 像素写入 TIFF。保留原始数据另作备份。JPEG 有损，WebP 可选无损，GIF 最多 256 色。

## 性能与数据范围

只缓存清单中列出的同源静态资源。工作台不上传文件，不持久化原图、文件句柄、预览和导出内容。仅在本机记录界面偏好与最近 15 条处理参数，不记文件名，可清除。切换文件保留有上限的内存缓存；关闭标签、清空或离开时释放缓存引用。浏览器管理内存回收、下载与剪贴板。

- 预览按设备限制为 200 万、500 万或 800 万像素，最长边 6144。预览 LRU 缓存最多 12 项，按像素估算上限 12、40 或 72 MiB。通常另可复用最多 16 MiB 的 EPS 转 PDF 中间结果及最近一次 8 MiB 以内的导出。低内存模式禁用这两项。拖动缩放停止 350 ms 后按需提高预览 DPI。
- 设备资源充足且文件、DPI 等条件合适时，批量最多并行两项。其余逐项执行。每个渲染 Worker 最多运行 60 秒，整项操作上限 180 秒。可保留目录、查看进度和重试失败项。在支持目录写入的浏览器中可授权输出目录，已有文件自动加序号。取消后已写入文件仍会保留。
- 每次最多 40 个输入文件，单文件 50 MiB。常规栅格导出 2400 万像素，单边 16384，ZIP 源数据合计最多 100 MiB；节省内存模式常规栅格处理和 ZIP 减半。部分直通转换有独立限制，SVG 解码检查整页。缓存预算不代表整个浏览器进程的内存上限。仅打开可信文件。

## 开发与复测

改动网页资源后，在仓库根目录运行 `node 源码/build-offline.mjs` 生成静态资源清单、压缩分块及版本摘要。提交时一并包含 engine-parts 目录。运行 `node 源码/test-resume.cjs` 可模拟损坏分块和网络中断。开发与测试建议使用 Node.js 24。启动上文的 HTTP 服务后，在安装 Playwright 与 Microsoft Edge 的环境中运行 `node 源码/test-offline.cjs`。也可以将已部署的工作台网址（以 / 结尾）作为参数。脚本以合成数据验证缓存清单、断网重开、EPS 导出、EMF 画框和文字、透明 TIFF、投稿宽度、16 位往返、ZIP、线程回收及网络请求范围。

## 第三方组件与对应源码


下列文件按原 npm 包分发。可使用所列版本的 `npm pack` 取回上游包。各项目的源代码及构建脚本可从以下链接免费下载。

| 本目录文件 | 包、许可证与源码 |
| --- | --- |
| vendor/gs/gs.js、gs.wasm | [@okathira/ghostpdl-wasm 1.1.0](https://www.npmjs.com/package/@okathira/ghostpdl-wasm/v/1.1.0) · [AGPLv3](LICENSE) · [对应工作流及编译脚本](https://github.com/okathira-dev/ghostpdl-wasm/tree/a62b7d686b21cf88f6425b3e989d1062b9af4256) · [GhostPDL 对应源码](https://github.com/ArtifexSoftware/ghostpdl/tree/2d6e764c1f4a73520ed6de6dd3fa78ad30cd6a63) |
| vendor/mupdf/ 下的 JS 和 WASM | [mupdf 1.28.6](https://www.npmjs.com/package/mupdf/v/1.28.6) · [AGPLv3+](vendor/mupdf/LICENSE) · [对应源码及子模块](https://github.com/ArtifexSoftware/mupdf/tree/1.28.6) · [构建说明](https://github.com/ArtifexSoftware/mupdf/blob/1.28.6/platform/wasm/BUILDING.md) |
| vendor/fflate/browser.js | [fflate 0.8.2 源码](https://github.com/101arrowz/fflate/tree/v0.8.2) · [MIT](vendor/fflate/LICENSE) |
| vendor/gifenc/gifenc.esm.js | [gifenc 1.0.3，包内含 src](https://registry.npmjs.org/gifenc/-/gifenc-1.0.3.tgz) · [MIT](vendor/gifenc/LICENSE.md) |
| vendor/jspdf | [jsPDF 4.2.1](https://www.npmjs.com/package/jspdf/v/4.2.1) · [MIT](vendor/jspdf/LICENSE) |
| vendor/svg2pdf | [svg2pdf.js 2.9.0](https://www.npmjs.com/package/svg2pdf.js/v/2.9.0) · [MIT](vendor/svg2pdf/LICENSE) |
| vendor/rtf | [rtf.js 3.0.9](https://www.npmjs.com/package/rtf.js/v/3.0.9) 的 EMFJS、WMFJS · [MIT](vendor/rtf/LICENSE) |
| vendor/webp | [@jsquash/webp 1.5.0](https://www.npmjs.com/package/@jsquash/webp/v/1.5.0) 编码器与 meta.js · [Apache 2.0](vendor/webp/LICENSE) · [libwebp](vendor/webp/COPYING.txt) · [专利声明](vendor/webp/PATENTS.txt) |

重建渲染引擎时请使用上述版本、递归获取其子模块，按各自构建说明编译并将产物放入对应 vendor 子目录。网页自有脚本直接以可读源码运行。

## 整图排版预检

1. 在「图片体检」里选 85 mm、180 mm 或输入最终栏宽。字号与线宽按整图等比例缩放，位图有效 DPI 按原始像素折算。预检宽度独立于导出设置。
2. 按目标期刊修改最低字号、线宽和 DPI。默认参考值为 7 pt、0.3 pt、300 DPI。点击「定位最小字号」居中查看，点击「高亮风险」用红框标出小字、橙框标出细线。预检框只显示在预览上。
3. 点击「批量体检 CSV」检查文件列表里的原图，每个文件取首页或首帧。报告包含栏宽、阈值、测量方式和风险区域数。Error 列记录单文件失败，Partial 表示只分析了部分区域。报告采用 UTF-8 BOM，可用 Excel 打开。

有文字和描边对象时优先读取对象。缺少某类对象时，在本机用最长边不超过 1800 像素的预览估算该项，根据文字基线和字形高度估计字号。估算细线时会考虑抗锯齿边缘和部分独立斜线。重复的细长柱可能被当作线条。每类最多记录 2048 个区域。object 表示对象值，estimate 表示估算，unknown 表示未检出。图片不会上传，无需下载 OCR 模型。低对比度、孤立字符、旋转文字、公式、交叉线条和复杂背景都可能误检或漏检。混合图内的位图小字可能被忽略。请人工复核估算值和空白项。

网页预览与批量体检使用的采样分辨率可能不同。批量体检每次最多 40 个文件，按原图方向检查。
