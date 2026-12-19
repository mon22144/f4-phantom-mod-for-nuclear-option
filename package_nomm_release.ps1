param(
    [string]$GameDir = "F:\SteamLibrary\steamapps\common\Nuclear Option",
    [string]$GameVersion = "0.35",
    [string]$OutDir = "",
    [switch]$CleanBuildDirs
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$csprojPath = Join-Path $repoRoot "F4PhantomMod.csproj"
$pluginPath = Join-Path $repoRoot "src\Plugin.cs"
if (-not (Test-Path $pluginPath)) { $pluginPath = Join-Path $repoRoot "Plugin.cs" }
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $repoRoot "dist" }

[xml]$projXml = Get-Content -LiteralPath $csprojPath
$version = ($projXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($version)) { throw "Could not read <Version> from $csprojPath" }

$pluginSrc = Get-Content -LiteralPath $pluginPath -Raw
if ($pluginSrc -match 'PluginVersion\s*=\s*"([^"]+)"') {
    $pluginVer = $Matches[1]
    if ($pluginVer -ne $version) {
        throw "Version mismatch: F4PhantomMod.csproj has '$version' but Plugin.cs PluginVersion has '$pluginVer'."
    }
}

$dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) { $dotnetExe = "dotnet" }

Write-Host "[NOMM Packager] Building F4PhantomMod v$version (Release, --no-incremental)..." -ForegroundColor Cyan
& $dotnetExe build $csprojPath -c Release --no-incremental "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

$dllPath = Join-Path $repoRoot "bin\Release\netstandard2.1\F4PhantomMod.dll"
if (-not (Test-Path $dllPath)) { throw "Built DLL not found at $dllPath" }

$dllFileVer = (Get-Item -LiteralPath $dllPath).VersionInfo.FileVersion
$dllProdVer = (Get-Item -LiteralPath $dllPath).VersionInfo.ProductVersion
Write-Host "[NOMM Packager] Built DLL FileVersion=$dllFileVer ProductVersion=$dllProdVer"

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$stageDir = Join-Path $OutDir "_stage_F4PhantomMod"
if (Test-Path $stageDir) { Remove-Item -LiteralPath $stageDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item -LiteralPath $dllPath -Destination (Join-Path $stageDir "F4PhantomMod.dll") -Force
foreach ($doc in @("CREDITS.txt", "LICENSE.txt", "README.md")) {
    $p = Join-Path $repoRoot $doc
    if (Test-Path $p) { Copy-Item -LiteralPath $p -Destination (Join-Path $stageDir $doc) -Force }
}

$zipPath = Join-Path $OutDir "F4PhantomMod.zip"
if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $stageDir -Recurse -Force

$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipMb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
$dllHash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash

$manifest = [ordered]@{
    id                  = "F4PhantomMod"
    displayName         = "Molly's F-4E Phantom II"
    description         = "Custom McDonnell Douglas F-4E Phantom II aircraft mod with interactive 3D front cockpit, 4-tier rear-cockpit WSO voice and tactical systems, Agile Eagle slats, 12-zone structural break & cockpit battle damage, J79 variable nozzles, Pave Spike, F-4G Wild Weasel chin jammer, SUU-23/A & GPU-5/A gun pods, BLU-27/B napalm, and multiplayer support."
    tags                = @("mod", "Aircraft", "multiplayer", "AI assisted")
    urls                = @(
        [ordered]@{
            name = "info"
            url  = "https://github.com/mon22144/f4-phantom-mod-for-nuclear-option"
        }
    )
    authors             = @("molly (mon22144)")
    isClientOrServer    = "Both"
    githubOwner         = "mon22144"
    githubRepoName      = "f4-phantom-mod-for-nuclear-option"
    autoUpdateArtifacts = "True"
    isAiAssisted        = "True"
    releaseAssetName    = "F4PhantomMod.zip"
    artifacts           = @(
        [ordered]@{
            fileName    = "F4PhantomMod.zip"
            version     = $version
            category    = "release"
            type        = "plugin"
            gameVersion = $GameVersion
            downloadUrl = "https://github.com/mon22144/f4-phantom-mod-for-nuclear-option/releases/download/v$version/F4PhantomMod.zip"
            hash        = "sha256:$zipHash"
        }
    )
}

function ConvertTo-PrettyJson {
    param($Value, [int]$Depth = 0)
    $indent = "  " * $Depth
    $nextIndent = "  " * ($Depth + 1)
    if ($null -eq $Value) { return "null" }
    if ($Value -is [bool]) { return $(if ($Value) { "true" } else { "false" }) }
    if ($Value -is [string]) {
        $escaped = $Value.Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
        return "`"$escaped`""
    }
    if ($Value -is [System.Collections.IDictionary]) {
        if ($Value.Count -eq 0) { return "{}" }
        $pairs = foreach ($k in $Value.Keys) {
            "$nextIndent$(ConvertTo-PrettyJson ([string]$k) 0): $(ConvertTo-PrettyJson $Value[$k] ($Depth + 1))"
        }
        return "{`n$($pairs -join ",`n")`n$indent}"
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $items = @($Value | ForEach-Object { "$nextIndent$(ConvertTo-PrettyJson $_ ($Depth + 1))" })
        if ($items.Count -eq 0) { return "[]" }
        return "[`n$($items -join ",`n")`n$indent]"
    }
    return [string]$Value
}

$manifestJson = ConvertTo-PrettyJson $manifest
$null = $manifestJson | ConvertFrom-Json
$manifestPath = Join-Path $OutDir "F4PhantomMod.json"
[System.IO.File]::WriteAllText($manifestPath, $manifestJson + "`n", [System.Text.UTF8Encoding]::new($false))

if ($CleanBuildDirs) {
    Remove-Item -LiteralPath (Join-Path $repoRoot "bin") -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $repoRoot "obj") -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "=== NOMM RELEASE READY ===" -ForegroundColor Green
Write-Host "Version      : v$version (gameVersion=$GameVersion)"
Write-Host "DLL SHA-256  : $dllHash"
Write-Host "ZIP Package  : $zipPath ($zipMb MB)"
Write-Host "ZIP SHA-256  : sha256:$zipHash"
Write-Host "NOMNOM JSON  : $manifestPath"
