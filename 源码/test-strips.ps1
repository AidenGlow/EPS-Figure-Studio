# SPDX-License-Identifier: AGPL-3.0-only
param([string]$Application,[string]$Folder,[string]$Prefix)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
$asm=[Reflection.Assembly]::LoadFrom((Get-Item -LiteralPath $Application).FullName)
$export=$asm.GetType('EpsReader.FigureFiles').GetMethod('Export')
$opts=[Activator]::CreateInstance($asm.GetType('EpsReader.ExportOptions'))
$token=[Threading.CancellationToken]::None
foreach($mode in 'RGB','RGBA','L'){
 foreach($codec in 'tif','png'){
  $opts.Extension=$codec
  $export.Invoke($null,@("$Folder/$mode.png","$Folder/$Prefix-$mode.$codec",$opts,$null,$token,$false))
  "$mode $codec peak MiB $([math]::Round((Get-Process -Id $PID).PeakWorkingSet64/1MB,1))"
 }
}
if($asm.GetType('EpsReader.StripExport')){
 $cancel=[Threading.CancellationTokenSource]::new()
 $dest="$Folder/$Prefix-cancel.png"
 [IO.File]::WriteAllText($dest,'original')
 $cancel.CancelAfter(25)
 try{$export.Invoke($null,@("$Folder/RGB.png",$dest,$opts,$null,$cancel.Token,$false));throw 'Expected cancellation'}
 catch{if($_.Exception.GetBaseException() -isnot [OperationCanceledException]){throw}}
 if([IO.File]::ReadAllText($dest) -ne 'original' -or (Get-ChildItem "$dest.*.tmp")){throw 'Cancellation cleanup failed'}
 'PASS cancellation'
}
