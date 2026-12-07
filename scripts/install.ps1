<#
.SYNOPSIS
    Universal installer for win-computer-use (Windows Computer Use MCP Server & Skill).
.DESCRIPTION
    Downloads the pre-built self-contained WinComputerUse.McpServer.exe from GitHub Releases
    into $env:USERPROFILE\.win-computer-use\bin\ (no .NET SDK required), or builds from source
    when -FromSource is passed. Installs the universal SKILL.md and registers/prints MCP config
    for Antigravity, Claude Code, Cursor, Windsurf, VS Code, or any generic MCP client.
.EXAMPLE
    irm https://raw.githubusercontent.com/nqd2/computer-use/main/scripts/install.ps1 | iex
.EXAMPLE
    .\scripts\install.ps1 -Agent claude
    .\scripts\install.ps1 -Agent cursor
    .\scripts\install.ps1 -Agent antigravity -FromSource
#>
param(
    [ValidateSet("antigravity", "claude", "cursor", "windsurf", "vscode", "generic")]
    [string]$Agent = "generic",
    [string]$AgentName = "",
    [switch]$FromSource,
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"

$repoOwner = "nqd2"
$repoName = "computer-use"
$rawBase = "https://raw.githubusercontent.com/$repoOwner/$repoName/main"
$releaseBase = "https://github.com/$repoOwner/$repoName/releases/latest/download"

# Detect local repo root when run as a local script (empty when piped via `irm ... | iex`)
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { "" }
$repoRoot = if ($scriptDir) { Split-Path -Parent $scriptDir } else { "" }
$hasLocalRepo = $repoRoot -and (Test-Path (Join-Path $repoRoot "src\WinComputerUse.McpServer\WinComputerUse.McpServer.csproj"))

# Auto-detect Antigravity when run via one-liner without explicit -Agent
if (-not $PSBoundParameters.ContainsKey("Agent") -and (Test-Path (Join-Path $env:USERPROFILE ".gemini\config\plugins"))) {
    $Agent = "antigravity"
}

if (-not $AgentName) {
    $AgentName = switch ($Agent) {
        "antigravity" { "Antigravity" }
        "claude"      { "Claude" }
        "cursor"      { "Cursor" }
        "windsurf"    { "Windsurf" }
        "vscode"      { "VS Code" }
        default       { "AI" }
    }
}

$binDir = Join-Path $env:USERPROFILE ".win-computer-use\bin"
New-Item -ItemType Directory -Path $binDir -Force | Out-Null

# Stop any running instance so the binary can be updated cleanly
Get-Process -Name "WinComputerUse.McpServer" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 250

$exePath = Join-Path $binDir "WinComputerUse.McpServer.exe"

if ($FromSource) {
    if (-not $hasLocalRepo) {
        throw "-FromSource requires running scripts/install.ps1 from a local git clone of https://github.com/$repoOwner/$repoName."
    }
    $projectPath = Join-Path $repoRoot "src\WinComputerUse.McpServer\WinComputerUse.McpServer.csproj"
    $publishArgs = @("publish", $projectPath, "-c", "Release", "-r", "win-x64", "-o", $binDir)
    if ($FrameworkDependent) {
        $publishArgs += @("--no-self-contained")
    } else {
        $publishArgs += @("--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:EnableCompressionInSingleFile=true")
    }
    Write-Host "Building WinComputerUse.McpServer from source -> $binDir ..." -ForegroundColor Cyan
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
} elseif ($FrameworkDependent) {
    $zipUrl = "$releaseBase/win-computer-use-framework-dependent-win-x64.zip"
    $tmpZip = Join-Path $env:TEMP "win-computer-use-fw.zip"
    Write-Host "Downloading framework-dependent release from $zipUrl ..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $zipUrl -OutFile $tmpZip
    Expand-Archive -Path $tmpZip -DestinationPath $binDir -Force
    Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
} else {
    $exeUrl = "$releaseBase/WinComputerUse.McpServer.exe"
    Write-Host "Downloading self-contained WinComputerUse.McpServer.exe from $exeUrl ..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $exeUrl -OutFile $exePath
}

function Fetch-RepoFile {
    param([string]$RelativePath, [string]$DestPath)
    $parent = Split-Path -Parent $DestPath
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    if ($hasLocalRepo -and (Test-Path (Join-Path $repoRoot $RelativePath))) {
        Copy-Item (Join-Path $repoRoot $RelativePath) $DestPath -Force
    } else {
        $url = "$rawBase/$($RelativePath.Replace('\', '/'))"
        Invoke-WebRequest -Uri $url -OutFile $DestPath
    }
}

# Always install universal skill copy into ~/.agents/skills/win-computer-use
$universalSkillDir = Join-Path $env:USERPROFILE ".agents\skills\win-computer-use"
Fetch-RepoFile "skills\win-computer-use\SKILL.md" (Join-Path $universalSkillDir "SKILL.md")

function Write-McpSnippet {
    param([string]$Exe, [string]$DisplayAgent)
    $snippet = [ordered]@{
        mcpServers = [ordered]@{
            "win-computer-use" = [ordered]@{
                command = $Exe
                args    = @()
                env     = [ordered]@{
                    WIN_CUA_AGENT_NAME = $DisplayAgent
                }
            }
        }
    }
    return ($snippet | ConvertTo-Json -Depth 5)
}

switch ($Agent) {
    "antigravity" {
        $pluginRoot = Join-Path $env:USERPROFILE ".gemini\config\plugins\win-computer-use"
        Fetch-RepoFile "plugin.json" (Join-Path $pluginRoot "plugin.json")
        Fetch-RepoFile "skills\win-computer-use\SKILL.md" (Join-Path $pluginRoot "skills\win-computer-use\SKILL.md")
        Fetch-RepoFile "README.md" (Join-Path $pluginRoot "README.md")

        $mcpJson = Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName
        Set-Content -Path (Join-Path $pluginRoot "mcp_config.json") -Value $mcpJson -Encoding UTF8

        Write-Host "`nInstalled Antigravity plugin at: $pluginRoot" -ForegroundColor Green
        Write-Host "Binary path: $exePath" -ForegroundColor Green
        Write-Host "Antigravity will auto-discover win-computer-use on your next turn." -ForegroundColor Green
    }
    "claude" {
        $claudeSkillDir = Join-Path $env:USERPROFILE ".claude\skills\win-computer-use"
        Fetch-RepoFile "skills\win-computer-use\SKILL.md" (Join-Path $claudeSkillDir "SKILL.md")

        Write-Host "`nInstalled Claude skill at: $claudeSkillDir" -ForegroundColor Green
        Write-Host "Register the MCP server with Claude Code:" -ForegroundColor Yellow
        Write-Host "  claude mcp add win-computer-use -e WIN_CUA_AGENT_NAME=$AgentName -- `"$exePath`"" -ForegroundColor White
    }
    "cursor" {
        $cursorSkillDir = Join-Path $env:USERPROFILE ".cursor\skills\win-computer-use"
        Fetch-RepoFile "skills\win-computer-use\SKILL.md" (Join-Path $cursorSkillDir "SKILL.md")

        Write-Host "`nInstalled Cursor skill at: $cursorSkillDir" -ForegroundColor Green
        Write-Host "Add this entry to ~/.cursor/mcp.json:" -ForegroundColor Yellow
        Write-Host (Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName)
    }
    "windsurf" {
        Write-Host "`nInstalled skill at: $universalSkillDir" -ForegroundColor Green
        Write-Host "Add this entry to ~/.codeium/windsurf/mcp_config.json:" -ForegroundColor Yellow
        Write-Host (Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName)
    }
    "vscode" {
        Write-Host "`nInstalled skill at: $universalSkillDir" -ForegroundColor Green
        Write-Host "Add this entry to .vscode/mcp.json (or VS Code user mcp.json):" -ForegroundColor Yellow
        Write-Host (Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName)
    }
    default {
        Write-Host "`nBinary installed at: $exePath" -ForegroundColor Green
        Write-Host "Skill installed at: $universalSkillDir" -ForegroundColor Green
        Write-Host "`nAdd this MCP server entry to your AI client:" -ForegroundColor Yellow
        Write-Host (Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName)
    }
}
