param(
    [switch]$Include7B,
    [switch]$VerifyOnly,
    [switch]$VerifyWhisperOnly,
    [switch]$DownloadOnly,
    [switch]$WindowsProxy,
    [switch]$TestConnection,
    [string]$Destination=(Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference='Stop'
$Destination=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$AssetRoot=Join-Path $Destination 'assets'
$Model=@('WhisperSmallEn','QwenCoder1_5B')
if($Include7B){$Model+='QwenCoder7B'}
if($VerifyWhisperOnly){
    if($Include7B){throw 'Choose Whisper-only verification or the full bundle with 7B.'}
    $VerifyOnly=$true
}
$All=$DryRun=$Force=$false
if($VerifyOnly -and $DownloadOnly){throw 'Choose verification or a fresh network download.'}
$Force=$DownloadOnly
. "$PSScriptRoot/Assets.ps1"
if($VerifyWhisperOnly){$items=@($items | Where-Object id -eq 'WhisperSmallEn')}

if($TestConnection){
    if($VerifyOnly){throw 'Verification is offline. Run -TestConnection separately.'}
    $failed=0
    foreach($item in $items){
        $urls=if($item.integrity){$item.source}else{$item.files | ForEach-Object {"$($item.source)/$($_.name)"}}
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
