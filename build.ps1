$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$library = Join-Path $PSScriptRoot 'vendor/naudio-1.10.0/lib/net35/NAudio.dll'
if (!(Test-Path -LiteralPath $library)) { throw 'NAudio ausente. Consulte README.md para restaurar a dependência.' }
New-Item -ItemType Directory -Path dist -Force | Out-Null
$sources = @(Get-ChildItem src -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /main:Sonora.Bootstrap /out:dist/SONORA.exe /win32icon:assets/sonora.ico /win32manifest:src/app.manifest /reference:System.dll /reference:System.Core.dll /reference:Accessibility.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$library" "/resource:$library,Sonora.NAudio.dll" $sources
if ($LASTEXITCODE -ne 0) { throw 'Falha na compilação.' }
Copy-Item README.md dist/LEIA-ME.md -Force
Copy-Item THIRD-PARTY-NOTICES.md dist/THIRD-PARTY-NOTICES.md -Force
Compress-Archive -LiteralPath dist/SONORA.exe,dist/LEIA-ME.md,dist/THIRD-PARTY-NOTICES.md -DestinationPath dist/SONORA-Windows-x64.zip -Force
Write-Host 'Executável gerado em dist/SONORA.exe'
