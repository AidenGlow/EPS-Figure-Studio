param([string]$FiguresArchive, [string]$OutputFile)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationCore', 'PresentationFramework', 'WindowsBase') | ForEach-Object {
    '/reference:' + (Join-Path $fx "WPF\$_.dll")
}
$root = Split-Path $PSScriptRoot
$app = if ($OutputFile) { $OutputFile } else { Join-Path $root 'EPS Figure Studio.exe' }
$tempDir = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('eps-figure-studio-build-' + [guid]::NewGuid().ToString('N')))).FullName
try {
    if (!$FiguresArchive) {
        & python -c 'import sys, importlib.metadata as m; sys.exit(0 if sys.version_info[:3]==(3,10,9) and m.version("PyInstaller")=="6.17.0" and m.version("PyMuPDF")=="1.27.2.2" else 1)'
        if ($LASTEXITCODE) { throw '本发行版许可清单使用 Python 3.10.9、PyInstaller 6.17.0、PyMuPDF 1.27.2.2。更换依赖时请同步更新许可与取源清单。' }
        & (Join-Path $PSScriptRoot '构建文档组件.ps1') -OutputDir $tempDir
        $FiguresArchive = Join-Path $tempDir 'Figures.zip'
    }
    $figures = [IO.Compression.ZipFile]::OpenRead($FiguresArchive)
    try {
        $notices = @{'Python-LICENSE.txt'='licenses\Python-3.10.9.txt';'AGPL-3.0.txt'='LICENSE';'PyInstaller-6.17.0.txt'='licenses\PyInstaller-6.17.0.txt'}
        foreach ($name in $notices.Keys) {
            $entry = $figures.GetEntry($name)
            if (!$entry) { throw "文档组件缺少 $name" }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $actual = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $expected = [IO.File]::ReadAllText((Join-Path $root $notices[$name]))
            if ($actual -cne $expected) { throw "文档组件许可文本不匹配 $name" }
        }
        foreach ($entry in $figures.Entries) {
            if ($entry.Name -match '^(api-ms-win-.*|ucrtbase|msvcp14.*|vcruntime14.*|concrt14.*|libcrypto.*|libssl.*)\.dll$') { throw "文档组件含未计划分发的库 $($entry.Name)" }
        }
    } finally { $figures.Dispose() }
    $archive = Join-Path $tempDir 'Runtime.zip'
    $zip = [IO.Compression.ZipFile]::Open($archive, 'Create')
    try {
        $assets = [ordered]@{}
        foreach ($name in @('gswin64c.exe', 'gsdll64.dll', 'AGPL-3.0.txt')) { $assets[$name] = Join-Path $root "Ghostscript\$name" }
        foreach ($name in @('cwebp.exe', 'dwebp.exe', 'COPYING.txt', 'PATENTS.txt')) { $assets[$name] = Join-Path $root "WebP\$name" }
        foreach ($name in @('LICENSE','LICENSING.md','THIRD_PARTY_NOTICES.md')) {
            $assets[$name] = Join-Path $root $name
        }
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root 'licenses') -File -Filter '*.txt') {
            $assets["licenses/$($file.Name)"] = $file.FullName
        }
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root '示例') -File -Filter '*.eps') {
            $assets["示例/$($file.Name)"] = $file.FullName
        }
        $assets['使用说明.md'] = Join-Path $root '使用说明.md'
        foreach ($entry in $assets.GetEnumerator()) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $zip.Dispose() }
    $exe = Join-Path $tempDir 'EPS Figure Studio.exe'
    $icon = Join-Path $PSScriptRoot '阅读器.ico'
    $resources = @("/win32icon:$icon", "/resource:$icon,Reader.ico", "/resource:$archive,Runtime.zip")
    $resources += "/resource:${FiguresArchive},Figures.zip"
    foreach ($name in @('Theme.xaml', 'Reader.xaml', 'Batch.xaml', 'Compare.xaml','Quality.xaml','Settings.xaml','Licenses.xaml')) { $resources += "/resource:$(Join-Path $PSScriptRoot $name),$name" }
    $refs += @('/reference:System.Net.Http.dll','/reference:System.Web.Extensions.dll')
    $code = Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | ForEach-Object { $_.FullName }
    & (Join-Path $fx 'csc.exe') /nologo /optimize+ /target:winexe /platform:x64 /codepage:65001 "/out:$exe" /reference:System.Xaml.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.Configuration.dll @resources @refs @code
    if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }
    Copy-Item -LiteralPath $exe -Destination $app -Force
    Write-Output $app
} finally {
    $parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($tempDir) -eq $parent -and [IO.Path]::GetFileName($tempDir) -match '^eps-figure-studio-build-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $tempDir -Recurse -Force
    }
}
