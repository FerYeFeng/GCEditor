$ErrorActionPreference='Stop'
$projectRoot=Split-Path $PSScriptRoot -Parent
$target=Join-Path $projectRoot 'Assets/StreamingAssets/Mcp/gceditor-mcp.exe'
New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /target:exe /optimize+ ('/out:'+$target) (Join-Path $PSScriptRoot 'McpStdioBridge.cs')
if($LASTEXITCODE -ne 0){throw 'MCP STDIO bridge compilation failed'}
Write-Output $target
