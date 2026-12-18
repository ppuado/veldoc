param([switch]$SpeechOnly,[switch]$VerifyOnly,[string]$AssetRoot=$env:CodeAssistant__AssetRoot,
    [string[]]$Model,[uri]$ProxyUri,[switch]$DryRun)
$ErrorActionPreference = 'Stop'
$models = @('WhisperBaseEn')
if (!$SpeechOnly) { $models += 'Phi4Mini' }
if($PSBoundParameters.ContainsKey('Model')){
    if($SpeechOnly -or !$Model){throw 'Choose a non-empty -Model list or -SpeechOnly.'}
    $models=$Model
}
if($DryRun -and $VerifyOnly){throw 'Choose -DryRun or -VerifyOnly.'}
if ($VerifyOnly) { & "$PSScriptRoot/scripts/Test-Assets.ps1" -Model $models -AssetRoot $AssetRoot }
else { & "$PSScriptRoot/scripts/Download-Models.ps1" -Model $models -AssetRoot $AssetRoot -ProxyUri $ProxyUri -DryRun:$DryRun }
