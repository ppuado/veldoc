param([switch]$All,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,[switch]$Force,[Alias('WhatIf')][switch]$DryRun,[uri]$ProxyUri)
. "$PSScriptRoot/Assets.ps1"
$items = $catalog | Where-Object purpose -eq 'runtime'
Invoke-Assets Download
