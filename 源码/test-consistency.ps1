# SPDX-License-Identifier: AGPL-3.0-only
# Generate the folder with test-consistency.py first.
param([string]$Application,[string]$Folder,[string]$A,[string]$B)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
$a1=[Reflection.Assembly]::LoadFrom((Get-Item -LiteralPath $Application).FullName)
$compare=$a1.GetType('EpsReader.ImageComparison').GetMethod('Compare')
$inspect=$a1.GetType('EpsReader.Quality').GetMethod('Inspect')
$token=[Threading.CancellationToken]::None
$window=[Windows.Markup.XamlReader]::Load($a1.GetManifestResourceStream('Compare.xaml'))
if(!$window.FindName('Tolerance')){throw 'missing comparison control'}
foreach($test in @(@(0,5),@(10,3),@(30,1),@(50,0))){
    $pair=$compare.Invoke($null,[object[]]@("$Folder/left.png","$Folder/right.png",$false,$test[0],$token))
    "threshold=$($test[0]) changed=$($pair.ChangedPixels) regions=$($pair.Regions.Count)"
    if($pair.ChangedPixels -ne $test[1]){throw 'threshold mismatch'}
    if($test[0] -eq 0 -and ($pair.Regions.Count -ne 2 -or $pair.Regions[0].Width -ne 3)){throw 'region mismatch'}
}
$pair=$compare.Invoke($null,[object[]]@("$Folder/left.png","$Folder/wide.png",$false,0,$token))
if($pair.Width -ne 132 -or $pair.ChangedPixels -ne 320){throw 'extent mismatch'}
foreach($file in 'objects','mixed'){
    $audit=$inspect.Invoke($null,[object[]]@("$Folder/$file.pdf",$token)).Audit
    $r=$audit.Assess(127,7,.3,300)
    "$file size=$($r.Size) estimated=$($audit.EstimateText) regions=$($audit.Text.Count)"
    if($file -eq 'mixed'){
        if(!$audit.EstimateText -or !$r.Size -or [math]::Abs($r.Size-6) -gt .55 -or $r.Small.Count -ne 1 -or !$audit.Assess(127,6,.3,300).ReviewSize){throw 'mixed missing'}
    }elseif($audit.EstimateText -or $r.Size -ne 10 -or $audit.Text.Count -ne 1){throw 'native duplicate'}
}
if($A -and $B){
    $render=$a1.GetType('EpsReader.EpsRaster').GetMethod('Render')
    $convert=$a1.GetType('EpsReader.ImageConversion').GetMethod('ConvertFile')
    function PixelDigest($bitmap){
        $image=[Windows.Media.Imaging.FormatConvertedBitmap]::new($bitmap,[Windows.Media.PixelFormats]::Bgr24,$null,0)
        $rgb=New-Object byte[] ($image.PixelWidth*$image.PixelHeight*3)
        $image.CopyPixels($rgb,$image.PixelWidth*3,0)
        $hash=[Security.Cryptography.SHA256]::Create()
        try{return [BitConverter]::ToString($hash.ComputeHash($rgb))}
        finally{$hash.Dispose()}
    }
    $work=New-Item -ItemType Directory -Path (Join-Path $Folder ([guid]::NewGuid().ToString('N')))
    foreach($file in @($A,$B)){
        $img=$render.Invoke($null,[object[]]@($file,$null,1200.0,800.0,1.0,300,$token))
        $png=$convert.Invoke($null,[object[]]@($file,$work.FullName,'png',300,$token))
        $export=[Windows.Media.Imaging.BitmapImage]::new([uri]$png)
        if($img.Bitmap.PixelWidth -ne $export.PixelWidth -or $img.Bitmap.PixelHeight -ne $export.PixelHeight -or
                (PixelDigest $img.Bitmap) -ne (PixelDigest $export)){throw 'Preview / 300 DPI PNG mismatch'}
        "PASS preview and PNG $($export.PixelWidth)x$($export.PixelHeight)"
    }
    $pair=$compare.Invoke($null,[object[]]@($A,$B,$true,0,$token))
    "EPS $($pair.Width)x$($pair.Height) changed=$($pair.ChangedPixels) regions=$($pair.Regions.Count)"
    $mask=New-Object byte[] ($pair.Width*$pair.Height)
    $pair.Mask.CopyPixels($mask,$pair.Width,0)
    $sha=[Security.Cryptography.SHA256]::Create()
    try{ "Mask "+[BitConverter]::ToString($sha.ComputeHash($mask)).Replace('-','').ToLowerInvariant() }
    finally{$sha.Dispose()}
    if(!$pair.ChangedPixels){throw 'EPS pair mismatch'}
}
'PASS'
