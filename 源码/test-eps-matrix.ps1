# SPDX-License-Identifier: AGPL-3.0-only
# Windows PowerShell 5.1 -STA. Generate the samples with test-eps-matrix.cjs write first.
param([Parameter(Mandatory)][string]$Application,[Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$app=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Application).Path)
$method=$app.GetType('EpsReader.EpsRaster').GetMethod('Render')
$token=[Threading.CancellationToken]::None
$failed=0
for($i=0;$i -lt 500;$i++){
    try{
        $img=$method.Invoke($null,[object[]]@("$Folder/$i.eps",$null,900.0,600.0,1.0,72,$token))
        $b=$img.Bitmap
        $pixel=New-Object byte[] 4
        $b.CopyPixels([Windows.Int32Rect]::new(120,60,1,1),$pixel,4,0)
        if($b.PixelWidth -ne 240 -or $b.PixelHeight -ne 120 -or $pixel[2] -ne 255 -or $pixel[0] -or $pixel[1]){throw 'geometry or center color'}
    }catch{Write-Output "FAIL $i $($_.Exception.GetBaseException().Message)";$failed++}
    if(($i+1)%100 -eq 0){Write-Output "Checked $($i+1) samples"}
}
if($failed){throw "$failed failures"}
'PASS 500 WPF EPS previews, dimensions and center color'
