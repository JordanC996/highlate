# Builds the program in dist\Highlate and the file to download, dist\Highlate-setup.exe.
# Needs only Windows: the C# compiler is the one of .NET Framework 4.x, and Inno Setup is fetched the
# first time into .tools, as a package with a fixed version and fingerprint.
$ErrorActionPreference = 'Stop'
$source = Get-Content "$PSScriptRoot\src\Program.cs" -Raw -Encoding UTF8
$name = [regex]::Match($source, 'const string Name = "([^"]+)"').Groups[1].Value
$version = [regex]::Match($source, 'const string Version = "([^"]+)"').Groups[1].Value
$ready = "$PSScriptRoot\dist\$name"

if (Test-Path "$PSScriptRoot\dist") { Remove-Item "$PSScriptRoot\dist" -Recurse -Force }
New-Item -ItemType Directory -Force "$ready\models", "$ready\font" | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc "@$PSScriptRoot\installer\references.rsp" /target:winexe "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\installer\icon.ico" `
    "/out:$ready\$name.exe" "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "compilation failed ($LASTEXITCODE)" }
Copy-Item "$PSScriptRoot\engine\bergamot.dll", "$PSScriptRoot\excluded.txt", "$PSScriptRoot\THIRD-PARTY-NOTICES.txt" $ready
Copy-Item "$PSScriptRoot\models\enit" "$ready\models" -Recurse
Copy-Item "$PSScriptRoot\font\*" "$ready\font"
Copy-Item "$PSScriptRoot\licenses" $ready -Recurse

$inno = "$PSScriptRoot\.tools\inno-7.1.1"
if (-not (Test-Path "$inno\tools\ISCC.exe")) {
    New-Item -ItemType Directory -Force $inno | Out-Null
    $package = "$inno\package.zip"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest 'https://www.nuget.org/api/v2/package/Tools.InnoSetup/7.1.1' -OutFile $package -UseBasicParsing
    if ((Get-FileHash $package -Algorithm SHA256).Hash -ne '116CC1548C861F2F9BB9AEF9B3017ED834E49804B6435853A8B6BA2E8F76BA67') { throw 'Inno Setup: not the expected file' }
    Expand-Archive $package $inno -Force
    Remove-Item $package
}
& "$inno\tools\ISCC.exe" /Qp "/DProgramName=$name" "/DProgramVersion=$version" "$PSScriptRoot\installer\highlate.iss"
if ($LASTEXITCODE -ne 0) { throw "installer failed ($LASTEXITCODE)" }
Get-Item "$PSScriptRoot\dist\$name-setup.exe" | ForEach-Object { "$($_.FullName)  $([math]::Round($_.Length / 1MB, 1)) MB" }
