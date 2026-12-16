param([switch]$All,[string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,[switch]$Force)
. "$PSScriptRoot/Assets.ps1"
$cache = Join-Path $AssetRoot 'downloads'
New-Item -ItemType Directory -Force -Path $cache | Out-Null
foreach ($item in $items) {
    $dir = Join-Path $AssetRoot $item.directory
    if (!$Force -and !($item.files | Where-Object { !(Test-AssetFile (Resolve-AssetPath $item $_) $_) })) {
        Write-Host "Verified existing $($item.id)"
        continue
    }
    if ($item.integrity) {
        $archive = Join-Path $cache "$($item.id)-$($item.revision).tgz"
        if ($Force -and (Test-Package $archive $item)) { Remove-Item -LiteralPath $archive }
        if (!(Test-Package $archive $item)) {
            Receive-Asset $item.source $archive
            if (!(Test-Package $archive $item)) { throw "Bad package digest. Inspect $archive" }
        }
    }
    foreach ($file in $item.files) {
        $target = Join-Path $dir $file.name
        if (!$Force -and (Test-AssetFile $target $file)) { continue }
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        $part = "$target.partial"
        # A partially provisioned group can still have valid large weights in the old profile.
        $previous = if ($legacy -and $item.legacy) { Join-Path $profileAssets "$($item.legacy)/$($file.name)" }
        if (!$Force -and $previous -and (Test-AssetFile $previous $file)) {
            Copy-Item -LiteralPath $previous -Destination $part -Force
        } elseif ($item.integrity) {
            tar.exe -xzf $archive -C $cache "package/dist/$($file.name)"
            if ($LASTEXITCODE) { throw "Cannot extract $($file.name)" }
            Move-Item -LiteralPath "$cache/package/dist/$($file.name)" -Destination $part -Force
        } elseif (!(Test-AssetFile $part $file)) {
            if ((Test-Path -LiteralPath $part) -and (Get-Item -LiteralPath $part).Length -ge $file.size) {
                Remove-Item -LiteralPath $part
            }
            Receive-Asset "$($item.source)/$($file.name)" $part
        }
        if (!(Test-AssetFile $part $file)) { throw "Incomplete or corrupt file: $part" }
        if (Test-Path -LiteralPath $target) { [IO.File]::Replace($part,$target,"$target.previous") }
        else { Move-Item -LiteralPath $part -Destination $target }
    }
}
