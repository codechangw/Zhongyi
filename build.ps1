param(
    [switch]$Run,
    [switch]$DebugBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$assets = Join-Path $root 'assets'
$onovaLib = Join-Path $root 'lib\onova'
$onovaDll = Join-Path $onovaLib 'Onova.dll'
if (-not (Test-Path $onovaDll)) {
    throw 'Onova runtime files were not found under lib\onova.'
}

$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $frameworkRoot 'csc.exe'))) {
    $frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $frameworkRoot 'csc.exe'
if (-not (Test-Path $csc)) {
    throw 'The .NET Framework 4.x C# compiler (csc.exe) was not found. .NET Framework 4.8 is required on Windows.'
}

$icon = Join-Path $assets 'app.ico'
$manifest = Join-Path $src 'app.manifest'
if (-not (Test-Path $icon)) {
    & (Join-Path $root 'tools\make-icon.ps1')
    if (-not (Test-Path $icon)) { throw 'Unable to generate assets\app.ico' }
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null
$outExe = Join-Path $dist 'Zhongyi.exe'

$references = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Net.Http.dll',
    'System.Web.Extensions.dll',
    'System.Security.dll',
    'WPF\UIAutomationClient.dll',
    'WPF\UIAutomationTypes.dll',
    'WPF\WindowsBase.dll'
)

$sources = Get-ChildItem -Path $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
$compilerArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    ('/win32icon:' + $icon),
    ('/win32manifest:' + $manifest),
    ('/out:' + $outExe)
)
if (-not $DebugBuild) {
    $compilerArgs += '/debug-'
}
foreach ($reference in $references) {
    $compilerArgs += ('/r:' + (Join-Path $frameworkRoot $reference))
}
$compilerArgs += ('/r:' + $onovaDll)
# Onova and every runtime dependency are embedded into the single exe and loaded by EmbeddedAssemblies.
Get-ChildItem -Path $onovaLib -Filter '*.dll' | Sort-Object Name | ForEach-Object {
    $compilerArgs += ('/resource:' + $_.FullName + ',Zhongyi.Embedded.' + $_.Name)
}
$compilerArgs += $sources

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$exe = Get-Item $outExe
Write-Host ("Built {0} ({1:N0} bytes)" -f $exe.FullName, $exe.Length)

$version = [System.Reflection.AssemblyName]::GetAssemblyName($outExe).Version.ToString(3)
$updateZip = Join-Path $dist ("Zhongyi-update-{0}.zip" -f $version)
if (Test-Path $updateZip) {
    Remove-Item -LiteralPath $updateZip -Force
}
Compress-Archive -LiteralPath $outExe -DestinationPath $updateZip -CompressionLevel Optimal
Write-Host ("Built update package {0} ({1:N0} bytes)" -f $updateZip, (Get-Item $updateZip).Length)

if ($Run) {
    Start-Process -FilePath $outExe
}
