[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $DotnetPath = 'dotnet',
    [switch] $Publish,
    [string] $InnoSetupPath
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

if ($InnoSetupPath -and -not $Publish) {
    throw '-InnoSetupPath requires -Publish.'
}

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
    if (-not $Publish) {
        & $DotnetPath build $appProject -c $Configuration
        if ($LASTEXITCODE -ne 0) {
            throw 'WPF application build failed.'
        }
        return
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $artifactPath = (Get-Item -LiteralPath 'artifacts').FullName
    $previewPath = Join-Path $artifactPath 'preview'
    $zipPath = Join-Path $artifactPath 'MiniWallpaper-win-x64.zip'
    $stagingPath = Join-Path $artifactPath ('.publish-' + [Guid]::NewGuid().ToString('N'))
    $temporaryZip = "$stagingPath.zip"
    $staging = New-Item -Path $stagingPath -ItemType Directory
    try {
        & $DotnetPath publish $appProject -c $Configuration -r win-x64 --self-contained true -p:CopyOutputSymbolsToPublishDirectory=false -o $staging.FullName
        if ($LASTEXITCODE -ne 0) {
            throw 'WPF application publish failed.'
        }

        if ($InnoSetupPath) {
            $appVersion = ([xml](Get-Content -LiteralPath $appProject -Raw)).Project.PropertyGroup.Version
            & $InnoSetupPath /Qp "/DAppVersion=$appVersion" "/DPublishDir=$($staging.FullName)" "/O$artifactPath" 'installer\MiniWallpaper.iss'
            if ($LASTEXITCODE -ne 0) {
                throw 'Installer build failed.'
            }
        }

        [IO.Compression.ZipFile]::CreateFromDirectory(
            $staging.FullName, $temporaryZip, [IO.Compression.CompressionLevel]::Optimal, $false)
        New-Item -Path $previewPath -ItemType Directory -Force | Out-Null
        Get-ChildItem -LiteralPath $staging.FullName -Force |
            Copy-Item -Destination $previewPath -Recurse -Force
        Move-Item -LiteralPath $temporaryZip -Destination $zipPath -Force
        Write-Output "Packaged $zipPath"
    }
    finally {
        if (Test-Path -LiteralPath $temporaryZip) {
            Remove-Item -LiteralPath $temporaryZip -Force
        }
        if ($staging.Parent.FullName -eq $artifactPath -and $staging.Name.StartsWith('.publish-')) {
            Remove-Item -LiteralPath $staging.FullName -Recurse -Force
        }
    }
}
finally {
    Pop-Location
}
