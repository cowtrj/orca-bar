param([Parameter(Mandatory=$true)][string]$TestFolder)
$ErrorActionPreference='Stop'
$folder=(Resolve-Path -LiteralPath $TestFolder).Path
$testRoot=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\out')).Path+'\'
if(!$folder.StartsWith($testRoot,[StringComparison]::OrdinalIgnoreCase)){throw 'Use an isolated test build in out\'}
$path=Join-Path $folder OrcaBar.exe
$file=Join-Path $folder presets.json
$apps=@(Get-Process OrcaBar | Where-Object {$_.Path -eq $path})
if($apps.Count -ne 1){throw 'Expected exactly one test instance'}
$barPid=$apps[0].Id
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using Accessibility;
public class PresetProbe {
 delegate bool Visitor(IntPtr h,IntPtr state);
 [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visitor,IntPtr state);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder title,int size);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,System.Text.StringBuilder title,int size);
 public static IntPtr Find(int pid,string name) {
  IntPtr found=IntPtr.Zero;
  EnumWindows((h,state)=>{
   int owner;
   var s=new System.Text.StringBuilder(256);
   if(GetWindowThreadProcessId(h,out owner)==0 || owner!=pid || !IsWindowVisible(h))return true;
   if(name=="menu" ? GetClassName(h,s,s.Capacity)>0 && s.ToString()=="#32768"
                   : GetWindowText(h,s,s.Capacity)>0 && name==s.ToString())found=h;
   return true;
  },IntPtr.Zero);
  return found;
 }
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
 [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr h,uint id,ref Guid type,[MarshalAs(UnmanagedType.Interface)] out IAccessible acc);
 public static bool Free(int n) {
  if(!RegisterHotKey(IntPtr.Zero,3134,7,(uint)(0x70+n-1))) {
   if(Marshal.GetLastWin32Error()!=1409)throw new Exception("Key state unknown");
   return false;
  }
  if(!UnregisterHotKey(IntPtr.Zero,3134))throw new Exception("Key unregister failed");
  return true;
 }
 public static bool Reserve(){return RegisterHotKey(IntPtr.Zero,3135,7,0x78);}
 public static void Release(){if(!UnregisterHotKey(IntPtr.Zero,3135))throw new Exception("Test key release failed");}
 public static string Choose(IntPtr h,string target,string disabled) {
  Guid id=typeof(IAccessible).GUID;
  IAccessible menu;
  int hr=AccessibleObjectFromWindow(h,0xFFFFFFFC,ref id,out menu);
  if(hr!=0)throw new Exception("MSAA "+hr);
  string all="";
  IAccessible selected=null; int child=0;
  bool boundary=disabled=="" || disabled=="global";
  for(int i=1;i<=menu.accChildCount;i++) {
   var entry=menu.get_accChild(i) as IAccessible;
   int num=entry==null?i:0;
   if(entry==null)entry=menu;
   string label=entry.get_accName(num);
   bool enabled=(Convert.ToInt32(entry.get_accState(num))&1)==0;
   all+=label+(enabled?"":" (disabled)")+" | ";
   if(label==target && enabled){selected=entry;child=num;}
   if(label==disabled && !enabled)boundary=true;
  }
  if(!boundary || selected==null || (disabled=="global" && all.Contains("编辑「")))throw new Exception(all);
  selected.accDoDefaultAction(child);
  return all;
 }
}
'@
$el=[System.Windows.Automation.AutomationElement]
$desc=[System.Windows.Automation.TreeScope]::Descendants
function Check-Test($value,[string]$message) { if(!$value){throw "FAIL $message"} }
function Find-Window([string]$name) {
    foreach($attempt in 1..35){
        $handle=[PresetProbe]::Find($barPid,$name)
        if($handle -ne [IntPtr]::Zero){return $el::FromHandle($handle)}
        Start-Sleep -Milliseconds 55
    }
    throw "Missing window $name $($bar.Current.ItemStatus)"
}
function Get-Control($win,[string]$id) {
    $win.FindFirst($desc,[System.Windows.Automation.PropertyCondition]::new($el::AutomationIdProperty,$id))
}
function Confirm-Target($ui) {
    Check-Test ($ui -and $ui.Current.ProcessId -eq $barPid -and (Get-Process -Id $barPid).Path -eq $path -and !$ui.Current.IsOffscreen -and $ui.Current.IsEnabled) 'target identity or state'
}
function Invoke-Button($win,[string]$id) {
    $ui=Get-Control $win $id
    Confirm-Target $ui
    if($id -in '6','7') {
        Check-Test ($win.Current.ClassName -ceq '#32770' -and $win.Current.Name -ceq '删除预设' -and $ui.Current.ClassName -eq 'Button' -and $ui.Current.NativeWindowHandle -ne 0) 'native confirmation'
        Check-Test ([PresetProbe]::PostMessage([IntPtr]$ui.Current.NativeWindowHandle,0xf5,[IntPtr]::Zero,[IntPtr]::Zero)) 'confirmation click'
    } else {
        $ui.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    Start-Sleep -Milliseconds 145
}
function Get-Field($win,[string]$id) {
    $ui=Get-Control $win $id
    Confirm-Target $ui
    $ui.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
}
function Set-Field($win,[string]$id,[string]$text) {
    $f=Get-Field $win $id
    $f.SetValue($text)
    Check-Test ($f.Current.Value -ceq $text) "field $id"
}
function Select-Menu([string]$id,[string]$label,[string]$disabled='') {
    $location=-1
    if($id) {
        $target=Get-Control $bar $id
        Confirm-Target $target
        $rect=$target.Current.BoundingRectangle
        $location=([int]($rect.X+$rect.Width/2) -band 65535) -bor ([int]($rect.Y+$rect.Height/2) -shl 16)
    }
    Confirm-Target $bar
    $hwnd=[IntPtr]$bar.Current.NativeWindowHandle
    Check-Test ([PresetProbe]::PostMessage($hwnd,0x7b,$hwnd,[IntPtr]$location)) "context $id"
    Start-Sleep -Milliseconds 120
    $menu=[PresetProbe]::Find($barPid,'menu')
    Check-Test ($menu -ne [IntPtr]::Zero -and (Get-Process -Id $barPid).Path -eq $path) 'menu identity'
    $labels=[PresetProbe]::Choose($menu,$label,$disabled)
    "menu $id -> $label ($labels)"
    Start-Sleep -Milliseconds 180
}
function Read-Config { (Get-Content -LiteralPath $file -Encoding UTF8 -Raw|ConvertFrom-Json).presets }
$bar=Find-Window 'Orca 快切'
Check-Test ($bar.Current.ClassName -ceq 'Window') 'bar'
$initial=@(Read-Config)
Check-Test ($initial.Count -eq 2 -and $initial[0].name -ceq '管理测试' -and $initial[0].switchHotkey -ceq 'Ctrl+Alt+Shift+F6' -and $initial[1].name -ceq '排序测试') 'test fixture required'
Check-Test (![PresetProbe]::Free(6) -and [PresetProbe]::Free(7) -and [PresetProbe]::Free(8)) 'initial shortcut state'
$selected=(Get-Control $bar 'Switch0').Current.ItemStatus
"before edit: $selected"
Select-Menu 'Fill0' '编辑「管理测试」…' '左移'
$edit=Find-Window '编辑预设'
Check-Test ((Get-Field $edit 'PresetName').Current.Value -ceq '管理测试' -and (Get-Field $edit 'PresetModel').Current.Value -ceq 'Gemini Helium' -and (Get-Field $edit 'PresetEffort').Current.Value -ceq 'Low' -and (Get-Field $edit 'PresetHotkey').Current.Value -ceq 'Ctrl+Alt+Shift+F6') 'editor prefill'
Set-Field $edit 'PresetName' 'GPT 主力'
$radio=Get-Control $edit 'AgentCodex'
Confirm-Target $radio
$radio.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Set-Field $edit 'PresetModel' 'GPT-6.3-Astra'
Set-Field $edit 'PresetEffort' 'Ultra'
Set-Field $edit 'PresetText' '测试中文 Test'
Set-Field $edit 'PresetHotkey' 'Ctrl+Alt+Shift+F7'
Set-Field $edit 'PresetFillHotkey' 'Ctrl+Alt+Shift+F8'
Invoke-Button $edit 'SavePreset'
$edited=@(Read-Config)[0]
Check-Test ($edited.name -ceq 'GPT 主力' -and $edited.agent -ceq 'codex' -and $edited.model -ceq 'GPT-6.3-Astra' -and $edited.effort -ceq 'Ultra' -and $edited.text -ceq '测试中文 Test' -and $edited.unknown.keep -eq '保留') 'persist edit'
$main=Get-Control $bar 'Switch0'
Check-Test ($main.Current.HelpText.Contains('GPT-6.3-Astra (Ultra)') -and $main.Current.HelpText.Contains('测试中文 Test') -and $main.Current.AcceleratorKey -ceq 'Ctrl+Alt+Shift+F7' -and (Get-Control $main 'IconCodex')) 'name, icon and accessible description'
Check-Test ([PresetProbe]::Free(6) -and ![PresetProbe]::Free(7) -and ![PresetProbe]::Free(8)) 'swapped keys'
"PASS edit / icon / accessible description / keys / extension, highlight=$($main.Current.ItemStatus)"
Check-Test ($main.Current.ItemStatus -ceq $selected) 'edit recent preset'
Select-Menu 'Switch0' '右移' '左移'
Check-Test (@(Read-Config)[1].name -ceq 'GPT 主力' -and (Get-Control $bar 'Switch1').Current.Name -ceq '切换 GPT 主力') 'right'
Check-Test ((Get-Control $bar 'Switch1').Current.ItemStatus -ceq $selected) 'move recent preset'
Select-Menu 'Fill1' '左移' '右移'
Check-Test (@(Read-Config)[0].name -ceq 'GPT 主力') 'left'
Select-Menu '' '管理预设…' 'global'
$manager=Find-Window '管理预设'
Check-Test (!(Get-Control $manager 'Up0').Current.IsEnabled -and !(Get-Control $manager 'Down1').Current.IsEnabled) 'boundary'
Invoke-Button $manager 'Down0'
Check-Test (@(Read-Config)[1].name -ceq 'GPT 主力' -and (Get-Control $manager 'Edit1').Current.Name.Contains('GPT 主力')) 'down'
Invoke-Button $manager 'Up1'
Check-Test (@(Read-Config)[0].name -ceq 'GPT 主力') 'up'
'PASS both menus and manager order / disabled boundaries'
Invoke-Button $manager 'Edit0'
$edit=Find-Window '编辑预设'
Check-Test ((Get-Field $edit 'PresetText').Current.Value -ceq '测试中文 Test' -and (Get-Field $edit 'PresetFillHotkey').Current.Value -ceq 'Ctrl+Alt+Shift+F8' -and (Get-Field $edit 'PresetEffort').Current.Value -ceq 'Ultra') 'prefill codex'
Set-Field $edit 'PresetText' ''
Set-Field $edit 'PresetEffort' 'Max'
Invoke-Button $edit 'SavePreset'
Check-Test ((Get-Control $bar 'Fill0').Current.HelpText.Contains('GPT-6.3-Astra (Max)')) 'computed text'
Invoke-Button $manager 'Delete0'
Invoke-Button (Find-Window '删除预设') '7'
Check-Test (@(Read-Config).Count -eq 2) 'cancel delete'
Invoke-Button $manager 'Delete0'
Invoke-Button (Find-Window '删除预设') '6'
Check-Test (@(Read-Config).Count -eq 1 -and [PresetProbe]::Free(7) -and [PresetProbe]::Free(8)) 'delete release'
Check-Test ((Get-Control $bar 'Switch0').Current.ItemStatus -ne '最近切换') 'clear highlight after deletion'
Invoke-Button $manager 'Delete0'
Invoke-Button (Find-Window '删除预设') '6'
Check-Test (@(Read-Config).Count -eq 0 -and (Get-Control $bar 'AddPreset') -and !(Get-Control $bar 'Switch0')) 'delete last'
'PASS manager edit / computed text / cancel and confirm delete / both keys released / empty'
Invoke-Button $manager 'ManagerClose'
Invoke-Button $bar 'AddPreset'
$add=Find-Window '添加预设'
Set-Field $add 'PresetName' '重新创建'
Invoke-Button $add 'SavePreset'
Check-Test (@(Read-Config)[0].name -ceq '重新创建' -and (Get-Control $bar 'Switch0').Current.Name -ceq '切换 重新创建') 'recreate'
Select-Menu 'Switch0' '删除「重新创建」' '左移'
Invoke-Button (Find-Window '删除预设') '6'
Check-Test (@(Read-Config).Count -eq 0 -and (Get-Control $bar 'AddPreset')) 'context delete last'
Start-Sleep -Milliseconds 440
Select-Menu '' '管理预设…' 'global'
$manager=Find-Window '管理预设'
Invoke-Button $manager 'ManagerAdd'
$add=Find-Window '添加预设'
Set-Field $add 'PresetName' '从管理窗口创建'
Invoke-Button $add 'SavePreset'
Check-Test (@(Read-Config)[0].name -ceq '从管理窗口创建' -and (Get-Control $manager 'Edit0').Current.Name.Contains('从管理窗口创建')) 'manager recreate'
Check-Test ([PresetProbe]::Reserve()) 'need free Ctrl+Alt+Shift+F9'
try {
    Invoke-Button $manager 'Edit0'
    $edit=Find-Window '编辑预设'
    Set-Field $edit 'PresetHotkey' 'Ctrl+Alt+Shift+F9'
    Invoke-Button $edit 'SavePreset'
    Check-Test ($bar.Current.ItemStatus.Contains('Ctrl+Alt+Shift+F9 已被占用') -and (Get-Control $manager 'ManagerStatus').Current.Name.Contains('Ctrl+Alt+Shift+F9')) 'conflict feedback'
} finally { [PresetProbe]::Release() }
Invoke-Button $manager 'ManagerClose'
Select-Menu '' '重载配置' 'global'
Check-Test (![PresetProbe]::Free(9) -and (Get-Control $bar 'Switch0').Current.AcceleratorKey -ceq 'Ctrl+Alt+Shift+F9') 'hotkey recovery'
'PASS re-add on empty pill / right-click delete last / re-add in manager / conflict recovery'
