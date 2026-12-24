# 合意の決まりごとの試験(画面を使わない)。build.ps1 と同じ設定で、入口だけ差し替えて動かす
$ErrorActionPreference='Stop'; $root=Split-Path $PSScriptRoot; $s=(Get-Content "$root\build.ps1" -Raw -Encoding UTF8) -split "`n"
$exe="$env:TEMP\kestrel-deal.exe"; $t=($s|?{$_ -notmatch '^& |^\$rc'}) -join "`n"; $t=$t.Replace('param([string]$Out="$PSScriptRoot\kestrel.exe")','$Out=$exe').Replace('$here=$PSScriptRoot','$here=$root').Replace('/target:winexe','/target:exe')
Invoke-Expression $t; $a+=@("$root\test\deal.cs",'/main:Kestrel.DealTest'); & "$fw\csc.exe" $a; if($LASTEXITCODE){exit 1}; & $exe; $c=$LASTEXITCODE; Remove-Item $exe,$txt; exit $c
