[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $DotnetPath = 'dotnet',
    [switch] $Publish
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$vsLocationTool = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vsLocationTool)) {
    throw 'Visual Studio Build Tools with Desktop development with C++ is required.'
}
$cppBuild = & $vsLocationTool -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'MSBuild\Current\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $cppBuild) {
    throw 'Could not find MSBuild with the MSVC x64 tools.'
}

Push-Location -LiteralPath $PSScriptRoot
try {
    & $cppBuild 'src\MiniWallpaper.Native\MiniWallpaper.Native.vcxproj' /nologo /v:minimal "/p:Configuration=$Configuration" /p:Platform=x64
    if ($LASTEXITCODE -ne 0) {
        throw 'Native player build failed.'
    }

    $appProject = 'src\MiniWallpaper\MiniWallpaper.csproj'
    if ($Publish) {
        & $DotnetPath publish $appProject -c $Configuration -r win-x64 --self-contained true -o 'artifacts\preview'
    }
    else {
        & $DotnetPath build $appProject -c $Configuration
    }
    if ($LASTEXITCODE -ne 0) {
        throw 'WPF application build failed.'
    }
}
finally {
    Pop-Location
}
