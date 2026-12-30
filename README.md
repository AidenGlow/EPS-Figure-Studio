# EPS Figure Studio · 在线 EPS 阅读器与 Windows 科研图片转换工具

**免费打开 EPS，检查公式和字体，批量转换论文插图。** 支持浏览器和 Windows，图片留在本机。

**Free EPS viewer and converter for Windows and the web.** Inspect equations, compare revisions and export publication figures locally.

**[网页版 · 在线打开 EPS](https://aidenglow.github.io/EPS-Figure-Studio/app/)**　|　**[下载 v1.13.2 · Windows x64 EXE](https://github.com/AidenGlow/EPS-Figure-Studio/releases/latest/download/EPS-Figure-Studio-Windows-x64.exe)**　|　[Microsoft Store](https://apps.microsoft.com/detail/9NL3NT25GMFN)　|　[官网](https://aidenglow.github.io/EPS-Figure-Studio/)　|　[EPS 打开与转换教程](https://aidenglow.github.io/EPS-Figure-Studio/eps/)　|　[源码 ZIP](https://github.com/AidenGlow/EPS-Figure-Studio/archive/refs/tags/v1.13.2.zip)

[English guide](https://aidenglow.github.io/EPS-Figure-Studio/en/) · [Open EPS online](https://aidenglow.github.io/EPS-Figure-Studio/app/#lang=en) · [PDF to TIFF & DPI calculator](https://aidenglow.github.io/EPS-Figure-Studio/en/#calculator)

**[放大对比 PNG 与 SVG](https://aidenglow.github.io/EPS-Figure-Studio/eps-converter/)** · **[Compare real EPS exports](https://aidenglow.github.io/EPS-Figure-Studio/en/eps-converter/)** · [Sample EPS](docs/app/sample.eps) · [PNG](docs/assets/response.png) · [PDF](docs/assets/response.pdf) · [SVG](docs/assets/response.svg)

[![EPS Figure Studio — Open EPS, check fonts and annotate figures on Windows](docs/assets/eps-viewer.png)](https://aidenglow.github.io/EPS-Figure-Studio/app/)

**常用工具**　[EPS 转 PNG](https://aidenglow.github.io/EPS-Figure-Studio/app/#format=png) · [EPS 转 PDF](https://aidenglow.github.io/EPS-Figure-Studio/app/#format=pdf) · [PDF 转 TIFF 和投稿尺寸计算器](https://aidenglow.github.io/EPS-Figure-Studio/pdf-to-tiff/)

[网页版](https://aidenglow.github.io/EPS-Figure-Studio/app/) 支持 PWA 离线运行、科研图片投稿检查、多图拼版、PDF 拆分、矢量转换和批量处理，文件不会上传。首次访问请等待离线资源就绪。[网页说明与限制](docs/app/README.md) · [离线回归测试](源码/test-offline.cjs)。

**v1.13.2**　旧版 Windows 应用可通过原更新入口升级。已有离线应用可继续使用，后续版本请从新网址安装。详见[使用说明](使用说明.md)。

## 开源许可与对应源码

© 2026 AidenGlow。桌面版和网页工作台的自有软件、构建脚本、应用图标和随附示例按 [GNU AGPL 第 3 版](LICENSE)（AGPL-3.0-only）提供，可依条款修改和再分发，不提供担保。授权涵盖此前已发布版本的自有材料。其他官网页面、第三方组件和用户科研图片不在此授权范围内。

[中英文授权声明与历史版本范围](LICENSING.md) · [Windows 组件与源码](THIRD_PARTY_NOTICES.md) · [网页依赖与源码](docs/app/README.md#第三方组件与对应源码) · [历史对应源码](LICENSING.md#源码获取)

Original desktop and web application software, build scripts, icons and examples, including previous releases, are available under AGPL-3.0-only, without warranty. See [license scope](LICENSING.md) and [third-party notices](THIRD_PARTY_NOTICES.md).

## v1.8.0 · 改进字号和线宽估算

桌面版和网页版均改用整行文字的基线和字形高度估算字号，减少括号、大小写混排和重复散点对结果的影响。线宽估算考虑抗锯齿边缘，并支持部分独立斜线。全部计算在本机完成。

Windows 和网页版支持按 85 mm、180 mm 或自定义栏宽检查整图。可定位最小字号、高亮过小文字与过细线条、自定义字号、线宽和 DPI 阈值，并批量导出 CSV。没有可解析对象时尝试像素估算，结果需人工核对。[查看方法与限制](使用说明.md#整图排版预检)

## 开源与运行环境

设置中新增离线许可阅读器、本版源码和微软运行库入口。更正旧版 Python 许可文件，补充依赖声明。Windows 版不再打包系统运行库，首次使用时如遇缺少 DLL，请从[微软官方页面](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)安装 Visual C++ x64 运行库。

## 显示与加载

Windows 与网页版统一了浮点灰度 TIFF 的预览亮度和无 ICC 的常规 CMYK 样本换算。网页版修复 TIFF 方向及 WMF 物理尺寸，支持渲染组件分块缓存与失败重试。桌面版改善了图元文件中小字和细线的显示。

## Windows 版

EPS Figure Studio 是一款支持中英文主界面的 Windows 桌面应用，可直接打开 **EPS、EPSF、EPSI**，批量将 EPS 转成 PNG、JPEG、TIFF、BMP、PDF 或 SVG。支持图片转 EPS、局部导出、标注测距和两版差异高亮。

**支持打开和双向转换**　EPS / EPSF / EPSI · PDF · SVG · PNG · JPEG / JPG · TIFF / TIF · BMP · GIF · WebP · EMF · WMF

**EPS 字体核对**　打开图片体检查看渲染时报告的字体替换。若数学符号或字形不符，在设置的「EPS 补充字体」中选择与原稿匹配、允许嵌入的可信 TTF 文件。一次最多 12 个，共 16 MiB。按字体内部名称匹配，再次选择会替换之前的选择。关闭程序或刷新网页后清空。嵌入位图、已转曲的公式和自定义编码可能需要在原绘图软件中修正。

## 下载与使用

从 [GitHub 发布页](https://github.com/AidenGlow/EPS-Figure-Studio/releases/latest) 下载 EPS-Figure-Studio-Windows-x64.exe，双击后拖入 EPS 文件或文件夹，也可以点击「查看示例」。单文件程序内置 Ghostscript、文档组件和两个示例，无需另装 Python。

如需双击 .eps 文件直接打开，请将 EXE 放在固定目录，进入「设置 → 注册并选择格式」，再在 Windows 默认应用中选择 EPS Figure Studio。

## 功能

- **多标签与多页 PDF**　Ctrl+Tab 切换文件，Page Up / Page Down 翻页。输入页码按回车跳转，也可以按页拆成独立 PDF。批量转换、对比和拼版仍取首页。
- **编辑与投稿**　旋转、水平或垂直翻转图片，检查灰度与三类色盲模拟。按最终栏宽估算分辨率、字号与描边，一键导出投稿 TIFF。可调节 JPG 与有损 WebP 的压缩质量。
- **多图拼版**　调整子图顺序、列数与编号，按指定宽度和 DPI 导出白底 PNG。
- **处理记录**　仅在当前会话保留最近 100 条导出记录。EN 按钮切换主要界面的语言，部分提示和体检详情仍为中文。

- **格式与画质**　可单独选择 JPG、JPEG、TIF、TIFF 扩展名。JPEG 有损压缩，文档转 TIFF 按 DPI 栅格化。未缩放、未加留白时，支持的位图转 TIFF 或 PNG 可保留 16 位灰度和 ICC 配置，CMYK 图像可导出 CMYK TIFF。

- **缩略图栏**　点击左侧缩略图切换文件。列表按需加载，可在顶部收起。
- **标注与测量**　绘制箭头、矩形、文字，测量毫米和像素距离。按图片保留本次会话的标注，可复制或另存为 PNG。
- **外观与设置**　点击齿轮选择浅色、深色或跟随系统。便携版可手动检查 GitHub 更新或开启自动更新，也可注册到 Windows 默认应用并按格式选择打开方式。
- **批量并行转换**　按处理器数、DPI 和输出文件名分组决定并行数，运行时显示当前任务数。
- **阅读和缩放**　在图片上直接滚动滚轮缩放，按住 Shift 查看 3 倍放大镜。预览支持自动分辨率及 72 至 1200 DPI 的六个固定档位。
- **多格式与自动刷新**　支持批量浏览文件夹，按 Ctrl + Shift + O 选择目录，左右键翻图。支持 EPS、PDF、静态 SVG、PNG、JPEG、TIFF、BMP、GIF、静态 WebP、EMF 和 WMF。外部保存后可自动刷新。多帧位图读取首帧。EMF 按物理画框计算像素，EMF 和 WMF 导出位图时按目标尺寸重新绘制。
- **图片体检**　报告默认停靠在右侧，支持调整宽度、换边、收起和浮动。切换图片或刷新文件后自动更新。可查看尺寸、白边和色彩，检查文档中的字号、描边、字体资源及位图覆盖率，估算位图按 85 和 180 mm 排版的有效 DPI。
- **复制与局部导出**　通过八个控制点和方向键调整选区。可复制图片或导出为以上任一种格式。导出 PDF 时尽量保留文档中的文字和路径，位图按原像素嵌入。
- **两版对比**　跨格式叠加，调节透明度，逐处查看变化。可将整张高亮差异图保存为 PNG。
- **批量转换**　「多格式转换」可在 15 个扩展名间双向转换。[点击官网的格式图查看各方向](https://aidenglow.github.io/EPS-Figure-Studio/#conversion)。EMF、WMF 输出内嵌位图，GIF 与 WebP 输出静态图，EPSI 含单色预览。SVG 保留可转换的矢量路径，文字转轮廓，位图按原像素嵌入。可设置栏宽、裁白边、加留白、保留目录结构及仅重试失败项。

运行环境为 64 位 Windows 10 或 11。快捷键、支持的格式和 DPI 设置见[使用说明](使用说明.md)。

## 从源码构建

使用 Windows x64、.NET Framework 4.x 编译器、WPF、Microsoft Visual C++ x64 运行库和 PowerShell 7。文档组件使用 64 位 Python 3.10.9 构建。建议在独立 Python 环境下从仓库根目录运行以下命令，生成的 `EPS Figure Studio.exe` 位于仓库根目录。

```powershell
python -m pip install PyMuPDF==1.27.2.2 PyInstaller==6.17.0 pyinstaller-hooks-contrib==2025.11
& '.\源码\构建.ps1'
# 可选，使用 PowerShell 7 运行打包后的 EMF 和 PDF 回归测试
& '.\源码\test-desktop.ps1'
& '.\源码\test-licenses.ps1'
```

使用 Python 和 PyMuPDF 运行 `python 源码/test-consistency.py <新样本目录>`，再用 Windows PowerShell 5.1 的 STA 模式运行 `源码/test-consistency.ps1 <程序路径> <样本目录>`，用 Node、Playwright 和 Edge 运行 `node 源码/test-consistency.cjs <样本目录>`。两端使用同一组差值、透明度、尺寸和混合图例样本。可在两条测试命令后追加原始和修改后的 EPS 文件路径，再将桌面测试打印的 Mask 摘要作为网页测试的最后一个参数，核对每个变化像素。

## 随附组件

Windows 程序的源码与构建脚本按版本保存在 [Git 标签](https://github.com/AidenGlow/EPS-Figure-Studio/tags)中。请按所用版本下载源码 ZIP，查看其中的 `源码/构建.ps1` 与 `源码/构建文档组件.ps1`。下面列出 Windows 版的组件版本和取源入口。[网页工具的依赖和构建说明](docs/app/README.md#第三方组件与对应源码)单独列出。

- Ghostscript 10.08.0 提供 EPS 渲染与转换。[AGPL v3 许可证](Ghostscript/AGPL-3.0.txt) · [对应版本源码](https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10080/ghostscript-10.08.0.tar.xz)
- [PyMuPDF 1.27.2.2](https://pypi.org/project/PyMuPDF/1.27.2.2/) 与 MuPDF 1.27.2 处理 PDF、静态 SVG 和文档检查。[AGPL v3 许可证](Ghostscript/AGPL-3.0.txt) · [PyMuPDF 1.27.2.2 源码](https://files.pythonhosted.org/packages/f1/32/f6b645c51d79a188a4844140c5dabca7b487ad56c4be69c4bc782d0d11a9/pymupdf-1.27.2.2.tar.gz) · [MuPDF 1.27.2 源码](https://mupdf.com/downloads/archive/mupdf-1.27.2-source.tar.gz)
- 文档组件由 [PyInstaller](https://pyinstaller.org/) 打包，包含 [Python 运行时](https://www.python.org/downloads/)。Python 许可文本随组件打包。
- libwebp 1.6.0 提供静态 WebP 编解码。[许可证](WebP/COPYING.txt) · [专利声明](WebP/PATENTS.txt) · [对应版本源码](https://github.com/webmproject/libwebp/tree/v1.6.0)

**版本勘误**　v1.4.0 至 v1.6.1 的原说明将 libwebp 写成了 1.6.1。核对五个 Windows 发行包后，确认其中的 `cwebp.exe` 和 `dwebp.exe` 均与 [Google 发布的 Windows x64 版 1.6.0](https://storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0-windows-x64.zip) 对应文件的 SHA-256 一致。
