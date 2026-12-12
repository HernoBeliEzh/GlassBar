[CmdletBinding()]
param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\GlassBar\bin\Release\net8.0-windows10.0.22621.0\win-x64\GlassBar.exe')
)
$ErrorActionPreference = 'Stop'
if (Get-Process GlassBar -ErrorAction SilentlyContinue) { throw 'Сначала закройте запущенный GlassBar.' }
$exe = (Resolve-Path $Executable).Path
$originalProfile = $env:GLASSBAR_DATA
$root = Join-Path ([IO.Path]::GetTempPath()) ('GlassBar-measure-' + [Guid]::NewGuid().ToString('N'))
$scenarios = @(
    @{Name='Пустая панель'; Hidden=@('apps','clock','tray','volume','connections','search','glassbar.music','glassbar.cpu','glassbar.gpu','glassbar.battery'); Empty=$true},
    @{Name='Только Super'; Hidden=@('apps','clock','tray','volume','connections','search','glassbar.music','glassbar.cpu','glassbar.gpu','glassbar.battery')},
    @{Name='Панель с музыкой'; Hidden=@()}
)
Add-Type -AssemblyName System.Windows.Forms
if ([Windows.Forms.Screen]::AllScreens.Count -ge 2) {
    $scenarios += @{Name='Две панели с музыкой'; Hidden=@(); Dual=$true}
}
try {
    foreach ($scenario in $scenarios) {
        $env:GLASSBAR_DATA = Join-Path $root $scenario.Name
        New-Item $env:GLASSBAR_DATA -ItemType Directory -Force | Out-Null
        $settings = @{Hidden=$scenario.Hidden}
        if ($scenario.Dual) {
            # The GUI writes the stable monitor identifiers into the isolated profile.
            $probe = Start-Process $exe '--list-displays' -WindowStyle Hidden -PassThru -Wait
            if ($probe.ExitCode -ne 0) { throw 'Не удалось получить список мониторов.' }
            $settings.Monitors = @{}
            foreach ($id in (Get-Content (Join-Path $env:GLASSBAR_DATA 'displays.json') -Raw | ConvertFrom-Json | Select-Object -First 2)) {
                $settings.Monitors[$id] = 1
            }
        }
        $settings | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $env:GLASSBAR_DATA 'settings.json') -Encoding utf8
        $options = if ($scenario.Empty) { @('--measure','--empty') } else { @('--measure') }
        $app = Start-Process $exe -ArgumentList $options -WindowStyle Hidden -PassThru
        try {
            $readyFile = Join-Path $env:GLASSBAR_DATA 'ready.json'
            $timeout = [Diagnostics.Stopwatch]::StartNew()
            while (!(Test-Path $readyFile)) {
                if ($app.HasExited -or $timeout.Elapsed.TotalSeconds -gt 20) { throw 'Панель не сообщила о готовности.' }
                Start-Sleep -Milliseconds 100
            }
            $ready = Get-Content $readyFile -Raw | ConvertFrom-Json
            Start-Sleep -Seconds 60
            if ($app.HasExited) { throw "GlassBar завершился с кодом $($app.ExitCode)." }
            $guard = Get-CimInstance Win32_Process -Filter "ParentProcessId = $($app.Id) AND Name = 'GlassBar.Guard.exe'"
            $ids = @($app.Id) + @($guard.ProcessId)
            $counters = @(Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object { $_.IDProcess -in $ids })
            if ($counters.Count -ne 2) { throw 'Недоступны счётчики памяти панели или процесса восстановления.' }
            [pscustomobject]@{
                Scenario = $scenario.Name
                FirstInputMs = if (!$scenario.Empty) { [math]::Round($ready.Milliseconds) }
                PrivateWorkingSetMiB = [math]::Round(($counters | Measure-Object WorkingSetPrivate -Sum).Sum / 1MB, 1)
            }
        }
        finally {
            if (!$app.HasExited) {
                Start-Process $exe '--quit' -WindowStyle Hidden -Wait
                if (!$app.WaitForExit(8000)) { throw 'Панель не завершилась после команды выхода.' }
            }
        }
    }
}
finally { $env:GLASSBAR_DATA = $originalProfile }
