param([switch]$All,[string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot)
. "$PSScriptRoot/Assets.ps1"
Invoke-Assets Test
