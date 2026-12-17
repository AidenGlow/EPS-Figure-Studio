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
 $api=$type.GetField('Api',$flags).GetRawConstantValue()
 $json=(Invoke-WebRequest -UseBasicParsing $api -MaximumRedirection 0).Content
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
if($select.Invoke($null,@($r)).name -ne $a.name){throw 'Legacy asset selection failed'}
$dual=$parse.Invoke($null,@('{"tag_name":"v1.0.2","assets":[{"name":"EPS-Reader-Windows-x64.exe","state":"uploaded"},{"name":"EPS-Figure-Studio-Windows-x64.exe","state":"uploaded"}]}'))
foreach($asset in $dual.assets){$asset.size=$a.size;$asset.digest=$a.digest}
if($select.Invoke($null,@($dual)).name -ne 'EPS-Figure-Studio-Windows-x64.exe'){throw 'Preferred asset selection failed'}
$r=$dual
foreach($bad in 'v1.0.0','v1.0.1','v1.0.3'){
 $r.tag_name=$bad
 Assert-Rejected {$replace.Invoke($null,@($live,$part,$r))}
}
if((Get-FileHash $live).Hash -ne $previous){throw 'unexpected replacement'}
'PASS rejected prerelease, invalid tag, missing/wrong checksum, downgrade, same and wrong binary version'
$r.tag_name='v1.0.2'
# Exercise the updater without touching GitHub or modifying an installed app.
Add-Type -AssemblyName System.Net.Http
Add-Type -ReferencedAssemblies System.Net.Http -TypeDefinition @'
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
public sealed class UpdateFixture : HttpMessageHandler {
    public byte[] Bytes;
    public string Mode;
    public int Calls;
    public bool Resumed;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
        int call=++Calls;
        var reply=new HttpResponseMessage(HttpStatusCode.OK);
        int cut=Bytes.Length/2;
        if(Mode=="cancel")return Wait(token);
        if(call==1) {
            // Headers describe a complete asset but the response ends halfway.
            reply.Content=new ByteArrayContent(Bytes,0,cut);
            reply.Content.Headers.ContentLength=Bytes.Length;
        } else {
            Resumed=req.Headers.Range!=null && req.Headers.Range.ToString()=="bytes="+cut+"-";
            if(Mode=="restart"){
                reply.Content=new ByteArrayContent(Bytes);
            }else{
                reply.StatusCode=HttpStatusCode.PartialContent;
                reply.Content=new ByteArrayContent(Bytes,cut,Bytes.Length-cut);
                reply.Content.Headers.ContentRange=new ContentRangeHeaderValue(
                    Mode=="badRange"?cut-1:cut,Bytes.Length-1,Bytes.Length);
            }
        }
        return Task.FromResult(reply);
    }
    static async Task<HttpResponseMessage> Wait(CancellationToken token) {
        await Task.Delay(10000,token).ConfigureAwait(false);
        throw new InvalidOperationException("Cancellation ignored");
    }
}
'@
$download=$type.GetMethod('Download',$flags)
foreach($mode in 'resume','restart','badRange','cancel'){
    $fixture=[UpdateFixture]::new()
    $fixture.Bytes=[IO.File]::ReadAllBytes($part)
    $fixture.Mode=$mode
    $client=[Net.Http.HttpClient]::new($fixture)
    $token=[Threading.CancellationTokenSource]::new()
    $target=Join-Path $dir ($mode+'.part')
    try{
        $task=$download.Invoke($null,@($client,$r,[string]$target,$token.Token))
        if($mode -eq 'cancel'){$token.Cancel()}
        if($mode -eq 'badRange'){
            Assert-Rejected {$task.GetAwaiter().GetResult()}
        }elseif($mode -eq 'cancel'){
            try{$task.GetAwaiter().GetResult();throw 'Cancellation ignored'}
            catch{if($_.Exception.GetBaseException() -isnot [OperationCanceledException]){throw}}
            if($fixture.Calls -ne 1){throw 'Unexpected retry after cancellation'}
        }else{
            $task.GetAwaiter().GetResult() | Out-Null
            if((Get-FileHash $target).Hash -ne $hash){throw 'Download mismatch'}
        }
        if($mode -ne 'cancel' -and (!$fixture.Resumed -or $fixture.Calls -ne 2)){throw 'Incorrect range retry'}
        "PASS transfer $mode"
    }finally{$token.Dispose();$client.Dispose()}
}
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
