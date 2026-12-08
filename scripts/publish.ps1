$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\WinComputerUse.McpServer\WinComputerUse.McpServer.csproj"
$pluginRoot = Join-Path $env:USERPROFILE ".gemini\config\plugins\win-computer-use"
$pluginBinDir = Join-Path $pluginRoot "bin"
$pluginAssetsDir = Join-Path $pluginRoot "assets"

New-Item -ItemType Directory -Path $pluginBinDir -Force | Out-Null
New-Item -ItemType Directory -Path $pluginAssetsDir -Force | Out-Null

Write-Host "Publishing WinComputerUse.McpServer to $pluginBinDir ..."
dotnet publish $projectPath -c Release --no-self-contained -o $pluginBinDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$logoPngSrc = Join-Path $repoRoot "assets\logo.png"
if (Test-Path $logoPngSrc) {
    Copy-Item $logoPngSrc (Join-Path $pluginAssetsDir "logo.png") -Force
}

$logoSvgSrc = Join-Path $repoRoot "assets\logo.svg"
if (Test-Path $logoSvgSrc) {
    Copy-Item $logoSvgSrc (Join-Path $pluginAssetsDir "logo.svg") -Force
}

$heroSrc = Join-Path $repoRoot "assets\hero.jpg"
if (Test-Path $heroSrc) {
    Copy-Item $heroSrc (Join-Path $pluginAssetsDir "hero.jpg") -Force
}

$readmeSrc = Join-Path $repoRoot "assets\plugin-README.md"
if (Test-Path $readmeSrc) {
    Copy-Item $readmeSrc (Join-Path $pluginRoot "README.md") -Force
}

Write-Host "Published successfully:"
Get-ChildItem $pluginBinDir | Select-Object Name, Length | Format-Table -AutoSize
