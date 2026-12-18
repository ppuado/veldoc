param([Parameter(Mandatory)][string]$Destination,[switch]$All,[ValidateNotNullOrEmpty()][string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot)
. "$PSScriptRoot/Assets.ps1"
Invoke-Assets Export
New-Item -ItemType Directory -Force -Path "$Destination/assets/manifests" | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/../assets/manifests/models.json" -Destination "$Destination/assets/manifests"
