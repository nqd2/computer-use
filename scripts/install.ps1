<#
.SYNOPSIS
    Universal installer for win-computer-use (Windows Computer Use MCP Server & Skill).
.DESCRIPTION
    Builds the native C# (.NET 10) MCP server and installs the plugin/skill + MCP config
    for Antigravity, Claude Code, Cursor, Windsurf, VS Code, or any generic MCP client.
.EXAMPLE
    .\scripts\install.ps1 -Agent antigravity
    .\scripts\install.ps1 -Agent claude
    .\scripts\install.ps1 -Agent cursor
    .\scripts\install.ps1 -Agent generic
#>
param(
    [ValidateSet("antigravity", "claude", "cursor", "windsurf", "vscode", "generic")]
    [string]$Agent = "antigravity",
    [string]$AgentName = "",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\WinComputerUse.McpServer\WinComputerUse.McpServer.csproj"
$skillSrc = Join-Path $repoRoot "skills\win-computer-use\SKILL.md"
$pluginJsonSrc = Join-Path $repoRoot "plugin.json"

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

$binDir = if ($Agent -eq "antigravity") {
    Join-Path $env:USERPROFILE ".gemini\config\plugins\win-computer-use\bin"
} else {
    Join-Path $env:USERPROFILE ".win-computer-use\bin"
}

New-Item -ItemType Directory -Path $binDir -Force | Out-Null

# Stop any running instance so the binary can be updated cleanly
Get-Process -Name "WinComputerUse.McpServer" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 250

$publishArgs = @("publish", $projectPath, "-c", "Release", "-o", $binDir)
if ($SelfContained) {
    $publishArgs += @("-r", "win-x64", "--self-contained", "true")
} else {
    $publishArgs += @("--no-self-contained")
}

Write-Host "Building WinComputerUse.McpServer ($Agent) -> $binDir ..." -ForegroundColor Cyan
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $binDir "WinComputerUse.McpServer.exe"

# Always install universal skill copy into ~/.agents/skills/win-computer-use
$universalSkillDir = Join-Path $env:USERPROFILE ".agents\skills\win-computer-use"
New-Item -ItemType Directory -Path $universalSkillDir -Force | Out-Null
Copy-Item $skillSrc (Join-Path $universalSkillDir "SKILL.md") -Force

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
        $skillDir = Join-Path $pluginRoot "skills\win-computer-use"
        New-Item -ItemType Directory -Path $skillDir -Force | Out-Null

        Copy-Item $pluginJsonSrc (Join-Path $pluginRoot "plugin.json") -Force
        Copy-Item $skillSrc (Join-Path $skillDir "SKILL.md") -Force
        Copy-Item (Join-Path $repoRoot "README.md") (Join-Path $pluginRoot "README.md") -Force

        $mcpJson = Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName
        Set-Content -Path (Join-Path $pluginRoot "mcp_config.json") -Value $mcpJson -Encoding UTF8

        Write-Host "`nInstalled Antigravity plugin at: $pluginRoot" -ForegroundColor Green
        Write-Host "Antigravity will auto-discover win-computer-use on your next turn." -ForegroundColor Green
    }
    "claude" {
        $claudeSkillDir = Join-Path $env:USERPROFILE ".claude\skills\win-computer-use"
        New-Item -ItemType Directory -Path $claudeSkillDir -Force | Out-Null
        Copy-Item $skillSrc (Join-Path $claudeSkillDir "SKILL.md") -Force

        Write-Host "`nInstalled Claude skill at: $claudeSkillDir" -ForegroundColor Green
        Write-Host "Register the MCP server with Claude Code:" -ForegroundColor Yellow
        Write-Host "  claude mcp add win-computer-use -e WIN_CUA_AGENT_NAME=$AgentName -- `"$exePath`"" -ForegroundColor White
    }
    "cursor" {
        $cursorSkillDir = Join-Path $env:USERPROFILE ".cursor\skills\win-computer-use"
        New-Item -ItemType Directory -Path $cursorSkillDir -Force | Out-Null
        Copy-Item $skillSrc (Join-Path $cursorSkillDir "SKILL.md") -Force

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
        Write-Host "`nBinary published to: $exePath" -ForegroundColor Green
        Write-Host "Skill installed at: $universalSkillDir" -ForegroundColor Green
        Write-Host "`nAdd this MCP server entry to your AI client:" -ForegroundColor Yellow
        Write-Host (Write-McpSnippet -Exe $exePath -DisplayAgent $AgentName)
    }
}
