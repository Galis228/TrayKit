# Downloads LibreHardwareMonitorLib and its dependencies from nuget.org into lib\
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$lib  = Join-Path $root 'lib'
$tmp  = Join-Path ([IO.Path]::GetTempPath()) 'TrayKit_nuget'
New-Item -ItemType Directory -Force $lib, $tmp | Out-Null

# package id, version, DLL path inside the package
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

foreach ($p in $packages) {
    $id, $ver, $dll = $p
    $zip = Join-Path $tmp "$id.$ver.zip"
    $dir = Join-Path $tmp "$id.$ver"
    if (-not (Test-Path $zip)) {
        Write-Host "Downloading $id $ver"
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$id/$ver/$id.$ver.nupkg" -OutFile $zip -UseBasicParsing
    }
    Expand-Archive $zip $dir -Force
    Copy-Item (Join-Path $dir $dll) $lib -Force
}
Write-Host "Done: dependencies are in $lib"
