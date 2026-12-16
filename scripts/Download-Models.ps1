param([Parameter(Mandatory)][string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,[switch]$Force)
& "$PSScriptRoot/Download-Assets.ps1" -Model $Model -AssetRoot $AssetRoot -Force:$Force
