param(
    [ValidateSet('win-x64', 'win-x86', 'linux-x64', 'linux-arm64')]
    [string]$Rid = 'win-x64',

    [string]$Kit = '5.0',

    [switch]$NoInstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'FbExpert.Udr.Html.csproj'

dotnet publish $project -c Release -r $Rid -v minimal
if ($LASTEXITCODE -ne 0) {
    throw "Publication échouée."
}

$extension = if ($Rid -like 'win-*') { 'dll' } else { 'so' }
$publish = Join-Path $PSScriptRoot "bin\Release\net10.0\$Rid\publish"
$module = Join-Path $publish "FbExpertUdrHtml.$extension"

if (-not (Test-Path $module)) {
    throw "Module introuvable : $module"
}

Write-Host "Module : $module"

if ($NoInstall) {
    return
}

$isWindowsHost = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::Windows)

if ($isWindowsHost) {
    $root = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'FbExpert\engines'
}
else {
    $base = if ($env:XDG_DATA_HOME) { $env:XDG_DATA_HOME } else { Join-Path $HOME '.local/share' }
    $root = Join-Path (Join-Path $base 'FbExpert') 'engines'
}

$target = Join-Path (Join-Path (Join-Path $root $Kit) 'plugins') 'udr'
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item $module (Join-Path $target "FbExpertUdrHtml.$extension") -Force

Write-Host "Installé : $target"
Write-Host "Déclarez ensuite HTML_CLEAN avec EXTERNAL NAME 'FbExpertUdrHtml!html_clean' ENGINE udr."
