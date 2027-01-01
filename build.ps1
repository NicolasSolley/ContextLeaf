param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $out=Join-Path $PSScriptRoot 'build'
    & dotnet publish src/Notes.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $out
    if ($LASTEXITCODE -ne 0) {throw 'Publish failed'}
    $exe=Join-Path $out 'ContextLeaf.exe'
    if (!$SkipTests) {
        & dotnet run --project tests/StorageTests.csproj -c Release -- $exe
        if ($LASTEXITCODE -ne 0) {throw 'Storage checks failed'}
    }
    $setup=Join-Path $out 'ContextLeafSetup.exe'
    Copy-Item -LiteralPath $exe -Destination $setup
    Get-FileHash -LiteralPath $setup -Algorithm SHA256
} finally {
    Pop-Location
}
