param(
    [string[]]$Model,
    [switch]$ListModels,
    [Alias('WhatIf')][switch]$DryRun,
    [switch]$Include7B,
    [switch]$VerifyOnly,
    [switch]$VerifyWhisperOnly,
    [switch]$DownloadOnly,
    # Old command lines still bind. Windows now chooses the route without a switch.
    [Parameter(DontShow)][Alias('WebProxy')][switch]$WindowsProxy,
    [uri]$ProxyUri,
    [switch]$TestConnection,
    [string]$Destination=(Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference='Stop'
$Destination=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$AssetRoot=Join-Path $Destination 'assets'
if($PSBoundParameters.ContainsKey('Model')){
    if(!$Model -or $Include7B -or $VerifyWhisperOnly){throw 'Choose a non-empty -Model list or the starter bundle options.'}
} else {
    $Model=@('WhisperSmallEn','QwenCoder1_5B')
}
if($Include7B){$Model+='QwenCoder7B'}
if($VerifyWhisperOnly){
    if($Include7B){throw 'Choose Whisper-only verification or the full bundle with 7B.'}
    $VerifyOnly=$true
}
$All=$false
if($DryRun -and ($TestConnection -or $VerifyOnly)){throw 'Use -DryRun, -TestConnection or -VerifyOnly separately.'}
if($VerifyOnly -and $DownloadOnly){throw 'Choose verification or a fresh network download.'}
$Force=$DownloadOnly
. "$PSScriptRoot/Assets.ps1"
if($ListModels){
    $catalog | Where-Object purpose -ne runtime | Select-Object id,name,purpose,
        @{Name='GB';Expression={[math]::Round(($_.estimatedBytes ?? ($_.files | Measure-Object size -Sum).Sum)/1e9,2)}}
    return
}
if($VerifyWhisperOnly){$items=@($items | Where-Object id -eq 'WhisperSmallEn')}
if($DryRun){Invoke-Assets Download;return}

if($TestConnection){
    if($VerifyOnly){throw 'Verification is offline. Run -TestConnection separately.'}
    $failed=0
    foreach($item in $items){
        $urls=if($item.integrity){$item.source}else{$item.files | ForEach-Object {"$($item.source)/$($_.name)"}}
        if($item.requiredFiles){
            $urls=@(Get-ModelTreeUrl $item)+@($item.requiredFiles | ForEach-Object {"$($item.source)/$_"})
        }
        foreach($url in $urls){
            Write-Host $url
            try { Request-WindowsAsset $url $null 0 }
            catch { $failed++; Write-Warning $_.Exception.Message }
        }
    }
    if($failed){throw "$failed connection checks failed. See the last host for each failure."}
    return
}
if(!$VerifyOnly){
    $folder=Join-Path $AssetRoot 'manifests'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $manifestPath=Join-Path $folder 'models.json'
    if(!(Test-Path -LiteralPath $manifestPath)){
        [IO.File]::WriteAllText($manifestPath,$manifestText)
    } elseif([IO.File]::ReadAllText($manifestPath).Replace("`r","").Trim() -cne $manifestText.Replace("`r","").Trim()){
        throw 'Different manifest at destination. Use the downloader from that project revision.'
    }
    Invoke-Assets Download
}
Invoke-Assets Test
if($VerifyWhisperOnly){Write-Host 'Verified Whisper Small.en model files only. Runtimes and chat models were not checked.'}
else {Write-Host "Verified assets: $AssetRoot"}
