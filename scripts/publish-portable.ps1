# Publishes TextToSpeech as a portable, self-contained, single-file EXE.
# Output:  publish/TextToSpeech.exe  (no .NET install required on target)

param(
    [ValidateSet('win-x64','win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\publish')
)

$ErrorActionPreference = 'Stop'
$projectRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$outAbs = [System.IO.Path]::GetFullPath($OutputDir)

Push-Location $projectRoot
try {
    Write-Host "Publishing $Runtime portable build..." -ForegroundColor Cyan
    & dotnet publish TextToSpeech.csproj `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -o $outAbs `
        /p:PublishSingleFile=true `
        /p:IncludeNativeLibrariesForSelfExtract=true `
        /p:EnableCompressionInSingleFile=true `
        /p:DebugType=embedded
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

    $exe = Join-Path $outAbs 'TextToSpeech.exe'
    if (Test-Path $exe) {
        $size = [Math]::Round(((Get-Item $exe).Length / 1MB), 1)
        Write-Host ""
        Write-Host "Done." -ForegroundColor Green
        Write-Host "  EXE  : $exe"
        Write-Host "  Size : $size MB"
    }
}
finally { Pop-Location }
