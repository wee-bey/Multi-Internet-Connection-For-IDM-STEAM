param([switch]$Check)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler was not found.' }
$buildDir = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
& $compiler /nologo /optimize+ /target:winexe "/out:$buildDir\DualLink.exe" "/win32manifest:$PSScriptRoot\DualLink.manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\DualLink.cs"
if ($LASTEXITCODE -ne 0) { throw 'DualLink compilation failed.' }
Write-Output "Built $buildDir\DualLink.exe"
if ($Check) {
    & $compiler /nologo /target:exe /main:SetupChecks "/out:$buildDir\SetupChecks.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\DualLink.cs" "$PSScriptRoot\SetupChecks.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Setup check compilation failed.' }
    & "$buildDir\SetupChecks.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Setup checks failed.' }
    & $compiler /nologo /target:exe /main:ProxyChecks "/out:$buildDir\ProxyChecks.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\DualLink.cs" "$PSScriptRoot\ProxyChecks.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Proxy check compilation failed.' }
    & "$buildDir\ProxyChecks.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Proxy checks failed.' }
}
