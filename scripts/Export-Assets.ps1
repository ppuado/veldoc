param([Parameter(Mandatory)][string]$Destination,[switch]$All,[string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot)
. "$PSScriptRoot/Assets.ps1"
Confirm-Assets
foreach ($item in $items) {
    foreach ($file in $item.files) {
        $target = Join-Path $Destination "assets/$($item.directory)/$($file.name)"
        if (Test-AssetFile $target $file) { continue }
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath (Resolve-AssetPath $item $file) -Destination "$target.partial"
        if (!(Test-AssetFile "$target.partial" $file)) { throw "Failed export verification: $target" }
        Move-Item -LiteralPath "$target.partial" -Destination $target -Force
    }
}
New-Item -ItemType Directory -Force -Path "$Destination/assets/manifests" | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/../assets/manifests/models.json" -Destination "$Destination/assets/manifests"
