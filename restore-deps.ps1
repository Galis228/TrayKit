# Gets LibreHardwareMonitorLib and its dependencies into lib\
# 1) copies them from an existing TempTray installation (same libraries), or
# 2) downloads them from nuget.org (TLS 1.2, with curl.exe as a fallback).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$lib  = Join-Path $root 'lib'
$tmp  = Join-Path ([IO.Path]::GetTempPath()) 'TrayKit_nuget'
New-Item -ItemType Directory -Force $lib, $tmp | Out-Null

$packages = @(
    @('librehardwaremonitorlib',                '0.9.6', 'runtimes\win-x64\lib\net472\LibreHardwareMonitorLib.dll'),
    @('hidsharp',                               '2.6.4', 'lib\net35\HidSharp.dll'),
    @('diskinfotoolkit',                        '1.1.2', 'lib\net472\DiskInfoToolkit.dll'),
    @('ramspdtoolkit-ndd',                      '1.4.2', 'lib\net472\RAMSPDToolkit-NDD.dll'),
    @('blacksharp.core',                        '1.0.7', 'lib\net472\BlackSharp.Core.dll'),
    @('system.memory',                          '4.6.3', 'lib\net462\System.Memory.dll'),
    @('system.buffers',                         '4.6.1', 'lib\net462\System.Buffers.dll'),
    @('system.numerics.vectors',                '4.6.1', 'lib\net462\System.Numerics.Vectors.dll'),
    @('system.runtime.compilerservices.unsafe', '6.1.2', 'lib\net462\System.Runtime.CompilerServices.Unsafe.dll'),
    @('system.threading.accesscontrol',         '10.0.3','lib\net462\System.Threading.AccessControl.dll')
)

$names = $packages | ForEach-Object { Split-Path $_[2] -Leaf }

# --- 1. TempTray already has exactly these DLLs
$candidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\TempTray\lib'),
    (Join-Path (Split-Path $root -Parent) 'TempTray\lib'),
    (Join-Path (Split-Path $root -Parent) 'TempTray-main\lib')
)
foreach ($c in $candidates) {
    if ($names | Where-Object { -not (Test-Path (Join-Path $c $_)) }) { continue }
    Write-Host "Copying libraries from $c"
    foreach ($n in $names) { Copy-Item (Join-Path $c $n) $lib -Force }
    Write-Host "Done: dependencies are in $lib"
    exit 0
}

# --- 2. Download from nuget.org
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$proxy = [Net.WebRequest]::DefaultWebProxy
if ($proxy) { $proxy.Credentials = [Net.CredentialCache]::DefaultNetworkCredentials }

function Download($url, $out) {
    try { Invoke-WebRequest $url -OutFile $out -UseBasicParsing; return }
    catch { Write-Host "Invoke-WebRequest failed: $($_.Exception.Message). Trying curl.exe..." }
    & curl.exe -L --fail --retry 3 -o $out $url
    if ($LASTEXITCODE -ne 0) { throw "Cannot download $url" }
}

foreach ($p in $packages) {
    $id, $ver, $dll = $p
    $zip = Join-Path $tmp "$id.$ver.zip"
    $dir = Join-Path $tmp "$id.$ver"
    if (-not (Test-Path $zip) -or (Get-Item $zip).Length -eq 0) {
        Write-Host "Downloading $id $ver"
        Download "https://api.nuget.org/v3-flatcontainer/$id/$ver/$id.$ver.nupkg" $zip
    }
    Expand-Archive $zip $dir -Force
    Copy-Item (Join-Path $dir $dll) $lib -Force
}
Write-Host "Done: dependencies are in $lib"
