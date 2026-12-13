# Build Codex Chinese Launcher (Windows PowerShell)
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Root "src"
$Shared = Join-Path $Root "shared"
$OutDir = Join-Path $Root "dist"
$Out = Join-Path $OutDir "Codex-Zh-Launcher-Min-x64.exe"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Framework = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Csc = Join-Path $Framework "csc.exe"
if (-not (Test-Path $Csc)) { throw "csc.exe not found: $Csc" }
$Refs = @("/reference:$Framework\System.dll","/reference:$Framework\System.Core.dll","/reference:$Framework\System.Net.Http.dll","/reference:$Framework\System.Web.Extensions.dll","/reference:$Framework\System.Xml.dll","/reference:$Framework\System.Xml.Linq.dll")
$Resources = @("/resource:$Shared\app-services-script.js,CodexZhLauncher.Shared.app-services-script.js","/resource:$Shared\locale-verification.js,CodexZhLauncher.Shared.locale-verification.js","/resource:$Shared\i18n-bootstrap.js,CodexZhLauncher.Shared.i18n-bootstrap.js","/resource:$Shared\locale-script.js,CodexZhLauncher.Shared.locale-script.js","/resource:$Shared\menu-script.js,CodexZhLauncher.Shared.menu-script.js","/resource:$Shared\menu-translations.json,CodexZhLauncher.Shared.menu-translations.json")
$Sources = Get-ChildItem -Path "$Src\*.cs" | ForEach-Object { $_.FullName }
& $Csc /nologo /target:winexe /platform:x64 /utf8output /codepage:65001 /optimize+ /debug- /win32manifest:"$Src\app.manifest" /out:"$Out" $Refs $Resources $Sources
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
if (-not (Test-Path $Out)) { throw "build produced no output: $Out" }
Write-Host "Built: $Out"
Get-Item $Out | Select-Object Length, LastWriteTime
