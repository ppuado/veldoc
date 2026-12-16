# Shared by the four entry points. PowerShell 5.1+, curl.exe and tar.exe.
$ErrorActionPreference = 'Stop'
$catalog = Get-Content -LiteralPath "$PSScriptRoot/../assets/manifests/models.json" -Raw | ConvertFrom-Json
$profileAssets = Join-Path $env:LOCALAPPDATA 'CodeAssistant/assets'
$legacy = !$AssetRoot
if (!$AssetRoot) { $AssetRoot = "$PSScriptRoot/../assets" }
$AssetRoot = [IO.Path]::GetFullPath($AssetRoot)
if ($All -and $Model) { throw 'Choose -Model or -All.' }
if (!$All -and !$Model) { $Model = @('WhisperBaseEn','Phi4Mini') }
if ($All) { $Model = $catalog.id }
foreach ($id in $Model) { if ($id -notin $catalog.id) { throw "Unknown asset $id" } }
$selected = $catalog | Where-Object { $_.id -in $Model }
$deps = @($selected | ForEach-Object { $_.dependencies })
$items = $catalog | Where-Object { $_.id -in $Model -or $_.id -in $deps }

function Resolve-AssetPath($item,$file) {
    $path = Join-Path $AssetRoot "$($item.directory)/$($file.name)"
    if ($legacy -and $item.legacy -and !(Test-Path -LiteralPath (Join-Path $AssetRoot $item.directory))) {
        $previous = Join-Path $profileAssets "$($item.legacy)/$($file.name)"
        if (Test-Path -LiteralPath $previous -PathType Leaf) { return $previous }
    }
    return $path
}
function Test-AssetFile($path,$file) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    if ((Get-Item -LiteralPath $path).Length -ne $file.size) { return $false }
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -eq $file.sha256
}
function Receive-Asset($url,$path) {
    Write-Host "Downloading $url"
    curl.exe --fail --location --progress-bar --proto '=https' --proto-redir '=https' --retry 4 --connect-timeout 30 --continue-at - --output $path $url
    if ($LASTEXITCODE -in 33,36) {
        curl.exe --fail --location --progress-bar --proto '=https' --proto-redir '=https' --retry 4 --output $path $url
    }
    if ($LASTEXITCODE) { throw "Download incomplete. Rerun to resume $path" }
}
function Test-Package($path,$item) {
    if (!(Test-Path -LiteralPath $path)) { return $false }
    $hash = [Security.Cryptography.SHA512]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { return [Convert]::ToBase64String($hash.ComputeHash($stream)) -ceq $item.integrity }
    finally { $stream.Dispose(); $hash.Dispose() }
}
function Confirm-Assets {
    $bad = 0
    foreach ($item in $items) {
        foreach ($file in $item.files) {
            $path = Resolve-AssetPath $item $file
            if (!(Test-AssetFile $path $file)) {
                Write-Warning "Missing, incomplete or incorrect SHA256: $path"
                $bad++
            }
        }
    }
    if ($bad) { throw "$bad required files failed verification." }
    Write-Host "Verified size and SHA256 for $($items.id -join ', ')"
}
