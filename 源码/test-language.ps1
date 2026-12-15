# SPDX-License-Identifier: AGPL-3.0-only
param([string]$Application,[string]$Sample)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase,System.Xaml
$a=[Reflection.Assembly]::LoadFrom((Get-Item -LiteralPath $Application).FullName)
$app=[Windows.Application]::new()
$a.GetType("EpsReader.Theme").GetMethod("Init").Invoke($null,$null)
$app.Resources.MergedDictionaries.Add([Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream("Theme.xaml")))
$lang=$a.GetType('EpsReader.Language')
$flag=$lang.GetField('english','Static,NonPublic')
$apply=$lang.GetMethod('Apply')
function Check-Labels($el){
 if($el -isnot [Windows.DependencyObject]){return}
 if($el.Name -eq 'Language'){return}
 foreach($field in 'Text','Content','Header','Title','ToolTip'){
   if($el.$field -is [string] -and $el.$field -match '[\u4e00-\u9fff]'){"untranslated $($el.Name) $field $($el.$field)"}
 }
 foreach($c in [Windows.LogicalTreeHelper]::GetChildren($el)){Check-Labels $c}
}
foreach($name in 'Reader','Quality','Compare','Batch','Settings','Licenses'){
 $root=[Windows.Markup.XamlReader]::Load($a.GetManifestResourceStream($name+'.xaml'))
 $flag.SetValue($null,$true)
 if($name -eq 'Settings'){
    $a.GetType('EpsReader.PortableUpdate').GetMethod('Bind').Invoke($null,@($root))
 }
 foreach($b in $true,$false,$true){
  $flag.SetValue($null,$b)
  $apply.Invoke($null,@($root))
 }
 $left=@(Check-Labels $root)
 if($left.Count){$left;throw "Untranslated $name"}
 "PASS $name"
}
$q=$a.GetType('EpsReader.Quality').GetMethod('Inspect').Invoke($null,@($Sample,[Threading.CancellationToken]::None))
$report=$q.ReportText('sample.eps')
$report
if($report -match '[\u4e00-\u9fff]'){throw 'Inspection report not localized'}
'PASS report'
