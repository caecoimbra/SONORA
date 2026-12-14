$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$library = Join-Path $PSScriptRoot 'vendor/naudio-1.10.0/lib/net35/NAudio.dll'
New-Item -ItemType Directory -Path test-results -Force | Out-Null
Copy-Item $library test-results/NAudio.dll -Force
$dsp = Join-Path $PSScriptRoot 'src/VoiceProcessor.cs'
$engine = Join-Path $PSScriptRoot 'src/AudioEngine.cs'
$dspTests = Join-Path $PSScriptRoot 'tests/DspTests.cs'
$engineTests = Join-Path $PSScriptRoot 'tests/EngineTests.cs'
& $compiler /nologo /target:exe /optimize+ /codepage:65001 /out:test-results/DspTests.exe $dsp $dspTests
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar testes DSP.' }
& ./test-results/DspTests.exe
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes DSP.' }
& $compiler /nologo /target:exe /optimize+ /codepage:65001 /reference:System.Core.dll "/reference:$library" /out:test-results/EngineTests.exe $dsp $engine $engineTests
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar testes engine.' }
& ./test-results/EngineTests.exe
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes engine.' }
$calibration = Join-Path $PSScriptRoot 'src/BufferCalibration.cs'
$calibrationTests = Join-Path $PSScriptRoot 'tests/CalibrationTests.cs'
& $compiler /nologo /target:exe /optimize+ /codepage:65001 /reference:System.Core.dll "/reference:$library" /out:test-results/CalibrationTests.exe $dsp $engine $calibration $calibrationTests
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar testes de calibração.' }
& ./test-results/CalibrationTests.exe
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes de calibração.' }
