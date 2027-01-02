$ErrorActionPreference = 'Stop'
$projectDir = $PSScriptRoot
$projectFile = Join-Path $projectDir 'VoiceLauncherHybridPrototype.csproj'
$executable = Join-Path $projectDir 'bin\Debug\net11.0-windows10.0.19041.0\win-x64\VoiceLauncherHybridPrototype.exe'

Get-Process -Name 'VoiceLauncherHybridPrototype' -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.MainWindowHandle -ne 0) {
        [void]$_.CloseMainWindow()
        if (-not $_.WaitForExit(8000)) {
            Stop-Process -Id $_.Id -Force
        }
    } else {
        Stop-Process -Id $_.Id -Force
    }
}

if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet build $projectFile --configuration Debug --framework net11.0-windows10.0.19041.0
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not (Test-Path $executable)) { throw "Build succeeded but executable was not found: $executable" }
Start-Process -FilePath $executable

