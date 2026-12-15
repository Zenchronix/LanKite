# Requires Windows PowerShell 7 and the WiX Toolset 3.14.1 binaries.
# pwsh -NoProfile -STA -File .\build-msi.ps1 -WixBin C:\Tools\wix
param([Parameter(Mandatory)][string]$WixBin, [string]$Archive)
$ErrorActionPreference = 'Stop'
$WixBin = (Resolve-Path -LiteralPath $WixBin).Path
if ($Archive) { $Archive = (Resolve-Path -LiteralPath $Archive).Path }
Push-Location -LiteralPath $PSScriptRoot
try {
    if (!$Archive) {
        & .\build.ps1 -Test -Package
        $label = [Reflection.AssemblyName]::GetAssemblyName("$PSScriptRoot\bin\LanKite.exe").Version.ToString(3)
        $Archive = "$PSScriptRoot\bin\LanKite-$label-Windows.zip"
    }
    $stage = Join-Path $PSScriptRoot ('bin\msi-' + [guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $Archive -DestinationPath $stage
    $version = [Reflection.AssemblyName]::GetAssemblyName("$stage\LanKite.exe").Version.ToString(3)
    $text = [IO.File]::ReadAllText("$stage\LICENSE").Trim()
    $text = $text.Replace('\','\\').Replace('{','\{').Replace('}','\}') -replace '\r?\n', '\par '
    $rtf = '{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs18 ' + $text + '}'
    [IO.File]::WriteAllText("$stage\license.rtf", $rtf, [Text.Encoding]::ASCII)
    $msi = "$PSScriptRoot\bin\LanKite-$version-Setup.msi"
    & "$WixBin\candle.exe" -nologo "-dAppVersion=$version" "-dInputDir=$stage" -out "$stage\app.wixobj" .\LanKite.wxs
    if ($LASTEXITCODE) { throw 'WiX compilation failed' }
    & "$WixBin\light.exe" -nologo -ext WixUIExtension -cultures:zh-cn -spdb -out $msi "$stage\app.wixobj"
    if ($LASTEXITCODE) { throw 'WiX linking failed' }
    $hash = (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path -Leaf $msi)" | Set-Content -LiteralPath "$msi.sha256" -Encoding ascii
    Write-Output "Packaged $msi"
} finally {
    Pop-Location
}
