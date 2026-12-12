[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.2.0',
    [ValidatePattern('^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$')][string]$Repository,
    [string]$DotNet='dotnet',
    [string]$Vpk,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$stage = Join-Path $env:TEMP ('GlassBar-Release-' + [guid]::NewGuid().ToString('N'))
if (!$Output) { $Output = Join-Path $root "artifacts/Releases/$Version" }
if (Test-Path -LiteralPath (Join-Path $Output 'releases.win.json')) { throw 'Release folder already contains a build. Select another -Output or version.' }
if (!$Repository) { Write-Warning 'Local build. To enable updates pass -Repository owner/repo before publishing.' }
$project = Join-Path $root 'GlassBar/GlassBar.csproj'
$icon = Join-Path $root 'GlassBar/GlassBar.ico'
$banner = Join-Path $root 'tools/Setup.png'
# Avoid embedding the builder's absolute PDB paths in the distributed assemblies.
& $DotNet publish $project -c Release --no-self-contained -o "$stage/app" -p:GlassBarBundle=true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" "-p:GlassBarRepository=$Repository" -v:q
if ($LASTEXITCODE) {throw 'Publish failed'}
foreach ($file in 'GlassBar.exe','GlassBar.Guard.exe','Microsoft.UI.Xaml.dll','GlassBar.pri','App.xbf','GlassBar.WidgetSdk.dll') {
    if (!(Test-Path -LiteralPath "$stage/app/$file")) {throw "Missing file: $file"}
}
Copy-Item (Join-Path $root 'LICENSE') "$stage/app"
if(!$Vpk){
    & $DotNet tool install vpk --version 1.2.161 --tool-path "$stage/tools"
    if($LASTEXITCODE){throw 'Failed to install vpk'}
    $Vpk = "$stage/tools/vpk.exe"
}
$pack = @('pack','--runtime','win-x64','--packId','GlassBar.Desktop','--packTitle','GlassBar',
          '--packVersion',$Version,'--packDir',"$stage/app",'--mainExe','GlassBar.exe',
          '--outputDir',$Output,'--framework','net8-x64-desktop,vcredist143-x64',
          '--icon',$icon,'--splashImage',$banner,'--splashProgressColor','#B6CEFF','--noPortable')
& $Vpk @pack
if ($LASTEXITCODE) {throw 'Packaging failed'}
$feed = Get-Content -Raw (Join-Path $Output 'releases.win.json') | ConvertFrom-Json
$asset = $feed.Assets | Where-Object { $_.Version -eq $Version -and $_.Type -eq 'Full' } | Select-Object -First 1
if (!$asset -or (Get-FileHash (Join-Path $Output $asset.FileName) -Algorithm SHA256).Hash -ne $asset.SHA256) {throw 'Release checksum mismatch'}
$hashes = Get-ChildItem -LiteralPath $Output -File |
    Where-Object Name -ne 'SHA256SUMS.txt' | Sort-Object Name |
    ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
$hashes | Set-Content -LiteralPath (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii
Get-ChildItem -LiteralPath $Output -File | Select-Object Name,Length
