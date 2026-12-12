param([Parameter(Mandatory)][string]$OutputDir)
$ErrorActionPreference = 'Stop'
$build = Join-Path $OutputDir 'build'
$dist = Join-Path $OutputDir 'dist'
$excluded = @('PIL','numpy','pandas','scipy','matplotlib','fontTools','tkinter','IPython','pytest','setuptools','cv2','torch','lxml','notebook','sklearn','cryptography','_ssl','_hashlib')
$arguments = foreach ($name in $excluded) { '--exclude-module', $name }
& python -m PyInstaller --noconfirm --log-level ERROR --noupx --onedir --name FigureTools --distpath $dist --workpath $build --specpath $OutputDir @arguments (Join-Path $PSScriptRoot 'figure_tools.py')
if ($LASTEXITCODE -ne 0) { throw 'PDF / SVG 组件构建失败' }
$package = Join-Path $dist 'FigureTools'
$root = Split-Path $PSScriptRoot
Copy-Item -LiteralPath (Join-Path $root 'licenses\Python-3.10.9.txt') -Destination (Join-Path $package 'Python-LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $package 'AGPL-3.0.txt')
Copy-Item -LiteralPath (Join-Path $root 'licenses\PyInstaller-6.17.0.txt') -Destination $package
$zip = [IO.Compression.ZipFile]::Open((Join-Path $OutputDir 'Figures.zip'), 'Create')
try {
    foreach ($file in Get-ChildItem -LiteralPath $package -File -Recurse) {
        # Use Windows UCRT and the separately installed Visual C++ runtime.
        if ($file.Name -match '^(api-ms-win-.*|ucrtbase|msvcp14.*|vcruntime14.*|concrt14.*)\.dll$') { continue }
        $entry = [IO.Path]::GetRelativePath($package,$file.FullName).Replace('\','/')
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$entry)
    }
} finally { $zip.Dispose() }
