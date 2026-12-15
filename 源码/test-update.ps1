# SPDX-License-Identifier: AGPL-3.0-only
param([string]$Application,[string]$Folder,[switch]$Online)
$ErrorActionPreference='Stop'
$dir=Join-Path $Folder ([guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $dir
$asm=[Reflection.Assembly]::LoadFrom((Get-Item $Application).FullName)
$type=$asm.GetType('EpsReader.PortableUpdate')
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$parse=$type.GetMethod('Parse',$flags)
$replace=$type.GetMethod('Replace',$flags)
$select=$type.GetMethod('Select',$flags)
function Assert-Rejected([scriptblock]$attempt) {
 try {& $attempt} catch {if($_.Exception.GetBaseException() -is [IO.InvalidDataException]){return};throw}
 throw 'Unsafe update accepted'
}
if($Online){
 $json=(Invoke-WebRequest -UseBasicParsing 'https://api.github.com/repos/AidenGlow/EPS-Reader/releases/latest').Content
 $r=$parse.Invoke($null,@($json))
 $a=$select.Invoke($null,@($r))
 "PASS metadata $($r.tag_name) $($a.name) $($a.size)"
}
$compiler="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$live="$dir\test.exe"
$part="$dir\update.part"
foreach($i in 1,2){
 $source='[assembly:System.Reflection.AssemblyFileVersion("1.0.'+$i+'.0")]class Example{static void Main(){System.Console.ReadLine();}}'
 [IO.File]::WriteAllText("$dir\sample.cs",$source)
 $name=if($i -eq 1){$live}else{$part}
 & $compiler /nologo /target:exe "/out:$name" "$dir\sample.cs"
 if($LASTEXITCODE){throw 'fixture compile failed'}
}
$hash=(Get-FileHash $part).Hash
$previous=(Get-FileHash $live).Hash
$r=$parse.Invoke($null,@('{"tag_name":"v1.0.2","assets":[{"name":"EPS-Reader-Windows-x64.exe","state":"uploaded"}]}'))
$a=$r.assets[0]
$a.size=(Get-Item $part).Length
Assert-Rejected {$select.Invoke($null,@($r))}
Assert-Rejected {$parse.Invoke($null,@('{"tag_name":"v1.0.2","prerelease":true}'))}
Assert-Rejected {$parse.Invoke($null,@('{"tag_name":"v1.0.2/other"}'))}
$a.digest='sha256:'+('0'*64)
Assert-Rejected {$replace.Invoke($null,@($live,$part,$r))}
$a.digest='sha256:'+$hash
foreach($bad in 'v1.0.0','v1.0.1','v1.0.3'){
 $r.tag_name=$bad
 Assert-Rejected {$replace.Invoke($null,@($live,$part,$r))}
}
if((Get-FileHash $live).Hash -ne $previous){throw 'unexpected replacement'}
'PASS rejected prerelease, invalid tag, missing/wrong checksum, downgrade, same and wrong binary version'
$r.tag_name='v1.0.2'
$process=[Diagnostics.Process]::new()
$process.StartInfo=[Diagnostics.ProcessStartInfo]::new($live)
$process.StartInfo.UseShellExecute=$false
$process.StartInfo.CreateNoWindow=$true
$process.StartInfo.RedirectStandardInput=$true
$null=$process.Start()
try{
 Start-Sleep -Milliseconds 250
 if($process.HasExited){throw 'fixture not running'}
 $backup=$replace.Invoke($null,@($live,$part,$r))
 if((Get-FileHash $live).Hash -ne $hash -or (Get-FileHash $backup).Hash -ne $previous){throw 'replacement mismatch'}
 'PASS running executable replaced with verified fixture, backup preserved'
}finally{$process.StandardInput.Close();$null=$process.WaitForExit(3000);$process.Dispose()}
