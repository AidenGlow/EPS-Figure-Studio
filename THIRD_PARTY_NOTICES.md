# EPS Figure Studio · Windows 随附组件与源码

本程序的自有软件按 AGPL-3.0-only 发布。第三方组件保留上游的著作权及许可。应用范围见 LICENSING.md。Windows 版和网页工作台使用不同的渲染组件版本。

## Windows v1.13.2

程序源码和构建脚本
https://github.com/AidenGlow/EPS-Figure-Studio/archive/refs/tags/v1.13.2.zip

在 Windows 上按 README.md 的构建步骤操作。源码中的 源码/构建.ps1 打包桌面端，源码/构建文档组件.ps1 使用 PyInstaller 打包 源码/figure_tools.py。上游源码、构建配置与许可入口如下。

### Ghostscript 10.08.0

Copyright Artifex Software, Inc. and contributors. 使用 GNU AGPL v3 发行版。程序调用 gswin64c.exe 和 gsdll64.dll。随附 AGPL-3.0.txt、licenses/Ghostscript-components.txt。
https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/download/gs10080/ghostscript-10.08.0.tar.xz
https://github.com/ArtifexSoftware/ghostpdl-downloads/releases/tag/gs10080

### PyMuPDF 1.27.2.2 和 MuPDF 1.27.2

Copyright Artifex Software, Inc. and contributors. 使用 GNU AGPL v3 发行版。文档组件使用 CPython 3.10 Windows x64 wheel。上游源发行包内的 setup.py 指定下列 MuPDF 源码。随附 AGPL-3.0.txt、licenses/MuPDF-components.txt。
https://files.pythonhosted.org/packages/f1/32/f6b645c51d79a188a4844140c5dabca7b487ad56c4be69c4bc782d0d11a9/pymupdf-1.27.2.2.tar.gz
https://mupdf.com/downloads/archive/mupdf-1.27.2-source.tar.gz
https://pypi.org/project/PyMuPDF/1.27.2.2/#files

### libwebp 1.6.0

Copyright Google LLC and contributors. 随附 cwebp.exe、dwebp.exe、COPYING.txt 和 PATENTS.txt，详见原始 BSD 许可及专利声明。
https://github.com/webmproject/libwebp/tree/v1.6.0
https://storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0-windows-x64.zip

### Python 3.10.9 和 PyInstaller 6.17.0

Copyright Python Software Foundation and contributors. Python 及其第三方声明见 licenses/Python-3.10.9.txt。官方 Windows 嵌入版归档中的 LICENSE.txt 为该文本的来源。
https://www.python.org/ftp/python/3.10.9/Python-3.10.9.tar.xz
https://www.python.org/ftp/python/3.10.9/python-3.10.9-embed-amd64.zip

Copyright PyInstaller Development Team and contributors. PyInstaller 的授权和 bootloader 例外见 licenses/PyInstaller-6.17.0.txt。
https://github.com/pyinstaller/pyinstaller/tree/v6.17.0

两个 components.txt 汇集相应上游源码包内的组件声明，可能包含可选组件。各声明仅适用于各自的材料。

### 运行环境

Windows 10/11 x64、.NET Framework 和 Microsoft Visual C++ x64 运行库由使用者系统提供。v1.13.2 不捆绑微软运行库。需要时可在微软官方网站安装。
https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist

## v1.4.0 至 v1.6.1 的历史分发补充说明

这五个 Windows 版本使用上述 Ghostscript、PyMuPDF、MuPDF 与 libwebp 版本。原资料误将 libwebp 写为 1.6.1。旧包内 Python-LICENSE.txt 错误地引用了本机构建环境中的无关文本，请使用本仓库 licenses/Python-3.10.9.txt 中的 Python 许可与通知。历史发行包可能包含 OpenSSL，相关声明随 Python 许可提供。

This product includes software developed by the OpenSSL Project for use in the OpenSSL Toolkit. This product includes cryptographic software written by Eric Young (eay@cryptsoft.com). This product includes software written by Tim Hudson (tjh@cryptsoft.com).

旧包曾含微软运行库文件，相关权利归原权利人。本声明不对第三方文件另行授权。此前版本的自有材料授权见 LICENSING.md，源码按版本在以下页面获取。
https://github.com/AidenGlow/EPS-Figure-Studio/blob/main/LICENSING.md#源码获取

## 网页工作台

网页工作台的 JavaScript 源码、对应 WebAssembly 源码、构建脚本与依赖许可见
https://github.com/AidenGlow/EPS-Figure-Studio/tree/main/docs/app
