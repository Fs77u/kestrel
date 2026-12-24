cd "$(dirname "$0")/.."
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 | iconv -f CP932 -t UTF-8
/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe -nologo -codepage:65001 -target:winexe -out:test\\arena.exe test\\arena.cs | iconv -f CP932 -t UTF-8
