$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\WinComputerUse.McpServer\WinComputerUse.McpServer.csproj"
$pluginBinDir = Join-Path $env:USERPROFILE ".gemini\config\plugins\win-computer-use\bin"

New-Item -ItemType Directory -Path $pluginBinDir -Force | Out-Null

Write-Host "Publishing WinComputerUse.McpServer to $pluginBinDir ..."
dotnet publish $projectPath -c Release --no-self-contained -o $pluginBinDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "Published successfully:"
Get-ChildItem $pluginBinDir | Select-Object Name, Length | Format-Table -AutoSize
