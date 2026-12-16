param([switch]$All,[string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,
    [switch]$Force,[Alias('WhatIf')][switch]$DryRun)
. "$PSScriptRoot/Assets.ps1"
Invoke-Assets Download
