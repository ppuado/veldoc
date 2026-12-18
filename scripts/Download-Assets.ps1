param([switch]$All,[ValidateNotNullOrEmpty()][string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,
    [switch]$Force,[Alias('WhatIf')][switch]$DryRun,[uri]$ProxyUri)
. "$PSScriptRoot/Assets.ps1"
Invoke-Assets Download
