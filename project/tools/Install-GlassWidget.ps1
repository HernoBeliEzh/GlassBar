[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [string]$WidgetRoot = (Join-Path $env:LOCALAPPDATA 'GlassBar/Widgets')
)
$ErrorActionPreference = 'Stop'
$project = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.csproj' -File)
if($project.Count -ne 1){throw 'Run the script from a generated widget folder.'}
$name = $project[0].BaseName
$stage = Join-Path $env:TEMP ('GlassBar-Widget-'+[guid]::NewGuid().ToString('N'))
& $DotNet publish $project[0].FullName -c Release -o $stage -v:q
if($LASTEXITCODE -or !(Test-Path -LiteralPath (Join-Path $stage "$name.dll"))){throw 'Widget build failed'}
$target = Join-Path $WidgetRoot $name
if(Test-Path -LiteralPath $target){throw "Already installed. Exit GlassBar and move the old folder before installing again: $target"}
New-Item -ItemType Directory -Path $target | Out-Null
Get-ChildItem -LiteralPath $stage -Exclude 'GlassBar.WidgetSdk.dll','*.pdb' | Copy-Item -Recurse -Destination $target
Write-Host "Installed $target. Open GlassBar > Widgets > Update."
