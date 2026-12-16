# SPDX-License-Identifier: AGPL-3.0-only
# Use only with your own build. Run under PowerShell 7 on Windows x64.
param([string]$Application = (Join-Path (Split-Path $PSScriptRoot) 'EPS Figure Studio.exe'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Application).Path)
function Confirm-NoticeArchive([string]$resource, [hashtable]$expected) {
    $archive = [IO.Compression.ZipArchive]::new($assembly.GetManifestResourceStream($resource),[IO.Compression.ZipArchiveMode]::Read)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.Name -match '^(api-ms-win-.*|ucrtbase|msvcp14.*|vcruntime14.*|concrt14.*|libssl.*|libcrypto.*)\.dll$') {
                throw "Unexpected redistributable in $resource — $($entry.FullName)"
            }
        }
        foreach ($name in $expected.Keys) {
            $entry = $archive.GetEntry($name)
            if (!$entry) { throw "Missing $name in $resource" }
            $stream = $entry.Open()
            try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $root $expected[$name])).Hash) { throw "Mismatched $name" }
        }
        Write-Output "$resource checked $($expected.Count) files"
    } finally { $archive.Dispose() }
}
$runtime = @{
    'LICENSE'='LICENSE'; 'AGPL-3.0.txt'='Ghostscript/AGPL-3.0.txt'
    'LICENSING.md'='LICENSING.md'; 'THIRD_PARTY_NOTICES.md'='THIRD_PARTY_NOTICES.md'
    'COPYING.txt'='WebP/COPYING.txt'; 'PATENTS.txt'='WebP/PATENTS.txt'
    'gswin64c.exe'='Ghostscript/gswin64c.exe'; 'gsdll64.dll'='Ghostscript/gsdll64.dll'
    'cwebp.exe'='WebP/cwebp.exe'; 'dwebp.exe'='WebP/dwebp.exe'
}
foreach ($name in 'Python-3.10.9.txt','PyInstaller-6.17.0.txt','Ghostscript-components.txt','MuPDF-components.txt') {
    $runtime["licenses/$name"]="licenses/$name"
}
Confirm-NoticeArchive 'Runtime.zip' $runtime
Confirm-NoticeArchive 'Figures.zip' @{
    'AGPL-3.0.txt'='LICENSE'
    'Python-LICENSE.txt'='licenses/Python-3.10.9.txt'
    'PyInstaller-6.17.0.txt'='licenses/PyInstaller-6.17.0.txt'
}
if (!(Select-String -LiteralPath "$root/licenses/Python-3.10.9.txt" -Pattern 'Python Software Foundation License Version 2' -Quiet)) {
    throw 'Python license missing'
}
if ($assembly.GetManifestResourceNames() -notcontains 'Licenses.xaml') { throw 'License viewer missing' }
foreach ($name in 'Ghostscript/AGPL-3.0.txt','docs/app/LICENSE') {
    if ((Get-Content -Raw -LiteralPath "$root/$name") -cne (Get-Content -Raw -LiteralPath "$root/LICENSE")) { throw "AGPL mismatch $name" }
}
Write-Output 'License and runtime checks passed'
