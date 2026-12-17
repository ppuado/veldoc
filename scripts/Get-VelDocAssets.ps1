param(
    [switch]$Include7B,
    [switch]$VerifyOnly,
    [switch]$DownloadOnly,
    [switch]$WindowsProxy,
    [switch]$TestConnection,
    [string]$Destination=(Join-Path $env:USERPROFILE 'Downloads\VelDoc_assets')
)
$ErrorActionPreference='Stop'
$AssetRoot=Join-Path $Destination 'assets'
$Model=@('WhisperSmallEn','QwenCoder1_5B')
if($Include7B){$Model+='QwenCoder7B'}
$All=$DryRun=$Force=$false
if($VerifyOnly -and $DownloadOnly){throw 'Choose verification or a fresh network download.'}
$Force=$DownloadOnly
. "$PSScriptRoot/Assets.ps1"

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
    [IO.File]::WriteAllText((Join-Path $folder 'models.json'),$manifestText)
    Invoke-Assets Download
}
Invoke-Assets Test
Write-Host "Verified transfer folder: $Destination"
