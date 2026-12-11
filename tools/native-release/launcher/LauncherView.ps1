# The signed native view uses only the fixed play and secondary pipe commands.
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Threading;
public static class LauncherInput {
 [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError=true)]
 public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
 public static readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
 public static volatile bool Ended;
 public static void Start() {
  var reader = new Thread(() => {
   try { string line; while ((line = Console.ReadLine()) != null) {
    if (line.Length > 16384) break;
    Lines.Enqueue(line);
   }} finally { Ended = true; }
  });
  reader.IsBackground = true; reader.Start();
 }
}
'@
# The bootstrap manifest belongs to a different process. Set the actual UI
# thread's DPI context before WPF creates its first HWND (including popups).
[AppContext]::SetSwitch('Switch.System.Windows.DoNotScaleForDpiChanges', $false)
if ([LauncherInput]::SetThreadDpiAwarenessContext([IntPtr](-4)) -eq [IntPtr]::Zero) {
    throw 'Windows could not enable Per-Monitor V2 for the launcher.'
}
Add-Type -AssemblyName PresentationFramework
[xml]$layout = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'LauncherView.xaml') -Raw -Encoding UTF8
$reader = New-Object System.Xml.XmlNodeReader $layout
try { $window = [System.Windows.Markup.XamlReader]::Load($reader) } finally { $reader.Close() }
foreach ($name in 'Cover','Status','Progress','Version','VersionLabel','Secondary','Play') {
    Set-Variable -Name $name -Value ($window.FindName($name))
}
$window.Icon = [System.Windows.Media.Imaging.BitmapFrame]::Create([Uri](Join-Path $PSScriptRoot 'Spacewars.ico'))
$coverPath = Join-Path $PSScriptRoot 'LauncherCover.png'
if (Test-Path -LiteralPath $coverPath) {
    $Cover.Source = [System.Windows.Media.Imaging.BitmapFrame]::Create([Uri]$coverPath)
}

$menu = New-Object System.Windows.Controls.ContextMenu
$menu.MaxWidth = 480
$menu.PlacementTarget = $Version
$menu.Placement = 'Bottom'
function Add-Detail([string]$text) {
    $item = New-Object System.Windows.Controls.MenuItem
    $label = New-Object System.Windows.Controls.TextBlock
    $label.Text = $text
    $label.MaxWidth = 405
    $label.TextWrapping = 'Wrap'
    $item.Header = $label
    $item.Focusable = $false
    $item.IsHitTestVisible = $false
    [void]$menu.Items.Add($item)
}
$Version.Add_Click({
    $menu.Items.Clear()
    foreach ($line in $script:details) { if ($line) { Add-Detail $line } }
    [void]$menu.Items.Add((New-Object System.Windows.Controls.Separator))
    $history = New-Object System.Windows.Controls.MenuItem
    $history.Header = 'История обновлений ↗'
    $history.Add_Click({ Start-Process 'https://github.com/afonasev/spacewars/releases' })
    [void]$menu.Items.Add($history)
    $menu.IsOpen = $true
})
$Play.Add_Click({ [Console]::Out.WriteLine('play'); [Console]::Out.Flush() })
$Secondary.Add_Click({
    if ($script:action -in 'Обновить','Установить','Повторить') {
        $answer = [System.Windows.MessageBox]::Show($window,'Согласны установить обновление Spacewars?',
            'Обновление Spacewars','YesNo','Question','No')
        if ($answer -ne 'Yes') { return }
    }
    [Console]::Out.WriteLine('secondary'); [Console]::Out.Flush()
})
function Render($state) {
    $installed = [string]$state.version
    $caption = $installed -replace '^Текущая версия (\S+).*$', 'Версия $1'
    if ($installed.EndsWith(' · test') -and !$caption.EndsWith(' · test')) { $caption += ' · test' }
    $VersionLabel.Text = $caption
    [System.Windows.Automation.AutomationProperties]::SetName($Version, "$caption. Сведения о версии")
    $script:action = [string]$state.secondary
    $Secondary.Content = $script:action
    if ($script:action -eq 'Обновить' -and $state.release) {
        $Secondary.Content = 'Обновить до ' + $state.release.TrimStart('v')
    }
    $Secondary.Visibility = if ($script:action) { 'Visible' } else { 'Collapsed' }
    $Play.Content = if ($state.primary -and $state.primary -ne 'Играть сейчас') { $state.primary } else { 'Играть' }
    $Play.IsEnabled = !$state.busy
    $Secondary.IsEnabled = !$state.busy
    $script:details = @($installed, $state.message, $state.highlight)

    # Old installed update hosts send localized presentation fields without a state ID.
    $message = [string]$state.message
    $quiet = $message -eq 'Последняя версия — проверено' -or
             $message.StartsWith('Доступна новая версия ') -or $message.StartsWith('Готова к установке версия ')
    $Status.Text = if ($quiet) { '' } else { $message }
    $Status.Visibility = if ($Status.Text) { 'Visible' } else { 'Collapsed' }
    $loading = if ($null -ne $state.show_progress) { $state.show_progress } else {
        $message.StartsWith('Загрузка') -or $message -eq 'Установка…'
    }
    $Progress.Visibility = if ($loading) { 'Visible' } else { 'Collapsed' }
    $Progress.IsIndeterminate = $state.progress -lt 0
    $Progress.Value = [Math]::Max(0,[Math]::Min(100,[int]$state.progress))
}
[LauncherInput]::Start()
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(100)
$timer.Add_Tick({
    $line = $null
    if ([LauncherInput]::Lines.TryDequeue([ref]$line)) {
        if ($line -ne $script:lastLine) {
            Render ($line | ConvertFrom-Json)
            $script:lastLine = $line
        }
    } elseif ([LauncherInput]::Ended) { $window.Close() }
})
$timer.Start()
try { [void]$window.ShowDialog() } finally { $timer.Stop() }
