param([string]$Destination = (Join-Path $PSScriptRoot 'release\OrcaBar-1.1.1'), [switch]$Zip)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Microsoft .NET Framework 4.8 is required.' }
if ((Test-Path -LiteralPath $Destination) -or ($Zip -and (Test-Path -LiteralPath "$Destination.zip"))) {
    throw 'Output exists. Specify a new -Destination to keep existing versions and presets intact.'
}
$folder = (New-Item -Path $Destination -ItemType Directory).FullName
$ico = Join-Path $folder 'OrcaBar.ico'
Add-Type -AssemblyName System.Drawing
$bitmap = New-Object System.Drawing.Bitmap 64,64
$g = [Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.FillEllipse([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(22,30,43)),1,1,62,62)
$pen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(98,220,196),5)
$pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
$g.DrawBezier($pen,12,34,27,34,21,5,43,27)
$g.DrawBezier($pen,15,45,35,44,26,29,36,38)
$g.DrawBezier($pen,36,38,40,42,46,45,52,37)
$g.Dispose()
$pen.Dispose()
$icon = [Drawing.Icon]::FromHandle($bitmap.GetHicon())
$file = [IO.File]::Create($ico)
try { $icon.Save($file) } finally { $file.Dispose(); $icon.Dispose(); $bitmap.Dispose() }
$references = @('System.dll','System.Core.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Windows.Forms.dll','System.Xaml.dll')
foreach ($lib in 'WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes') {
    $references += (Join-Path $framework "WPF\$lib.dll")
}
$flags = $references | ForEach-Object { "/r:$_" }
$flags += "/r:System.Xml.dll"
$flags += "/resource:$PSScriptRoot\assets\OAI_OpenAI-Blossom_Black.svg,OpenAI.svg"
$flags += "/resource:$PSScriptRoot\assets\antigravity-logo.png,Antigravity.png"
$sources = 'Bar.cs','ChatClient.cs','Presets.cs','AgentIcon.cs','PresetDialog.cs','PresetManager.cs',
    'ForegroundFollow.cs','IdleMemory.cs','Startup.cs','PopupMenu.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /codepage:65001 /target:winexe /platform:x86 /optimize+ "/win32icon:$ico" "/out:$folder\OrcaBar.exe" $flags $sources
if ($LASTEXITCODE -ne 0) { throw 'C# build failed.' }
Remove-Item -LiteralPath $ico
foreach ($item in 'presets.json','presets.codex.example.json','README.md','README.zh-CN.md') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $item) -Destination $folder
}
$images = New-Item -ItemType Directory -Path (Join-Path $folder 'docs\images')
foreach ($item in 'capsule.png','manager.png') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "docs\images\$item") -Destination $images.FullName
}
if ($Zip) { Compress-Archive -LiteralPath $folder -DestinationPath "$folder.zip" -CompressionLevel Optimal }
Write-Output $folder
