# 試験用Chromeを独立したプロファイルで開き、窓が本当に出たときだけその番号を返す。-Close 番号 で閉じる
param([string]$Profile,[string]$Page,[int]$Close)
if ($Close) { $p = Get-CimInstance Win32_Process -Filter "ProcessId=$Close"; if ($p -and $p.CommandLine -like '*kestrel-test*') { $q = Get-Process -Id $Close; $q.MainWindowTitle; [void]$q.CloseMainWindow(); [void]$q.WaitForExit(4000) }; exit }
Add-Type 'using System; using System.Runtime.InteropServices; public class W { [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, int f, int e); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); }'
$a = "--user-data-dir=`"$Profile`" --disable-sync --no-first-run --no-default-browser-check --window-size=1100,800 --app=`"$Page`""
Get-CimInstance Win32_Process -Filter "Name='chrome.exe'" | ? { $_.CommandLine -like "*$Profile*" -and $_.CommandLine -notlike '*--type=*' } | % { Stop-Process -Id $_.ProcessId -Force; Start-Sleep -Milliseconds 700 }   # 前の試験の残りだけを片付ける
$p = Start-Process 'C:\Program Files\Google\Chrome\Application\chrome.exe' $a -PassThru
for ($i = 0; $i -lt 60; $i++) { Start-Sleep -Milliseconds 150; $p.Refresh(); if ($p.HasExited) { "終了コード $($p.ExitCode)"; exit 1 }; if ($p.MainWindowTitle -like '試験場*') { [W]::keybd_event(0xFC,0,0,0); [W]::keybd_event(0xFC,0,2,0); [void][W]::SetForegroundWindow($p.MainWindowHandle); Start-Sleep -Milliseconds 1200; if ([W]::GetForegroundWindow() -ne $p.MainWindowHandle) { "前に出ない: $($p.Id)"; [void]$p.CloseMainWindow(); exit 1 }; $p.Id; exit 0 } }
"窓が出ない: $($p.Id) $($p.MainWindowTitle)"; exit 1
