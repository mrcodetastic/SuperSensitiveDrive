param(
    [switch]$RunTests
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$binDir = Join-Path $root "bin"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null

$sources = @(
    (Join-Path $root "src\Models.cs"),
    (Join-Path $root "src\FileGenerator.cs"),
    (Join-Path $root "src\ContentGenerator.cs"),
    (Join-Path $root "src\WinFspNative.cs"),
    (Join-Path $root "src\VirtualDriveHost.cs"),
    (Join-Path $root "src\MainForm.cs"),
    (Join-Path $root "src\Program.cs")
)

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$hasDotnetSdk = $false
if ($dotnet) {
    $sdks = & dotnet --list-sdks 2>$null
    if ($sdks -and $sdks.Count -gt 0) {
        $hasDotnetSdk = $true
    }
}

if ($hasDotnetSdk) {
    Write-Host "Building SSD with .NET SDK..."
    & dotnet build (Join-Path $root "SSD.csproj") -c Release -o $binDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "Build succeeded: $binDir\SSD.exe"
}
elseif (Test-Path $csc) {
    Write-Host "Building SSD.exe (x64) with built-in .NET Framework C# compiler..."
    $outExe = Join-Path $binDir "SSD.exe"
    $iconPath = Join-Path $root "assets\ssd.ico"
    $cscArgs = @(
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/optimize+",
        "/r:System.dll",
        "/r:System.Drawing.dll",
        "/r:System.Windows.Forms.dll",
        "/out:$outExe"
    )
    if (Test-Path $iconPath) {
        $cscArgs += "/win32icon:$iconPath"
    }
    $cscArgs += $sources
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "Build succeeded: $outExe"
}
else {
    throw "No C# compiler found. Install .NET 8 SDK or run on Windows with .NET Framework 4.x."
}

if ($RunTests) {
    if (-not (Test-Path $csc)) {
        throw "Test runner requires built-in csc.exe at $csc"
    }
    $testExe = Join-Path $binDir "SSD.Tests.exe"
    $testSources = @(
        (Join-Path $root "src\Models.cs"),
        (Join-Path $root "src\FileGenerator.cs"),
        (Join-Path $root "src\ContentGenerator.cs"),
        (Join-Path $root "src\WinFspNative.cs"),
        (Join-Path $root "src\VirtualDriveHost.cs"),
        (Join-Path $root "tests\RunTests.cs")
    )
    Write-Host "Building and running test suite..."
    & $csc /nologo /target:exe /platform:x64 /optimize+ `
        /r:System.dll `
        /out:$testExe @testSources
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & $testExe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
