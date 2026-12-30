# Compiles and runs the tests, after build.ps1. The ones with windows run on a hidden desktop, so
# nothing appears on the screen; the AI services are a fake server on this computer, so nothing is sent.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\dist\tests"
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Copy-Item "$root\dist\Highlate" $out -Recurse -Force
& $csc /nologo /codepage:65001 "/out:$out\HiddenDesktop.exe" "$PSScriptRoot\HiddenDesktop.cs"
foreach ($t in 'AiTests', 'WindowTests', 'AppTests') {
    & $csc "@$root\installer\references.rsp" "/win32manifest:$root\app.manifest" "/main:Highlate.$t" "/out:$out\$t.exe" "$root\src\*.cs" "$PSScriptRoot\$t.cs" "$PSScriptRoot\FakeServer.cs"
    if ($LASTEXITCODE -ne 0) { throw "$t does not compile" }
}
$bad = 0
& "$out\AiTests.exe"; $bad += $LASTEXITCODE
& "$out\HiddenDesktop.exe" highlate-window-tests 55 "$out\WindowTests.exe" $out; $bad += $LASTEXITCODE
& "$out\HiddenDesktop.exe" highlate-app-tests 55 "$out\AppTests.exe" $out; $bad += $LASTEXITCODE
Get-Content "$out\windows.txt", "$out\app.txt" -Encoding UTF8
if ($bad) { throw 'something failed' }
