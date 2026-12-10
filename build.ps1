[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $DotnetPath = 'dotnet',
    [switch] $Publish,
    [string] $InnoSetupPath
)

$ErrorActionPreference = 'Stop'
$buildRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\build'))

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
$environment = @{
    TEMP = Join-Path $buildRoot 'temp'
    TMP = Join-Path $buildRoot 'temp'
    DOTNET_CLI_HOME = Join-Path $buildRoot 'dotnet-home'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    NUGET_PACKAGES = Join-Path $buildRoot 'packages'
    NUGET_HTTP_CACHE_PATH = Join-Path $buildRoot 'nuget-http'
    NUGET_SCRATCH = Join-Path $buildRoot 'nuget-scratch'
}
$previousEnvironment = @{}
try {
    New-Item -ItemType Directory -Path $environment.TEMP -Force | Out-Null
    foreach ($name in $environment.Keys) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
    }
    & $cppBuild 'src\MiniWallpaper.Native\MiniWallpaper.Native.vcxproj' /nologo /v:minimal /nr:false "/p:Configuration=$Configuration" /p:Platform=x64 /p:PreferredToolArchitecture=x64
    if ($LASTEXITCODE -ne 0) {
        throw 'Native player build failed.'
    }

    $appProject = 'src\MiniWallpaper\MiniWallpaper.csproj'
    if (-not $Publish) {
        & $DotnetPath build $appProject -c $Configuration --disable-build-servers
        if ($LASTEXITCODE -ne 0) {
            throw 'WPF application build failed.'
        }
        return
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (-not (Test-Path -LiteralPath 'artifacts')) {
        New-Item -ItemType Directory -Path 'artifacts' | Out-Null
    }
    $artifactPath = (Get-Item -LiteralPath 'artifacts').FullName
    $previewPath = Join-Path $artifactPath 'preview'
    $zipPath = Join-Path $artifactPath 'MiniWallpaper-win-x64.zip'
    $stagingPath = Join-Path $buildRoot ('.publish-' + [Guid]::NewGuid().ToString('N'))
    $temporaryZip = "$stagingPath.zip"
    $staging = New-Item -Path $stagingPath -ItemType Directory
    try {
        & $DotnetPath publish $appProject -c $Configuration -r win-x64 --self-contained true --disable-build-servers -p:CopyOutputSymbolsToPublishDirectory=false -o $staging.FullName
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
        $resolvedStaging = Resolve-Path -LiteralPath $staging.FullName
        if ($resolvedStaging.Path -eq $stagingPath -and $staging.Parent.FullName -eq $buildRoot) {
            Remove-Item -LiteralPath $resolvedStaging.Path -Recurse -Force
        }
    }
}
finally {
    foreach ($name in $previousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
    Pop-Location
}
