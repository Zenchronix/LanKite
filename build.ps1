param([switch]$Test,[switch]$Package)
$ErrorActionPreference="Stop"
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (!(Test-Path "$fx\csc.exe")) {$fx="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"}
New-Item -ItemType Directory -Force -Path 'bin' | Out-Null
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$ico=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\bin\LanKite.ico"))
try {
 $sizes=@(16,24,32,48,64,128,256)
 $ico.Write([uint16]0);$ico.Write([uint16]1);$ico.Write([uint16]$sizes.Length)
 $offset=6+16*$sizes.Length
 $payload=[IO.MemoryStream]::new()
 foreach($n in $sizes) {
  $view=[Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText("$PSScriptRoot\src\Brand.xaml"))
  $view.Width=$n;$view.Height=$n
  $view.Measure([Windows.Size]::new($n,$n))
  $view.Arrange([Windows.Rect]::new(0,0,$n,$n));$view.UpdateLayout()
  $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
  $bmp.Render($view)
  $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
  $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
  $image=[IO.MemoryStream]::new()
  $encoder.Save($image)
  $ico.Write([byte]($n%256));$ico.Write([byte]($n%256));$ico.Write([uint16]0);$ico.Write([uint16]1);$ico.Write([uint16]32)
  $ico.Write([int]$image.Length);$ico.Write([int]$offset);$offset+=$image.Length
  $image.WriteTo($payload);$image.Dispose()
 }
 $ico.Write($payload.ToArray());$payload.Dispose()
} finally {$ico.Dispose()}
$version=[regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\src\Version.cs"),'AssemblyVersion\("([0-9.]+)"\)').Groups[1].Value
if(!$version){throw 'Missing assembly version'}
$manifest=[IO.File]::ReadAllText("$PSScriptRoot\src\LanKite.manifest") -replace 'assemblyIdentity version="[0-9.]+"',('assemblyIdentity version="'+$version+'"')
[IO.File]::WriteAllText("$PSScriptRoot\bin\app.manifest",$manifest)
$flags=@('/nologo','/optimize+','/codepage:65001','/platform:anycpu',"/lib:$fx\WPF",'/r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll','/resource:src\Main.xaml,Main.xaml','/resource:src\Brand.xaml,Brand.xaml','/resource:src\Welcome.xaml,Welcome.xaml','/win32icon:bin\LanKite.ico','/win32manifest:bin\app.manifest')
& "$fx\csc.exe" @flags /target:winexe /out:bin\LanKite.exe src\*.cs
if ($LASTEXITCODE -ne 0){throw 'LanKite build failed'}
if($Test){
 & "$fx\csc.exe" @flags /target:exe /main:KiteTests /out:bin\KiteTests.exe src\*.cs test\*.cs
 if($LASTEXITCODE){throw 'Test build failed'}
 & .\bin\KiteTests.exe
 if($LASTEXITCODE){throw 'Tests failed'}
}
Write-Output "Built bin\LanKite.exe  $version"
if($Package){
 $label=([Version]$version).ToString(3)
 $zip="bin\LanKite-$label-Windows.zip"
 Compress-Archive -LiteralPath '.\bin\LanKite.exe','.\快速上手.txt','.\LICENSE' -DestinationPath $zip -Force
 $digest=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
 "$digest  $(Split-Path -Leaf $zip)" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
 Write-Output "Packaged $zip"
}

