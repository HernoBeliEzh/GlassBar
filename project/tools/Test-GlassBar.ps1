[CmdletBinding()]
param(
    [string]$Executable = (Join-Path $PSScriptRoot '..\GlassBar\bin\Release\net8.0-windows10.0.22621.0\win-x64\GlassBar.exe'),
    [switch]$CheckConnections
)
$ErrorActionPreference = 'Stop'
if (Get-Process GlassBar -ErrorAction SilentlyContinue) { throw 'Сначала закройте работающую панель.' }
$exe = (Resolve-Path $Executable).Path
$checks = (Resolve-Path (Join-Path $PSScriptRoot '..\Checks\bin\Release\net8.0-windows10.0.22621.0\Checks.exe')).Path
$example = (Resolve-Path (Join-Path $PSScriptRoot '..\WidgetTemplate\bin\Release\net8.0\WidgetTemplate.dll')).Path
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms,WindowsBase
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class GlassBarTestInput {
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,System.UIntPtr extra);
    [DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr mode);
}
'@
[void][GlassBarTestInput]::SetThreadDpiAwarenessContext([IntPtr](-4))
$ui = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]
function Match-Control($app, [string]$name) {
    $own = [System.Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty,$app.Id)
    $named = [System.Windows.Automation.PropertyCondition]::new($ui::NameProperty,$name)
    foreach ($win in $ui::RootElement.FindAll($scope::Children,$own)) {
        if ($win.Current.Name -eq $name) { return $win }
        $element = $win.FindFirst($scope::Descendants,$named)
        if ($element) { return $element }
    }
}
function Until([scriptblock]$condition, [string]$description) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) { Write-Output "OK  $description"; return }
        Start-Sleep -Milliseconds 150
    } while ($watch.Elapsed.TotalSeconds -lt 12)
    throw $description
}
function Click-Control($app,[string]$name) {
    $element = Match-Control $app $name
    if (!$element) { throw "Элемент не найден: $name" }
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Press-Button($app,[string]$name,[switch]$Right) {
    $element = Match-Control $app $name
    if (!$element) { throw "Элемент не найден: $name" }
    $rect = $element.Current.BoundingRectangle
    $point = [Windows.Point]::new($rect.Left + $rect.Width / 2,$rect.Top + $rect.Height / 2)
    $target = $ui::FromPoint($point)
    if ($target.Current.ProcessId -ne $app.Id) { throw "Кнопка перекрыта: $name" }
    $script:lastPointer = [Drawing.Point]::new([int]$point.X,[int]$point.Y)
    [Windows.Forms.Cursor]::Position = $script:lastPointer
    if ($Right) {
        [GlassBarTestInput]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
        [GlassBarTestInput]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
    } else {
        [GlassBarTestInput]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
        [GlassBarTestInput]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    }
}
function Shell-State { (& $checks --shell | Select-Object -Last 1) }
function Move-Pointer([int]$x,[int]$y) {
    $script:lastPointer = [Drawing.Point]::new($x,$y)
    [Windows.Forms.Cursor]::Position = $script:lastPointer
}
$original = $env:GLASSBAR_DATA
$key = [guid]::NewGuid().ToString('N')
$env:GLASSBAR_DATA = Join-Path ([IO.Path]::GetTempPath()) "GlassBar-check-$key"
$group = "Local\GlassBar.Check.$key"
$fullscreen = [Threading.EventWaitHandle]::new($false,'AutoReset',$group+'.fullscreen')
$finish = [Threading.EventWaitHandle]::new($false,'AutoReset',$group+'.finish')
$iconClicked = [Threading.EventWaitHandle]::new($false,'AutoReset',$group+'.icon')
$context = [Threading.EventWaitHandle]::new($false,'AutoReset',$group+'.context')
$fixture = $null
$app = $null
$originalPointer = [Windows.Forms.Cursor]::Position
$script:lastPointer = $null
try {
    $shell = Shell-State
    $pluginDir = Join-Path $env:GLASSBAR_DATA 'Widgets\WidgetTemplate'
    New-Item $pluginDir -ItemType Directory -Force | Out-Null
    Copy-Item $example $pluginDir
    '{"Language":"ru","Hidden":["super"]}' | Set-Content -LiteralPath (Join-Path $env:GLASSBAR_DATA 'settings.json')
    $app = Start-Process $exe '--measure' -WindowStyle Hidden -PassThru
    Until { Match-Control $app 'Super' } 'возвращена Super из старого профиля'
    Until { Match-Control $app 'Прибавить один' } 'виден независимый виджет'
    Until { & $checks --dock $app.Id; $LASTEXITCODE -eq 0 } 'панель по центру, зазоры с трёх сторон пропускают нажатия'
    Click-Control $app 'Прибавить один'
    Until { Match-Control $app '1' } 'действие виджета обновило панель'
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $center = $screen.Left + [int]($screen.Width / 2)
    Move-Pointer $center ($screen.Bottom - 180)
    Until { $dock = Match-Control $app 'GlassBar'; $dock -and $dock.Current.BoundingRectangle.Height -le 60 -and !(Match-Control $app 'Super') } 'в покое остаётся линия'
    Move-Pointer $center ($screen.Bottom - 2)
    Until { Match-Control $app 'Super' } 'наведение на линию раскрывает панель'
    Start-Sleep -Milliseconds 400
    Press-Button $app 'Super'
    Until { Match-Control $app 'Настройки GlassBar' } 'открылось меню Super'
    Until { (Match-Control $app 'Питание') -and !(Match-Control $app 'Выключение') } 'выключение не соседствует с настройками'
    Click-Control $app 'Питание'
    Until { (Match-Control $app 'Выключение') -and (Match-Control $app 'Перезагрузка') } 'отдельное меню питания'
    Click-Control $app 'Назад в Super'
    Click-Control $app 'Настройки GlassBar'
    Until { (Match-Control $app 'Назад в Super') -and !(Match-Control $app 'GlassBar Desktop') } 'настройки открыты внутри Super'
    Click-Control $app 'Графит'
    Until { Match-Control $app 'Чистое стекло' } 'чистое стекло доступно при смене темы'
    $clearGlass = Match-Control $app 'Чистое стекло'
    $clearGlass.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Until { (Get-Content -Raw (Join-Path $env:GLASSBAR_DATA 'settings.json') | ConvertFrom-Json).ClearGlass } 'стекло запомнено'
    Move-Pointer $center ($screen.Bottom - 180)
    Start-Sleep -Milliseconds 2400
    Until { Match-Control $app 'Назад в Super' } 'открытое меню удерживает панель'
    Click-Control $app 'Приложения'
    Until { Match-Control $app 'Найти приложение' } 'открыт список приложений'
    $appQuery = (Match-Control $app 'Найти приложение').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $appQuery.SetValue('Проводник')
    Until { Match-Control $app 'Открепить' } 'закрепление доступно при фильтрации'
    Click-Control $app 'Открепить'
    Until { Match-Control $app 'Закрепить' } 'обновилась кнопка закрепления'
    Click-Control $app 'Закрепить'
    Until { (Match-Control $app 'Открепить') -and $appQuery.Current.Value -eq 'Проводник' } 'закрепление сохраняет запрос'
    Click-Control $app 'Игры'
    Until { Match-Control $app 'Приложение для правила' } 'доступен ввод пути к игре'
    $game = (Match-Control $app 'Приложение для правила').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $game.SetValue((Join-Path $env:GLASSBAR_DATA 'missing.exe'))
    Until {
        (Match-Control $app 'Файл не найден') -and
        !(Match-Control $app 'Скрывать для приложения').Current.IsEnabled -and
        !(Match-Control $app 'Разрешить для приложения').Current.IsEnabled
    } 'неверный путь не позволяет записать правило'
    $game.SetValue($checks)
    Until { (Match-Control $app 'Разрешить для приложения').Current.IsEnabled } 'существующий файл принимается'
    Click-Control $app 'Панель'
    Click-Control $app 'Свёрнутая линия'
    Until { Match-Control $app 'Ширина линии' } 'есть параметры линии'
    $sliderName = [Windows.Automation.PropertyCondition]::new($ui::NameProperty,'Ширина линии')
    $sliderType = [Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[Windows.Automation.ControlType]::Slider)
    $lineWidth = (Match-Control $app 'GlassBar').FindFirst($scope::Descendants,[Windows.Automation.AndCondition]::new($sliderName,$sliderType))
    $lineWidth.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(400)
    Until { (Get-Content -Raw (Join-Path $env:GLASSBAR_DATA 'settings.json') | ConvertFrom-Json).LineWidth -eq 400 } 'пользовательская ширина линии сохраняется'
    Click-Control $app 'Свёрнутая линия'
    $collapse = Match-Control $app 'Сворачивать панель в линию'
    $collapse.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Click-Control $app 'Назад в Super'
    [Windows.Forms.SendKeys]::SendWait('{ESC}')
    Until { !(Match-Control $app 'Настройки GlassBar') } 'возврат из настроек и закрытие Super'
    $catalog = (New-Object -ComObject Shell.Application).Namespace('shell:AppsFolder')
    $characterMap = $catalog.Items() | Where-Object { $_.Path -like '*\charmap.exe' } | Select-Object -First 1
    if ($characterMap -and !(Get-Process charmap -ErrorAction SilentlyContinue)) {
        Press-Button $app 'Поиск приложений'
        $editType = [System.Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty,[System.Windows.Automation.ControlType]::Edit)
        $own = [System.Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty,$app.Id)
        function Search-Field {
            foreach ($win in $ui::RootElement.FindAll($scope::Children,$own)) {
                $field = $win.FindFirst($scope::Descendants,$editType)
                if ($field) { return $field }
            }
        }
        Until { Search-Field } 'открылось поле поиска приложений'
        $edit = Search-Field
        $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($key)
        Until { Match-Control $app 'Приложения не найдены' } 'пустой результат поиска объяснён'
        Click-Control $app 'Очистить запрос'
        Until { $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq '' } 'поле поиска очищено'
        $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($characterMap.Name)
        Until { Match-Control $app $characterMap.Name } 'поиск нашёл системное приложение'
        $edit.SetFocus()
        if ($ui::FocusedElement.Current.ProcessId -ne $app.Id) { throw 'Поле поиска не получило фокус.' }
        [Windows.Forms.SendKeys]::SendWait('{ENTER}')
        Until { Get-Process charmap -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq $characterMap.Name } } 'Enter запустил приложение из поиска'
        $launched = Get-Process charmap | Where-Object { $_.MainWindowTitle -eq $characterMap.Name } | Select-Object -First 1
        [void]$launched.WaitForInputIdle(3000)
        [void]$launched.CloseMainWindow()
        if (!$launched.WaitForExit(6000)) { throw 'Тестовое приложение из поиска не закрылось.' }
        Start-Sleep -Milliseconds 600
    }
    Press-Button $app 'Громкость'
    Start-Sleep -Milliseconds 450
    Until { Match-Control $app 'Системная громкость' } 'открылась регулировка громкости'
    $slider = Match-Control $app 'Системная громкость'
    $level = $slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value
    if ($level -lt 0 -or $level -gt 100) { throw 'Громкость вне диапазона.' }
    if (Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightness -ErrorAction SilentlyContinue | Where-Object Active) {
        Until { Match-Control $app 'Яркость экрана' } 'регулировка яркости на ноутбуке'
    }
    [Windows.Forms.SendKeys]::SendWait('{ESC}')
    Until { !(Match-Control $app 'Системная громкость') } 'закрылась регулировка громкости'
    $fixture = Start-Process $checks -ArgumentList '--windows',$group -WindowStyle Hidden -PassThru
    Until { (Match-Control $fixture 'GlassBar test A') -and (Match-Control $fixture 'GlassBar test B') } 'оба тестовых окна открыты'
    Until { Match-Control $app 'Checks' } 'незакреплённое приложение появилось'
    Start-Sleep -Milliseconds 350
    Press-Button $app 'Системный трей'
    Until { Match-Control $app 'GlassBar tray fixture' } 'в стеклянном трее появился тестовый значок'
    Start-Sleep -Milliseconds 400
    Press-Button $app 'GlassBar tray fixture' -Right
    Until { $context.WaitOne(0) } 'приложение получило правый клик в трее'
    Start-Sleep -Milliseconds 350
    Press-Button $app 'Системный трей'
    Until { Match-Control $app 'GlassBar tray fixture' } 'повторное открытие трея'
    Click-Control $app 'GlassBar tray fixture'
    Until { $iconClicked.WaitOne(0) } 'щелчок по значку дошёл до тестового приложения'
    Press-Button $app 'Checks'
    Until { (Match-Control $app 'GlassBar test A') -and (Match-Control $app 'GlassBar test B') } 'оба окна доступны в меню'
    Click-Control $app 'GlassBar test A'
    Start-Sleep -Milliseconds 400
    Press-Button $app 'Checks' -Right
    Until { Match-Control $app 'Закрыть все окна' } 'доступно меню для нескольких окон'
    Click-Control $app 'Закрыть · GlassBar test B'
    Until { (Match-Control $fixture 'GlassBar test A') -and !(Match-Control $fixture 'GlassBar test B') } 'закрыто только выбранное окно'
    Click-Control $app 'Checks'
    [void]$fullscreen.Set()
    Until { !(Match-Control $app 'GlassBar') } 'панель и линия скрыты при полноэкранном окне'
    Move-Pointer $center ($screen.Bottom - 2)
    Start-Sleep -Milliseconds 400
    if (Match-Control $app 'GlassBar') { throw 'Панель раскрылась поверх полноэкранного окна.' }
    [void]$finish.Set()
    if (!$fixture.WaitForExit(6000)) { throw 'Тестовое окно не закрылось.' }
    Until { (Match-Control $app 'Super') -and !(Match-Control $app 'Checks') } 'последнее окно закрылось, временный значок исчез'
    if ($CheckConnections) {
        Press-Button $app 'Super'
        Until { Match-Control $app 'Устройства и сети · Wi-Fi' } 'быстрые настройки доступны прямо в Super'
        Click-Control $app 'Устройства и сети · Wi-Fi'
        Until {
            (Match-Control $app 'Отключиться') -or (Match-Control $app 'Подключиться') -or
            (Match-Control $app 'Сети не найдены') -or (Match-Control $app 'Список сетей недоступен') -or
            (Match-Control $app 'Подключение в Windows')
        } 'получен ответ Windows на запрос списка сетей'
        if (Match-Control $app 'Отключиться') { Write-Output 'OK  отображается активная сеть Wi-Fi' }
        Click-Control $app 'Назад'
        Until { Match-Control $app 'Устройства и сети · Bluetooth' } 'доступен переход к Bluetooth'
        Click-Control $app 'Устройства и сети · Bluetooth'
        Until {
            (Match-Control $app 'Сопряжено') -or (Match-Control $app 'Подключено') -or
            (Match-Control $app 'Доступно') -or (Match-Control $app 'Устройства не найдены') -or
            (Match-Control $app 'Открыть параметры Windows')
        } 'получен результат поиска устройств Bluetooth'
        if ((Match-Control $app 'Сопряжено') -or (Match-Control $app 'Подключено')) { Write-Output 'OK  отображается устройство Bluetooth' }
        Click-Control $app 'Назад'
        Until { Match-Control $app 'Настройки GlassBar' } 'возврат из Bluetooth в Super'
        Click-Control $app 'Настройки GlassBar'
        Until { Match-Control $app 'Оформление' } 'шестерёнка в Super открыла настройки'
    }
    Start-Process $exe '--settings' -WindowStyle Hidden -Wait
    Until { Match-Control $app 'Оформление' } 'повторный запуск открыл настройки'
    Click-Control $app 'Виджеты'
    Until { Match-Control $app 'Настроить · Музыка' } 'есть параметры музыки'
    Click-Control $app 'Настроить · Музыка'
    Until { Match-Control $app 'Показывать текст песни' } 'есть переключатель текста песни'
    Until { Match-Control $app 'Только во время воспроизведения' } 'есть переключатель появления музыки'
    $settings = Match-Control $app 'GlassBar Desktop'
    $counterName = [System.Windows.Automation.PropertyCondition]::new($ui::NameProperty,'Counter')
    $counter = $settings.FindFirst($scope::Descendants,$counterName)
    $counter.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Until { !(Match-Control $app 'Прибавить один') } 'виджет скрывается во время работы'
    $counter.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Until { Match-Control $app 'Прибавить один' } 'виджет снова доступен после включения'
    Click-Control $app 'Панель'
    Until { (Match-Control $app 'Системный трей') -and !(Match-Control $app 'Кнопка Super') -and (Match-Control $app 'Super') } 'в настройках нельзя скрыть Super'
    $settings = Match-Control $app 'GlassBar Desktop'
    $settings.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Process $exe '--settings' -WindowStyle Hidden -Wait
    Until { Match-Control $app 'Оформление' } 'повторный вызов настроек'
    Start-Process $exe '--quit' -WindowStyle Hidden -Wait
    if (!$app.WaitForExit(8000)) { throw 'Ошибка выхода.' }
    Until { (Shell-State) -eq $shell } 'восстановление штатной панели после выхода'
    $app = Start-Process $exe '--measure' -WindowStyle Hidden -PassThru
    Until { Match-Control $app 'Прибавить один' } 'повторный запуск после выхода'
    Stop-Process -Id $app.Id -ErrorAction Stop
    Until { !(Test-Path (Join-Path $env:GLASSBAR_DATA 'shell-session.json')) -and (Shell-State) -eq $shell } 'восстановление после принудительного завершения'
}
finally {
    [void]$finish.Set()
    if ($fixture -and !$fixture.HasExited) { [void]$fixture.WaitForExit(3000) }
    if ($app -and !$app.HasExited) { Start-Process $exe '--quit' -WindowStyle Hidden -Wait; [void]$app.WaitForExit(8000) }
    $fullscreen.Dispose(); $finish.Dispose(); $iconClicked.Dispose(); $context.Dispose()
    if ([Windows.Forms.Cursor]::Position -eq $script:lastPointer) { [Windows.Forms.Cursor]::Position = $originalPointer }
    $env:GLASSBAR_DATA = $original
}
