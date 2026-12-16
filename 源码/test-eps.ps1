# SPDX-License-Identifier: AGPL-3.0-only
# Windows PowerShell 5.1 (WPF / .NET Framework), Node.js
param([string]$Application=(Join-Path (Split-Path $PSScriptRoot) 'EPS Figure Studio.exe'),[string]$LocalFile,[string]$SampleFolder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase,System.Drawing
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Application).Path)
$render=$asm.GetType('EpsReader.EpsRaster').GetMethod('Render')
$converter=$asm.GetType('EpsReader.ImageConversion').GetMethod('ConvertFile')
$token=[Threading.CancellationToken]::None
$cases=& node -e "for(const [name,data,pt=[100,50]] of require(process.argv[1]))console.log(JSON.stringify({name,data:data.toString('base64'),pt}))" "$PSScriptRoot/test-eps.cjs"
if($LASTEXITCODE){throw 'Unable to generate EPS samples'}
$folder=Join-Path ([IO.Path]::GetTempPath()) ('eps-cases-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $folder
$failed=0
try{
 foreach($line in $cases){
  $c=$line|ConvertFrom-Json
  $src=Join-Path $folder $c.name
  [IO.File]::WriteAllBytes($src,[Convert]::FromBase64String($c.data))
  try{
    $img=$render.Invoke($null,[object[]]@([string]$src,$null,900.0,600.0,1.0,72,$token))
    if($c.name -eq 'scaled-type3.eps'){
      $q=$asm.GetType('EpsReader.Quality').GetMethod('Inspect').Invoke($null,[object[]]@([string]$src,$token))
      if($q.ReportText('test.eps') -notmatch '\b16[.,]00 pt'){throw "Type 3 size mismatch: $($q.ReportText('test.eps'))"}
    }
    if($c.name -eq 'child-only.eps' -and !$img.AutoRecovered){throw 'Child bounds were reused'}
    if(!$c.pt -or [Math]::Abs($img.WidthPoints-$c.pt[0]) -gt 0.001 -or [Math]::Abs($img.HeightPoints-$c.pt[1]) -gt 0.001){throw 'Unexpected page size'}
    if($img.Bitmap.PixelWidth -ne [Math]::Floor($c.pt[0]+0.5) -or $img.Bitmap.PixelHeight -ne [Math]::Floor($c.pt[1]+0.5)){throw "Preview size mismatch: $($img.Bitmap.PixelWidth) x $($img.Bitmap.PixelHeight)"}
    $path=$converter.Invoke($null,[object[]]@([string]$src,[string]$folder,'png',144,$token))
    $png=[Drawing.Bitmap]::new($path)
    try{
     if($png.Width -ne 2*$c.pt[0] -or $png.Height -ne 2*$c.pt[1]){throw 'PNG size mismatch'}
     if($c.pt[0] -eq 100 -and ($png.GetPixel(8,92).B -lt 240 -or $png.GetPixel(8,92).R -gt 20 -or $png.GetPixel(192,8).G -gt 20 -or $png.GetPixel(192,8).R -lt 240)){throw 'Wrong pixel colors'}
    }finally{$png.Dispose()}
    if($c.name -eq 'missing.eps'){
      $report=$asm.GetType('EpsReader.Quality').GetMethod('Inspect').Invoke($null,[object[]]@([string]$src,$token))
      if($report.ReportText('test') -notmatch 'MissingEquationFontXYZ .* Courier'){throw 'Font fallback not reported'}
      if(!$report.Audit.Substituted.Count){throw 'Missing font location lost'}
    }
    if($c.name -eq 'curves.eps'){
      $pixels=[Drawing.Bitmap]::new($path)
      try{
        if($pixels.GetPixel(240,90).G -ne 0 -or $pixels.GetPixel(240,90).R -ne 255 -or $pixels.GetPixel(4,4).R -ne 255){throw 'Clip or fill lost'}
        $blue=$pixels.GetPixel(90,90)
        if($blue.B -le $blue.R){throw 'Curves lost'}
      }finally{$pixels.Dispose()}
    }
    if($c.name -eq 'frame.eps'){
      foreach($fmt in 'eps','epsf','epsi'){
        $copy=$converter.Invoke($null,[object[]]@([string]$src,[string]$folder,[string]$fmt,144,$token))
        $reopened=$render.Invoke($null,[object[]]@([string]$copy,$null,900.0,600.0,1.0,72,$token))
        if($reopened.WidthPoints -ne 200 -or $reopened.HeightPoints -ne 100){throw "Lost page margins in $fmt"}
        $pixels=$converter.Invoke($null,[object[]]@([string]$copy,[string]$folder,'png',72,$token))
        $roundtrip=[Drawing.Bitmap]::new($pixels)
        try{
          if($roundtrip.GetPixel(60,55).G -ne 0 -or $roundtrip.GetPixel(60,55).R -ne 255 -or $roundtrip.GetPixel(2,2).G -ne 255){throw "Incorrect content position in $fmt"}
        }finally{$roundtrip.Dispose()}
      }
    }
    "PASS $($c.name)"
  }catch{
    $message=$_.Exception.GetBaseException().Message
    if(!$c.pt -and $message -match 'EPS'){ "PASS $($c.name) rejected";continue }
    "FAIL $($c.name): $message"; $failed++
  }
 }
 $current=$asm.GetType('EpsReader.EpsFonts').GetField('Current')
 $original=$current.GetValue($null)
 try{
   $badBox=Join-Path $folder 'misplaced.eps'
   [IO.File]::WriteAllText($badBox,"%!PS-Adobe-3.0 EPSF-3.0`n%%BoundingBox: 500 500 600 600`n%%EndComments`n-20 10 120 45 rectfill showpage`n",[Text.Encoding]::ASCII)
   $auto=$render.Invoke($null,[object[]]@([string]$badBox,$null,900.0,600.0,1.0,72,$token))
   if(!$auto.AutoRecovered -or $auto.Bitmap.PixelWidth -ne 122 -or $auto.Bitmap.PixelHeight -ne 47){throw 'Disjoint recovery failed'}
   $output=$converter.Invoke($null,[object[]]@([string]$badBox,[string]$folder,'png',144,$token))
   $back=[Drawing.Bitmap]::new($output)
   try{
     if($back.Width -ne 244 -or $back.Height -ne 94 -or $back.GetPixel(122,47).R -gt 10){throw 'Recovery lost on export'}
   }finally{$back.Dispose()}
   $aliases=$original.WithAlternatives('a',[string[]]@('Georgia-Italic','CambriaMath','DejaVuSans/invalid'))
   $aliases=$aliases.WithAlternatives('b',[string[]]@('DejaVuSans-Bold'))
   if($aliases.Alternatives('a').Length -ne 1 -or $aliases.Alternatives('b').Length -ne 1 -or $aliases.Alternatives('c').Length){throw 'Font alias scope'}
   'PASS misplaced EPS preview, export and font alias scope'
   $current.SetValue($null,$original.WithMode(2))
   $source=Join-Path $folder 'recover.eps'
   [IO.File]::WriteAllText($source,"%!PS-Adobe-3.0 EPSF-3.0`n%%EndComments`ninitgraphics -20 10 120 45 rectfill showpage`n",[Text.Encoding]::ASCII)
   $fixed=$render.Invoke($null,[object[]]@([string]$source,$null,900.0,600.0,1.0,72,$token))
   if($fixed.Bitmap.PixelWidth -ne 122 -or $fixed.Bitmap.PixelHeight -ne 47){throw 'Wrong recovered bounds'}
   $pixel=New-Object byte[] 4
   $fixed.Bitmap.CopyPixels([Windows.Int32Rect]::new(60,20,1,1),$pixel,4,0)
   if($pixel[1] -gt 10){throw 'Recovered EPS ink shifted'}
   $fixed.Bitmap.CopyPixels([Windows.Int32Rect]::new(0,0,1,1),$pixel,4,0)
   if($pixel[1] -lt 240){throw 'Lost margin in recovered EPS'}
   'PASS EPS bounds recovery'
 }finally{$current.SetValue($null,$original)}
 if($SampleFolder){
   $samples=@(Get-ChildItem -LiteralPath $SampleFolder -File -Filter '*.eps')
   if(!$samples.Count){throw 'Empty sample folder'}
   foreach($sample in $samples){
     $img=$render.Invoke($null,[object[]]@([string]$sample.FullName,$null,900.0,600.0,1.0,72,$token))
     if($img.Bitmap.PixelWidth -lt 1 -or $img.Bitmap.PixelHeight -lt 1){throw "Empty preview: $($sample.Name)"}
     $pdf=$converter.Invoke($null,[object[]]@([string]$sample.FullName,[string]$folder,'pdf',300,$token))
     $back=$render.Invoke($null,[object[]]@([string]$pdf,$null,900.0,600.0,1.0,72,$token))
     if([Math]::Abs($img.WidthPoints-$back.WidthPoints) -gt 0.011 -or [Math]::Abs($img.HeightPoints-$back.HeightPoints) -gt 0.011){throw "PDF size changed: $($sample.Name)"}
   }
   "PASS $($samples.Count) extra EPS previews and PDF round trips"
 }
 if($LocalFile){
   $img=$render.Invoke($null,[object[]]@((Resolve-Path -LiteralPath $LocalFile).Path,$null,900.0,600.0,1.0,72,$token))
   "Local EPS: $($img.WidthPoints) x $($img.HeightPoints) pt"
 }
 if($failed){throw "$failed EPS cases failed"}
}finally{
 $full=(Resolve-Path -LiteralPath $folder).Path
 if([IO.Path]::GetDirectoryName($full) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and [IO.Path]::GetFileName($full) -match '^eps-cases-[0-9a-f]{32}$'){Remove-Item -LiteralPath $full -Recurse -Force}
}
