# SPDX-License-Identifier: AGPL-3.0-only
# Windows PowerShell 5.1 -STA. Limit the reference render to small test fixtures.
param([Parameter(Mandatory)][string]$Application,[Parameter(Mandatory)][string]$Folder,[switch]$Live)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$type=[Reflection.Assembly]::LoadFrom($Application).GetType('EpsReader.EpsRaster+Input',$true)
$token=[Threading.CancellationToken]::None
Add-Type -TypeDefinition @'
public static class CompareTiles {
  public static double[] Diff(byte[] a, byte[] b, int w, int h, int channels, int side) {
    long diff=0, edge=0, count=0, changed=0;
    for(int y=0; y<h; y++)for(int x=0; x<w; x++){
      bool seam=(x>0 && x%side<2)||(y>0 && y%side<2)||x%side>=side-2||y%side>=side-2;
      int off=(y*w+x)*channels, d=0;
      for(int i=off;i<off+3;i++) d+=System.Math.Abs(a[i]-b[i]);
      diff+=d; if(d>0)changed++;
      if(seam){edge+=d; count++;}
    }
    return new[]{diff/(3.0*w*h),edge/(3.0*System.Math.Max(1,count)),(double)changed};
  }
}
'@
foreach($src in Get-ChildItem -LiteralPath $Folder -File -Filter '*.eps'){
  $page=[Activator]::CreateInstance($type,[object[]]@($src.FullName,$token))
  $session=$null
  try{
    if($Live){
      $session=[Activator]::CreateInstance($type.Assembly.GetType('EpsReader.TilePipe',$true),[object[]]@($src.FullName,$page.Fingerprint($token)))
    }
    if($src.Name -eq 'huge.eps'){
      $timer=[Diagnostics.Stopwatch]::StartNew()
      $tile=if($Live){$session.Read(20000,20000,[Windows.Int32Rect]::new(9744,9744,512,512),$token)}else{$page.Tile(720,9744,9744,512,512,$token)}
      $color=New-Object byte[] 4
      $tile.CopyPixels([Windows.Int32Rect]::new(256,256,1,1),$color,4,0)
      $red=if($Live){0}else{2}
      if($color[$red] -ne 255 -or $color[1] -ne 0 -or $color[2-$red] -ne 0){throw 'Center was lost'}
      "PASS 20000 x 20000 viewport $($timer.ElapsedMilliseconds) ms peak MiB $([math]::Round([Diagnostics.Process]::GetCurrentProcess().PeakWorkingSet64/1MB,2))"
      continue
    }
    if($page.Box.Width -gt 500 -or $page.Box.Height -gt 500){throw 'Only use small reference files'}
    $timer=[Diagnostics.Stopwatch]::StartNew()
    if($Live){
      $w=[int]($page.Box.Width*2); $h=[int]($page.Box.Height*2)
      $full=$session.Read($w,$h,[Windows.Int32Rect]::new(0,0,$w,$h),$token)
    }else{$full=$page.DirectReference(3.0,$token)}
    $ms=$timer.ElapsedMilliseconds
    $w=$full.PixelWidth; $h=$full.PixelHeight; $step=384
    if($Live){$step=256}
    $bpp=[int]($full.Format.BitsPerPixel/8)
    $a=New-Object byte[] ($w*$h*$bpp); $b=New-Object byte[] $a.Length
    $full.CopyPixels($a,$w*$bpp,0)
    $timer.Restart()
    for($y=0;$y -lt $h;$y+=$step){
      for($x=0;$x -lt $w;$x+=$step){
        $tw=[math]::Min($step,$w-$x);$th=[math]::Min($step,$h-$y)
        $tile=if($Live){$session.Read($w,$h,[Windows.Int32Rect]::new($x,$y,$tw,$th),$token)}else{$page.Tile(216,$x,$y,$tw,$th,$token)}
        $tile.CopyPixels($b,$w*$bpp,($y*$w+$x)*$bpp)
      }
    }
    $time=$timer.ElapsedMilliseconds
    $diff=[CompareTiles]::Diff($a,$b,$w,$h,$bpp,$step)
    "$($src.Name) full=$ms tiles=$time ms MAE=$($diff[0]) seam=$($diff[1]) changed=$($diff[2])"
    if($diff[0] -gt 0.25 -or $diff[1] -gt 1){throw 'Tile mismatch'}
  }finally{if($session){$session.Dispose()};$page.Dispose()}
}
