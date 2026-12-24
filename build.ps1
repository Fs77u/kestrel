# 追加インストール不要。Windows 付属の C# コンパイラで kestrel.exe を作る
param([string]$Out="$PSScriptRoot\kestrel.exe")
$ErrorActionPreference='Stop'; $here=$PSScriptRoot; $fw="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wm="$env:WINDIR\System32\WinMetadata"
$refs=@("$fw\System.dll","$fw\System.Core.dll","$fw\System.Drawing.dll","$fw\System.Windows.Forms.dll","$fw\System.Web.Extensions.dll","$fw\System.Xaml.dll","$fw\System.Runtime.dll","$fw\System.Threading.Tasks.dll","$fw\System.Runtime.InteropServices.WindowsRuntime.dll","$fw\System.Runtime.WindowsRuntime.dll",
 "$fw\WPF\WindowsBase.dll","$fw\WPF\PresentationCore.dll","$fw\WPF\PresentationFramework.dll","$fw\WPF\UIAutomationClient.dll","$fw\WPF\UIAutomationTypes.dll",
 "$wm\Windows.Foundation.winmd","$wm\Windows.Media.winmd","$wm\Windows.Graphics.winmd","$wm\Windows.Storage.winmd","$wm\Windows.Globalization.winmd")
# 長い文章をまとめて圧縮し、埋め込む
$txt=[IO.Path]::GetTempFileName(); $u=New-Object Text.UTF8Encoding($false); $sb=New-Object Text.StringBuilder
Get-ChildItem "$here\src\text"|sort Name|%{ [void]$sb.Append($_.Name+[char]0+[IO.File]::ReadAllText($_.FullName,$u).Replace("`r`n","`n")+[char]0) }
$fs=[IO.File]::Create($txt); $z=New-Object IO.Compression.DeflateStream($fs,[IO.Compression.CompressionLevel]::Optimal); $b=$u.GetBytes($sb.ToString()); $z.Write($b,0,$b.Length); $z.Close(); $fs.Close()
$a=@('/nologo','/target:winexe','/platform:x64','/optimize+','/unsafe','/codepage:65001','/nowarn:1701,1702',"/out:$Out","/resource:$txt,t")+($refs|%{"/r:$_"})+(Get-ChildItem "$here\src\*.cs"|% FullName)
& "$fw\csc.exe" $a
$rc=$LASTEXITCODE; [IO.File]::Delete($txt); if($rc -ne 0){ exit 1 }; "OK $((Get-Item $Out).Length/1KB) KB"
