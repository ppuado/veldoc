param([switch]$All,[string[]]$Model,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,
    [switch]$Force,[Alias('WhatIf')][switch]$DryRun,[uri]$ProxyUri)
if (!$Model -and !$All) { throw 'Choose -Model or -All.' }
& "$PSScriptRoot/Download-Assets.ps1" @PSBoundParameters
