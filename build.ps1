<#
.SYNOPSIS
    Builds dist\Claude-Block.exe.

.DESCRIPTION
    Uses the C# 5 compiler shipped with .NET Framework 4.8 (always present on Windows 10/11),
    so the build needs no SDK, no NuGet and no network. Output is a single ~40 KB winexe that
    runs on any Windows 10/11 x64 machine as-is.

    /codepage:65001 is required: the sources are UTF-8 without BOM and contain Chinese.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
#>
[CmdletBinding()]
param(
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$out = Join-Path $dist 'Claude-Block.exe'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found: $csc (needs .NET Framework 4.x)"
}
if ($Clean -and (Test-Path -LiteralPath $dist)) {
    Remove-Item -LiteralPath $dist -Recurse -Force
}
if (-not (Test-Path -LiteralPath $dist)) {
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
}

$sources = @(Get-ChildItem -LiteralPath $src -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw "no .cs files in $src" }

$cscArgs = @(
    '/nologo'
    '/target:exe'
    '/platform:anycpu'
    '/optimize+'
    '/codepage:65001'
    '/warn:4'
    "/win32manifest:$(Join-Path $src 'app.manifest')"
    "/out:$out"
    '/r:System.dll'
    '/r:System.Core.dll'
    '/r:System.Drawing.dll'
    '/r:System.Windows.Forms.dll'
    "/resource:$(Join-Path $src 'claude.wsl.sh'),ClaudeBlock.wsl.sh"
    "/resource:$(Join-Path $src 'install-wsl.sh'),ClaudeBlock.install-wsl.sh"
) + $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$exe = Get-Item -LiteralPath $out
$hash = (Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash
Write-Host ''
Write-Host ("built  {0}" -f $exe.FullName)
Write-Host ("size   {0:N0} bytes" -f $exe.Length)
Write-Host ("sha256 {0}" -f $hash)
