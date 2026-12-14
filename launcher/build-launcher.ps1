# 构建"一键中文启动器"（只含启动+汉化引擎，不含五页工作台）
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$OutputDirectory = 'dist'
)
$ErrorActionPreference = 'Stop'
$launcherRoot = $PSScriptRoot
$projectRoot = Split-Path $launcherRoot -Parent
$srcDir = Join-Path $projectRoot 'src'
$sharedDir = Join-Path $projectRoot 'shared'
$outputDir = if ([System.IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $projectRoot $OutputDirectory }
$intermediateDir = Join-Path $projectRoot 'obj'
$outputFile = Join-Path $outputDir 'Codex-Zh-OneClick.exe'
$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $frameworkRoot 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw "System C# compiler not found: $compiler" }

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
New-Item -ItemType Directory -Force -Path $intermediateDir | Out-Null
$iconFile = Join-Path $launcherRoot 'app.ico'
if (-not (Test-Path -LiteralPath $iconFile)) {
    $iconFile = Join-Path $intermediateDir 'AppIcon.ico'
    & (Join-Path $projectRoot 'scripts\generate-windows-icon.ps1') -OutputPath $iconFile
}

$sourceNames = @(
    'AppInfo.cs', 'AppLog.cs', 'Models.cs', 'ProcessRunner.cs',
    'CodexDiscovery.cs', 'CodexProcessManager.cs', 'AppActivation.cs',
    'DevToolsClient.cs', 'LocalizationScripts.cs', 'LocalizationRuntime.cs',
    'WorkspaceSettings.cs'
)
$sources = @()
foreach ($name in $sourceNames) { $sources += (Join-Path $srcDir $name) }
$sources += (Join-Path $launcherRoot 'LauncherProgram.cs')
foreach ($source in $sources) { if (-not (Test-Path -LiteralPath $source)) { throw "Missing source: $source" } }

$resourcePairs = @(
    @('app-services-script.js', 'CodexZhLauncher.Shared.app-services-script.js'),
    @('locale-verification.js', 'CodexZhLauncher.Shared.locale-verification.js'),
    @('theme-script.js', 'CodexZhLauncher.Shared.theme-script.js'),
    @('i18n-bootstrap.js', 'CodexZhLauncher.Shared.i18n-bootstrap.js'),
    @('locale-script.js', 'CodexZhLauncher.Shared.locale-script.js'),
    @('menu-script.js', 'CodexZhLauncher.Shared.menu-script.js'),
    @('menu-translations.json', 'CodexZhLauncher.Shared.menu-translations.json')
)
$resourceArgs = @()
foreach ($pair in $resourcePairs) {
    $path = Join-Path $sharedDir $pair[0]
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing shared resource: $path" }
    $resourceArgs += ('/resource:' + $path + ',' + $pair[1])
}

$referenceNames = @(
    'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll',
    'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll',
    'System.Net.Http.dll', 'System.Xml.dll', 'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll'
)
$references = @()
foreach ($name in $referenceNames) {
    $path = Join-Path $frameworkRoot $name
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing compiler reference: $path" }
    $references += $path
}

$arguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+',
    ('/out:' + $outputFile),
    ('/win32icon:' + $iconFile),
    ('/win32manifest:' + (Join-Path $srcDir 'app.manifest')),
    ('/reference:' + ($references -join ','))
)
$arguments += $resourceArgs
$arguments += $sources
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }
$hash = (Get-FileHash -LiteralPath $outputFile -Algorithm SHA256).Hash
Write-Output ("Build completed: " + $outputFile)
Write-Output ("SHA-256: " + $hash)
