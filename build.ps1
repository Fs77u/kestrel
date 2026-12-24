# 追加インストール不要。Windows 付属の C# コンパイラで kestrel.exe を作る
$ErrorActionPreference='Stop'; $here=$PSScriptRoot; $fw="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wm="$env:WINDIR\System32\WinMetadata"
$refs=@("$fw\System.dll","$fw\System.Core.dll","$fw\System.Drawing.dll","$fw\System.Windows.Forms.dll","$fw\System.Web.Extensions.dll","$fw\Microsoft.CSharp.dll","$fw\System.Xaml.dll","$fw\System.Runtime.dll","$fw\System.Threading.Tasks.dll","$fw\System.Runtime.InteropServices.WindowsRuntime.dll","$fw\System.Runtime.WindowsRuntime.dll",
 "$fw\WPF\WindowsBase.dll","$fw\WPF\PresentationCore.dll","$fw\WPF\PresentationFramework.dll","$fw\WPF\UIAutomationClient.dll","$fw\WPF\UIAutomationTypes.dll",
 "$wm\Windows.Foundation.winmd","$wm\Windows.Media.winmd","$wm\Windows.Graphics.winmd","$wm\Windows.Storage.winmd","$wm\Windows.Globalization.winmd")
$a=@('/nologo','/target:winexe','/platform:x64','/optimize+','/unsafe','/codepage:65001','/nowarn:1701,1702',"/out:$here\kestrel.exe")+($refs|%{"/r:$_"})+(Get-ChildItem "$here\src\*.cs"|% FullName)
& "$fw\csc.exe" $a
if($LASTEXITCODE -ne 0){ exit 1 }; "OK $((Get-Item "$here\kestrel.exe").Length/1KB) KB"
