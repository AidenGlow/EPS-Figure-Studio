# SPDX-License-Identifier: AGPL-3.0-only
# Windows PowerShell -STA. Use a folder containing colors.pdf (two 2000 pt
# square pages, red and blue centers) and disc.svg (red center).
param([Parameter(Mandatory)][string]$exe,[Parameter(Mandatory)][string]$folder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase,System.Xaml
$exe=(Get-Item -LiteralPath $exe).FullName
$folder=(Get-Item -LiteralPath $folder).FullName
$a=[Reflection.Assembly]::LoadFrom($exe)
$app=[Windows.Application]::new()
$theme=$a.GetType("EpsReader.Theme")
$theme.GetMethod("Init").Invoke($null,$null)
$app.Resources.MergedDictionaries.Add([Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream("Theme.xaml")))
$shell=[Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream("Reader.xaml"))
$shell.WindowStartupLocation="Manual";$shell.Top=-3000;$shell.Left=-4000;$shell.ShowActivated=$false;$shell.ShowInTaskbar=$false
$type=$a.GetType('EpsReader.Reader')
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$reader=$type.GetConstructors($flags)[0].Invoke([object[]]@($shell))
$theme.GetMethod("Attach").Invoke($null,[object[]]@($shell))
$ctx=[Windows.Threading.DispatcherSynchronizationContext]::new($shell.Dispatcher)
[Threading.SynchronizationContext]::SetSynchronizationContext($ctx)
function Wait-Preview([scriptblock]$match,[int]$ms=18000){
 $timer=[Diagnostics.Stopwatch]::StartNew()
 do{
   $frame=[Windows.Threading.DispatcherFrame]::new()
   $null=$shell.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::Background,[Action]{$frame.Continue=$false})
   [Windows.Threading.Dispatcher]::PushFrame($frame)
   if(& $match){return}
   Start-Sleep -Milliseconds 35
 }while($timer.ElapsedMilliseconds -lt $ms)
 throw "timed out $($shell.Title) $($shell.FindName('Status').Text) $($badge.Text) $($shell.FindName('MsgBody').Text)"
}
function Select-Document([string]$name){
 $params=New-Object object[] 1
 $params[0]=[string[]]@((Join-Path $folder $name))
 $type.GetMethod('OpenPaths',$flags).Invoke($reader,$params)
 Wait-Preview {$shell.Title.StartsWith($name) -and $shell.FindName('Larger').IsEnabled}
}
function Invoke-Control([string]$id){
 $shell.FindName($id).RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
}
function Test-Zoom([string]$rgb){
  foreach($i in 1..8){Invoke-Control 'Larger'}
  Wait-Preview {$badge.Text -match '^(\u5c40\u90e8\u9ad8\u6e05|Detail )' -and $tiles.Children.Count -gt 0}
  $found=$false
  foreach($im in $tiles.Children){
    $x=.5*$tiles.ActualWidth-[Windows.Controls.Canvas]::GetLeft($im)
    $y=.5*$tiles.ActualHeight-[Windows.Controls.Canvas]::GetTop($im)
    if($x -ge 0 -and $y -ge 0 -and $x -lt $im.Width -and $y -lt $im.Height){
      $pixel=New-Object byte[] 3
      $im.Source.CopyPixels([Windows.Int32Rect]::new([math]::Floor($x*$im.Source.PixelWidth/$im.Width),[math]::Floor($y*$im.Source.PixelHeight/$im.Height),1,1),$pixel,3,0)
      if(($pixel -join ',') -ne $rgb){throw "wrong color $($pixel -join ',')"}
      $found=$true
    }
  }
  if(!$found){throw 'no center tile'}
  "PASS $($shell.Title) $rgb $($badge.Text) count $($tiles.Children.Count)"
}
$badge=$shell.FindName('DetailStatus');$tiles=$shell.FindName('DetailLayer')
$mode=$a.GetType("EpsReader.PreviewCache").GetField("Economy","NonPublic,Static")
$mode.SetValue($null,$true)
try{
 $shell.Show()
 $actual=[Windows.Media.RenderOptions]::ProcessRenderMode
 "PASS WPF=$actual Tier=$([Windows.Media.RenderCapability]::Tier -shr 16)"
 Select-Document 'colors.pdf'
 $shell.UpdateLayout()
 $view=$shell.FindName('Viewport')
 $height=$view.ActualHeight
 $width=$view.ActualWidth
 $shell.FindName('Annotate').IsChecked=$true
 $shell.UpdateLayout()
 if(!$shell.FindName('MarkBar').IsVisible -or $shell.FindName('ReadBar').IsVisible -or $view.ActualHeight -lt $height){throw 'Mark toolbar changed the viewport'}
 Invoke-Control 'Reading'
 Invoke-Control 'FocusMode'
 $shell.UpdateLayout()
 if($view.ActualHeight -le $height -or $view.ActualWidth -lt $width){throw 'Focus did not expand the view'}
 Invoke-Control 'FocusMode'
 $shell.UpdateLayout()
 if($view.ActualHeight -ne $height -or $view.ActualWidth -ne $width){throw 'Focus did not restore the view'}
 if(!$shell.FindName('QuickSave').IsEnabled){throw 'Missing export'}
 "PASS workspace, annotation, export and focus restore"
 Test-Zoom '255,0,0'
 $view=$shell.FindName('Viewport')
 $cpu=[Diagnostics.Process]::GetCurrentProcess().TotalProcessorTime
 $time=[Diagnostics.Stopwatch]::StartNew()
 foreach($i in 1..60){
   $view.ScrollToHorizontalOffset($view.ScrollableWidth*(.5+.1*[math]::Sin($i*.105)))
   $view.UpdateLayout()
 }
 "60 scroll layouts $($time.ElapsedMilliseconds)ms, CPU $([math]::Round(([Diagnostics.Process]::GetCurrentProcess().TotalProcessorTime-$cpu).TotalMilliseconds,1))ms"
 Wait-Preview {$badge.Text -match '^(\u5c40\u90e8\u9ad8\u6e05|Detail )'}
 $view.ScrollToHorizontalOffset(.82*$view.ScrollableWidth)
 $view.ScrollToVerticalOffset(.82*$view.ScrollableHeight)
 Wait-Preview {$view.HorizontalOffset -gt .7*$view.ScrollableWidth -and $badge.Text -match '\u7ec6\u5316\u4e2d|Refining'}
 Wait-Preview {$badge.Text -match '^(\u5c40\u90e8\u9ad8\u6e05|Detail )'}
 "PASS scroll"
 Invoke-Control 'PageForward'
 Wait-Preview {$shell.FindName('PageBack').IsEnabled -and $shell.FindName('Larger').IsEnabled}
 Test-Zoom '0,0,255'
 $shell.WindowState='Minimized'
 Wait-Preview {$tiles.Children.Count -eq 0 -and $null -eq $type.GetField('pipe',$flags).GetValue($reader)}
 $shell.WindowState='Normal'
 Wait-Preview {$tiles.Children.Count -gt 0 -and $badge.Text -match '^(\u5c40\u90e8\u9ad8\u6e05|Detail )'}
 "PASS minimize and restore"
 Select-Document 'disc.svg'
 Test-Zoom '255,0,0'
 Wait-Preview {$null -eq $type.GetField('pipe',$flags).GetValue($reader)} 8500
 if(!$tiles.Children.Count){throw 'lost cached detail'}
 "PASS idle process release"
 Invoke-Control 'Fit'
 Wait-Preview {$tiles.Children.Count -eq 0}
}finally{$shell.Close()}
