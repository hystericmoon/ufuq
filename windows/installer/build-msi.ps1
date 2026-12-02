param(
    [Parameter(Mandatory = $true)][string]$PublishDir,
    [Parameter(Mandatory = $true)][string]$MsiVersion,
    [Parameter(Mandatory = $true)][string]$OutMsi
)

$ErrorActionPreference = "Stop"

$wixBin = $env:WIX
if ($wixBin -and (Test-Path (Join-Path $wixBin "bin\heat.exe"))) {
    $wixBin = Join-Path $wixBin "bin"
} elseif (Test-Path "C:\Program Files (x86)\WiX Toolset v3.14\bin\heat.exe") {
    $wixBin = "C:\Program Files (x86)\WiX Toolset v3.14\bin"
} elseif (Test-Path "C:\Program Files (x86)\WiX Toolset v3.11\bin\heat.exe") {
    $wixBin = "C:\Program Files (x86)\WiX Toolset v3.11\bin"
} else {
    throw "WiX 3 binaries not found."
}

$work = Join-Path $PSScriptRoot "obj"
New-Item -ItemType Directory -Force -Path $work | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutMsi) | Out-Null

$harvestWxs = Join-Path $work "AppFiles.wxs"
$transformXslt = Join-Path $PSScriptRoot "PerUserTransform.xslt"
& (Join-Path $wixBin "heat.exe") dir $PublishDir -cg AppFiles -dr INSTALLFOLDER -sfrag -suid -gg -srd -scom -sreg -platform x64 -var var.PublishDir -t $transformXslt -out $harvestWxs
if ($LASTEXITCODE -ne 0) { throw "heat.exe failed" }

& (Join-Path $wixBin "candle.exe") -arch x64 "-dMsiVersion=$MsiVersion" "-dPublishDir=$PublishDir" -out "$work\" (Join-Path $PSScriptRoot "Ufuq.wxs") $harvestWxs
if ($LASTEXITCODE -ne 0) { throw "candle.exe failed" }

& (Join-Path $wixBin "light.exe") -sice:ICE03 -sice:ICE61 -sice:ICE64 -sice:ICE91 -out $OutMsi (Join-Path $work "Ufuq.wixobj") (Join-Path $work "AppFiles.wixobj")
if ($LASTEXITCODE -ne 0) { throw "light.exe failed" }
