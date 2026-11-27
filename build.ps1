# Builds NovaOptimizer.exe and dist\NovaOptimizerSetup.msi.
# Needs: .NET Framework 4.x (built into Windows) and Node.js (only to turn catalog.js into catalog.json).
param([string]$Version = '1.0.0', [switch]$DevTest)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$build = Join-Path $root 'build'
$stage = Join-Path $build 'stage'
$art = Join-Path $build 'art'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $build, $stage, $art, $dist | Out-Null

function Invoke-Csc([string[]]$cscArgs) {
    $out = & $csc /nologo @cscArgs
    if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw 'Compile failed' }
    $out | Where-Object { $_ -match 'warning' -and $_ -notmatch 'CS1998|CS4014' } | Write-Host
}

Write-Host '1/5 catalog.json'
node -e "const c=require(process.argv[1]); require('fs').writeFileSync(process.argv[2], JSON.stringify({pages:c.pages,tweaks:c.tweaks}));" (Join-Path $root 'src\catalog.js') (Join-Path $stage 'catalog.json')
if ($LASTEXITCODE) { throw 'catalog export failed' }
Copy-Item (Join-Path $root 'src\engine.ps1') $stage -Force

Write-Host '2/5 installer tool + artwork'
Invoke-Csc @("/out:$build\MsiBuilder.exe", '/target:exe', '/platform:x64', '/r:System.Drawing.dll', (Join-Path $root 'installer\MsiBuilder.cs'))
& "$build\MsiBuilder.exe" art $art
if ($LASTEXITCODE) { throw 'artwork failed' }

$refs = @('/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', "/r:$fw\System.Web.Extensions.dll", '/r:System.Management.dll')
Write-Host '3/5 NovaOptimizer.exe'
Invoke-Csc (@("/out:$stage\NovaOptimizer.exe", '/target:winexe', '/platform:anycpu', '/optimize+', "/win32icon:$art\nova.ico", "/win32manifest:$root\src\app.manifest") + $refs + @("$root\src\NovaOptimizer.cs"))

if ($DevTest) {
    Write-Host '   dev test build'
    $dev = Join-Path $build 'devtest'
    New-Item -ItemType Directory -Force $dev | Out-Null
    Invoke-Csc (@("/out:$dev\NovaOptimizer.exe", '/target:exe', '/define:DEVTEST') + $refs + @("$root\src\NovaOptimizer.cs"))
    Copy-Item "$stage\catalog.json", "$stage\engine.ps1" $dev -Force
}

Write-Host '4/5 MSI'
& "$build\MsiBuilder.exe" msi (Join-Path $dist 'NovaOptimizerSetup.msi') $stage $art $Version
if ($LASTEXITCODE) { throw 'MSI build failed' }
Write-Host '5/5 done'
