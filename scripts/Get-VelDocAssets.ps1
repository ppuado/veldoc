param(
    [switch]$Include7B,
    [switch]$VerifyOnly,
    [switch]$DownloadOnly,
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

if(!$VerifyOnly){
    $folder=Join-Path $AssetRoot 'manifests'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    [IO.File]::WriteAllText((Join-Path $folder 'models.json'),$manifestText)
    Invoke-Assets Download
}
Invoke-Assets Test
Write-Host "Verified transfer folder: $Destination"
