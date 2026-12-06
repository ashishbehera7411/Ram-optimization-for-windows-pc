$ErrorActionPreference = "Stop"

$projectDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceFile = Join-Path $projectDirectory "Program.cs"
$iconFile = Join-Path $projectDirectory "AutoRamOptimizer.ico"
$outputFile = Join-Path $projectDirectory "AutoRamOptimizer.exe"
$compilerCandidates = @(
    (Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    (Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe")
)
$compiler = $compilerCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $compiler) {
    throw "The .NET Framework C# compiler was not found. Install the .NET Framework 4.x developer tools, then run Build.ps1 again."
}
if (-not (Test-Path $iconFile)) {
    throw "The app icon is missing: $iconFile"
}

$formsAssembly = Join-Path (Split-Path $compiler -Parent) "System.Windows.Forms.dll"
$drawingAssembly = Join-Path (Split-Path $compiler -Parent) "System.Drawing.dll"
& $compiler /nologo /target:winexe "/out:$outputFile" "/win32icon:$iconFile" "/reference:$formsAssembly" "/reference:$drawingAssembly" $sourceFile
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

Write-Output "Built $outputFile"
