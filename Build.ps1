# Build a plugin from the source tree and locally installed game references.
# The only output is bin\ER2Artillery.dll in this checkout.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$GameRoot,

    [string]$Compiler
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $GameRoot).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $root 'Easy Red 2.exe') -PathType Leaf)) {
    throw 'Pass the directory containing Easy Red 2.exe to -GameRoot.'
}

if (-not $Compiler) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $Compiler = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\Roslyn\csc.exe' |
            Select-Object -First 1
    }
}
if (-not $Compiler -or -not (Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Install Visual Studio Build Tools with Roslyn or pass a C# 10 compatible csc.exe using -Compiler.'
}
$Compiler = (Resolve-Path -LiteralPath $Compiler).ProviderPath

$references = [ordered]@{
    'dotnet' = @(
        'System.Private.CoreLib', 'System.Runtime', 'System.Collections', 'System.Linq',
        'System.Runtime.InteropServices', 'System.Console', 'System.Threading', 'netstandard'
    )
    'BepInEx\core' = @(
        '0Harmony', 'BepInEx.Core', 'BepInEx.Unity.IL2CPP',
        'Il2CppInterop.Runtime', 'Il2CppInterop.Common'
    )
    'BepInEx\interop' = @(
        'Assembly-CSharp', 'Il2Cppmscorlib', 'Il2CppSystem', 'UnityEngine.CoreModule',
        'UnityEngine.InputLegacyModule', 'UnityEngine.PhysicsModule', 'UnityEngine.UIModule',
        'UnityEngine.UI', 'UnityEngine.IMGUIModule', 'UnityEngine.TextRenderingModule',
        'Unity.InputSystem', 'PhotonUnityNetworking', 'PhotonRealtime',
        'Unity.RenderPipelines.Core.Runtime', 'Unity.RenderPipelines.Universal.Runtime', 'UnityEngine.AudioModule'
    )
}
$build = Join-Path $PSScriptRoot 'bin'
$dll = Join-Path $build 'ER2Artillery.dll'
$options = @(
    '/nologo', '/noconfig', '/nostdlib+', '/optimize+', '/deterministic+',
    '/target:library', '/langversion:10', '/codepage:65001', "/out:$dll"
)
foreach ($folder in $references.Keys) {
    foreach ($name in $references[$folder]) {
        $path = Join-Path $root "$folder\$name.dll"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Missing $path. Check the loader version and run Easy Red 2 once with BepInEx."
        }
        $options += "/reference:$path"
    }
}

foreach ($clip in 'NavalLaunch','NavalFlight') {
    $asset = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "Audio\$clip.pcm")).ProviderPath
    $options += "/resource:$asset,ER2Artillery.$clip.pcm"
}
$files = @(
    'AimControls.cs', 'ArtillerySettings.cs', 'Bindings.cs', 'Deployment.cs',
    'DeploymentList.cs', 'Dispersion.cs', 'FireGuard.cs', 'FlightAudio.cs',
    'FlightClips.cs', 'FlightSounds.cs', 'FlightView.cs', 'GameplayOptions.cs',
    'GunnerHints.cs', 'ImpactAudio.cs', 'MapControls.cs', 'MapNavigation.cs',
    'NativeHints.cs', 'NavalAudio.cs', 'Plugin.cs', 'RoundCamera.cs',
    'TargetMarker.cs', 'TerrainPrediction.cs', 'WeaponSupport.cs'
)
$sources = foreach ($name in $files) {
    (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "src\$name")).ProviderPath
}

[void][IO.Directory]::CreateDirectory($build)
& $Compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Get-FileHash -LiteralPath $dll -Algorithm SHA256
