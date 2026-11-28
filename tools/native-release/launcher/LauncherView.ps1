# Signed-inventory native view. Only fixed actions leave this process.
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
$form = New-Object System.Windows.Forms.Form
$form.Text = 'Spacewars'
$form.Icon = New-Object System.Drawing.Icon((Join-Path $PSScriptRoot 'Spacewars.ico'))
$form.ClientSize = New-Object System.Drawing.Size(720,420)
$form.FormBorderStyle = 'FixedSingle'
$form.MaximizeBox = $false
$form.StartPosition = 'CenterScreen'
$form.AutoScaleMode = 'Dpi'
$form.BackColor = [System.Drawing.Color]::FromArgb(14,23,36)
$form.ForeColor = [System.Drawing.Color]::WhiteSmoke

function Label($parent,$text,$size,$x,$y,$width,$height,$color,$weight='Regular') {
 $label = New-Object System.Windows.Forms.Label
 $label.Text=$text; $label.Location=New-Object System.Drawing.Point($x,$y)
 $label.Size=New-Object System.Drawing.Size($width,$height)
 $label.Font=New-Object System.Drawing.Font('Segoe UI',$size,([System.Drawing.FontStyle]$weight))
 $label.ForeColor=$color; $label.BackColor=[System.Drawing.Color]::Transparent
 $label.AutoEllipsis=$true
 $parent.Controls.Add($label)
 return $label
}

$ink=[System.Drawing.Color]::FromArgb(240,247,255)
$muted=[System.Drawing.Color]::FromArgb(194,214,232)
$accent=[System.Drawing.Color]::FromArgb(125,227,237)
$coverImage=New-Object System.Drawing.Bitmap(672,278)
$canvas=[System.Drawing.Graphics]::FromImage($coverImage)
$canvas.Clear([System.Drawing.Color]::FromArgb(8,16,26))
$coverPath=Join-Path $PSScriptRoot 'LauncherCover.png'
if(Test-Path -LiteralPath $coverPath) {
 $source=[System.Drawing.Image]::FromFile($coverPath)
 try {
  $scale=[Math]::Max(672.0/$source.Width,278.0/$source.Height)
  $canvas.InterpolationMode=[System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $canvas.DrawImage($source,[single]((672-$source.Width*$scale)/2),[single]((278-$source.Height*$scale)/2),[single]($source.Width*$scale),[single]($source.Height*$scale))
 } finally { $source.Dispose() }
}
$shade=New-Object System.Drawing.Drawing2D.LinearGradientBrush(
 (New-Object System.Drawing.Rectangle(0,0,672,278)),
 [System.Drawing.Color]::FromArgb(250,7,14,23),
 [System.Drawing.Color]::FromArgb(0,7,14,23),
 [System.Drawing.Drawing2D.LinearGradientMode]::Horizontal)
$blend=New-Object System.Drawing.Drawing2D.ColorBlend(4)
$blend.Colors=[System.Drawing.Color[]]@(
 [System.Drawing.Color]::FromArgb(250,7,14,23),
 [System.Drawing.Color]::FromArgb(215,7,14,23),
 [System.Drawing.Color]::FromArgb(0,7,14,23),
 [System.Drawing.Color]::FromArgb(0,7,14,23))
$blend.Positions=[single[]]@(0,.46,.86,1)
$shade.InterpolationColors=$blend
$canvas.FillRectangle($shade,0,0,672,278)
$shade.Dispose(); $canvas.Dispose()
$cover=New-Object System.Windows.Forms.Panel
$cover.Location=New-Object System.Drawing.Point(24,20); $cover.Size=New-Object System.Drawing.Size(672,278)
$cover.BackgroundImage=$coverImage; $cover.BackgroundImageLayout='Stretch'
$form.Controls.Add($cover)
$wordmark=Label $cover 'SPACEWARS' 17 22 20 300 32 $ink 'Bold'
$heading=Label $cover 'Проверяем обновления' 22 22 128 415 66 $accent 'Bold'
$release=Label $cover '' 38 20 120 395 66 $ink 'Bold'
$highlight=Label $cover '' 11 22 185 342 46 $ink
$message=Label $cover 'Проверка обновлений…' 10 22 201 380 48 $muted
$version=Label $form '' 9 24 326 330 24 $muted
$progress=New-Object System.Windows.Forms.ProgressBar
$progress.Location=New-Object System.Drawing.Point(24,309)
$progress.Size=New-Object System.Drawing.Size(672,7)
$progress.Visible=$false; $form.Controls.Add($progress)
$history=New-Object System.Windows.Forms.LinkLabel
$history.Text='История обновлений ↗'
$history.LinkColor=$accent; $history.ActiveLinkColor=$ink; $history.VisitedLinkColor=$accent
$history.Location=New-Object System.Drawing.Point(24,364)
$history.Size=New-Object System.Drawing.Size(220,40)
$history.Font=New-Object System.Drawing.Font('Segoe UI',10,[System.Drawing.FontStyle]::Underline)
$history.AccessibleDescription='Открыть все выпуски Spacewars на GitHub'
$history.Add_LinkClicked({Start-Process 'https://github.com/afonasev/spacewars/releases'})
$form.Controls.Add($history)

function Button($text,$x,$width) {
 $button=New-Object System.Windows.Forms.Button
 $button.Text=$text; $button.Location=New-Object System.Drawing.Point($x,346)
 $button.Size=New-Object System.Drawing.Size($width,44)
 $button.Font=New-Object System.Drawing.Font('Segoe UI',10,[System.Drawing.FontStyle]::Bold)
 $button.FlatStyle='Flat'; $button.FlatAppearance.BorderSize=0
 $button.BackColor=[System.Drawing.Color]::FromArgb(36,54,74)
 $form.Controls.Add($button)
 return $button
}
$play=Button 'Играть сейчас' 522 174
$play.BackColor=$accent
$play.ForeColor=[System.Drawing.Color]::FromArgb(9,35,39)
$secondary=Button '' 538 158
$secondary.Visible=$false
$form.AcceptButton=$play
$statusCompact=New-Object System.Drawing.Font('Segoe UI',13,[System.Drawing.FontStyle]::Bold)
$statusLarge=$heading.Font
$play.Add_Click({[Console]::Out.WriteLine('play');[Console]::Out.Flush()})
$secondary.Add_Click({
 if($secondary.Text.StartsWith('Обновить') -or $secondary.Text.StartsWith('Установить') -or $secondary.Text -eq 'Повторить'){
  $answer=[System.Windows.Forms.MessageBox]::Show($form,'Согласны установить обновление Spacewars?','Обновление Spacewars',[System.Windows.Forms.MessageBoxButtons]::YesNo,[System.Windows.Forms.MessageBoxIcon]::Question,[System.Windows.Forms.MessageBoxDefaultButton]::Button2)
  if($answer -ne [System.Windows.Forms.DialogResult]::Yes){return}
 }
 [Console]::Out.WriteLine('secondary');[Console]::Out.Flush()
})
Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Threading;
public static class LauncherInput {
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
[LauncherInput]::Start()
$timer=New-Object System.Windows.Forms.Timer
$timer.Interval=100
$timer.Add_Tick({
 $line=$null
 if(![LauncherInput]::Lines.TryDequeue([ref]$line)){
  if([LauncherInput]::Ended){$form.Close()}
  return
 }
 try {
  $s=$line|ConvertFrom-Json
  $heading.Text=$s.title; $version.Text=$s.version
  $hasRelease=![string]::IsNullOrEmpty($s.release)
  $hasHighlight=![string]::IsNullOrEmpty($s.highlight)
  $release.Text=$s.release; $release.Visible=$hasRelease
  $highlight.Text=$s.highlight; $highlight.Visible=$hasHighlight
  if($hasRelease){
   $heading.Font=$statusCompact; $heading.Top=93; $heading.Height=29
  }else{
   $heading.Font=$statusLarge; $heading.Top=128; $heading.Height=66
  }
  if($hasHighlight){
   $message.Top=235; $message.Height=29
  }else{
   $message.Top=if($hasRelease){187}else{201}
   $message.Height=48
  }
  $message.Text=if($null -ne $s.detail){$s.detail}else{$s.message}
  $play.Text=$s.primary; $play.Enabled=!$s.busy
  $secondary.Text=$s.secondary; $secondary.Visible=![string]::IsNullOrEmpty($s.secondary)
  $secondary.Enabled=!$s.busy
  if($secondary.Visible){$play.Left=352}else{$play.Left=522}
  $updateAccent=$secondary.Visible -and $s.secondary -ne 'Отменить'
  $neutral=[System.Drawing.Color]::FromArgb(36,54,74); $buttonInk=[System.Drawing.Color]::FromArgb(9,35,39)
  if($updateAccent){$play.BackColor=$neutral;$play.ForeColor=$ink;$secondary.BackColor=$accent;$secondary.ForeColor=$buttonInk}
  else{$play.BackColor=$accent;$play.ForeColor=$buttonInk;$secondary.BackColor=$neutral;$secondary.ForeColor=$ink}
  # Older helpers describe progress using the original localized message.
  if($null -ne $s.show_progress){$progress.Visible=$s.show_progress}
  else{$progress.Visible=$s.message.StartsWith('Загрузка') -or $s.message -eq 'Установка…'}
  if($s.progress -lt 0){$progress.Style='Marquee'}else{$progress.Style='Continuous';$progress.Value=[Math]::Max(0,[Math]::Min(100,$s.progress))}
 } catch { $form.Close();return }
})
$form.Add_Shown({$timer.Start()})
try {[System.Windows.Forms.Application]::Run($form)}finally{$timer.Stop();$timer.Dispose();$form.Dispose();$coverImage.Dispose();$statusCompact.Dispose();$statusLarge.Dispose()}
