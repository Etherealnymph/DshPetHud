# Build from the checkout using the WiX 3.14 command line tools.
[CmdletBinding()]
param([string]$WixBin = "$env:WIX\bin", [switch]$SkipIce)
$ErrorActionPreference = "Stop"
Push-Location -LiteralPath (Split-Path $PSScriptRoot)
try {
    if (!(Test-Path -LiteralPath "PetHud.exe")) { throw "Run src\build.bat first." }
    if ((Get-Item PetHud.exe).VersionInfo.FileVersion -ne "1.1.3.0") { throw "Unexpected EXE version." }
    New-Item -ItemType Directory -Path "obj", "bin" -Force | Out-Null
    & (Join-Path $WixBin "candle.exe") -nologo -out obj\Package.wixobj src\Package.wxs
    if ($LASTEXITCODE) { throw "candle failed" }
    $lightArgs = @("-nologo", "-spdb")
    if ($SkipIce) {
        Write-Warning "Skipping MSI ICE validation."
        $lightArgs += "-sval"
    }
    & (Join-Path $WixBin "light.exe") @lightArgs -out bin\DshPetHud-1.1.3.msi obj\Package.wixobj
    if ($LASTEXITCODE) { throw "light failed" }
    # Use an explicit allowlist. Never ship the working copy of config.json or local logs.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archivePath = Join-Path (Get-Location) "bin\DshPetHud-1.1.3.zip"
    $stream = [IO.File]::Open($archivePath, [IO.FileMode]::Create)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in "PetHud.exe", "icon.ico", "bridge/bridge.js") {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive, (Join-Path (Get-Location) $file), "DshPetHud/$file") | Out-Null
            }
            $writer = [IO.StreamWriter]::new($archive.CreateEntry("DshPetHud/config.json").Open())
            try { $writer.Write("{}") } finally { $writer.Dispose() }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    Get-FileHash -LiteralPath "bin\DshPetHud-1.1.3.msi", $archivePath -Algorithm SHA256
}
finally { Pop-Location }
