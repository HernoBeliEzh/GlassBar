[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z][A-Za-z0-9_]{1,39}$')][string]$Name,
    [string]$Destination = (Get-Location).Path,
    [string]$DotNet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$target = Join-Path $Destination $Name
if (Test-Path -LiteralPath $target) { throw "Folder already exists: $target" }
& $DotNet build (Join-Path $root 'GlassBar.WidgetSdk/GlassBar.WidgetSdk.csproj') -c Release -v:q
if ($LASTEXITCODE) {throw 'Build failed'}
New-Item $target -ItemType Directory | Out-Null
Copy-Item (Join-Path $root 'GlassBar.WidgetSdk/bin/Release/net8.0/GlassBar.WidgetSdk.dll') $target
$example = Get-Content (Join-Path $root 'WidgetTemplate/ExampleWidget.cs') -Raw
$example.Replace('namespace WidgetTemplate;', "namespace $Name;").Replace('example.counter',"local.$($Name.ToLowerInvariant())").Replace('"Counter"',('"' + $Name + '"')).Replace('ru ? "Счётчик" : Name','Name') | Set-Content (Join-Path $target 'Widget.cs') -Encoding UTF8
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="GlassBar.WidgetSdk">
      <HintPath>GlassBar.WidgetSdk.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
"@ | Set-Content (Join-Path $target "$Name.csproj") -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot 'Install-GlassWidget.ps1') $target
Write-Host "Created $target. Edit Widget.cs and run ./Install-GlassWidget.ps1 there."
