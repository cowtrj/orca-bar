$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
$old = [Environment]::CurrentDirectory
try {
    if (-not (Test-Path -LiteralPath 'out')) { New-Item -ItemType Directory -Path 'out' | Out-Null }
    if (-not (Test-Path -LiteralPath 'out\NativeUIA.dll')) {
Add-Type -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
public class InteropUIA : ITypeLibImporterNotifySink {
 [DllImport("oleaut32.dll",CharSet=CharSet.Unicode,PreserveSig=false)] static extern void LoadTypeLibEx(string path,int mode,[MarshalAs(UnmanagedType.Interface)] out object lib);
 public void ReportEvent(ImporterEventKind e, int n, string message) { if(e == ImporterEventKind.ERROR_REFTOINVALIDTYPELIB) Console.WriteLine(message); }
 public Assembly ResolveRef(object refLib) {throw new Exception("reference not available");}
 public static void Make() {
  object tl;
  LoadTypeLibEx(Environment.SystemDirectory+@"\UIAutomationCore.dll",2,out tl);
  var asm=new TypeLibConverter().ConvertTypeLibToAssembly(tl,"NativeUIA.dll",TypeLibImporterFlags.None,new InteropUIA(),null,null,"NativeUIA",null);
  asm.Save("NativeUIA.dll");
 }
}
'@
[Environment]::CurrentDirectory=(Resolve-Path -LiteralPath '.\out').Path
[InteropUIA]::Make()

    }
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $framework 'csc.exe'
$flags=@('/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll')
foreach ($lib in 'WindowsBase','UIAutomationClient','UIAutomationTypes') {$flags += "/r:$framework\WPF\$lib.dll"}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /out:out\BarSmoke.exe /r:out\NativeUIA.dll $flags tests\BarSmoke.cs tests\BarLive.cs ChatClient.cs Presets.cs
if($LASTEXITCODE -ne 0){throw 'compile failure'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /out:out\ForegroundTests.exe $flags tests\ForegroundTests.cs
if($LASTEXITCODE -ne 0){throw 'foreground tests compile failure'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /out:out\VisibilityTests.exe $flags tests\VisibilityTests.cs ForegroundFollow.cs ChatClient.cs Presets.cs
if($LASTEXITCODE -ne 0){throw 'visibility tests compile failure'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /out:out\StartupTests.exe $flags tests\StartupTests.cs Startup.cs
if($LASTEXITCODE -ne 0){throw 'startup tests compile failure'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /out:out\PresetStoreTests.exe $flags tests\PresetStoreTests.cs Presets.cs
if($LASTEXITCODE -ne 0){throw 'preset tests compile failure'}

} finally {
    [Environment]::CurrentDirectory = $old
    Pop-Location
}
