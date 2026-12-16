param([switch]$SpeechOnly,[switch]$VerifyOnly,[string]$AssetRoot=$env:CodeAssistant__AssetRoot)
$ErrorActionPreference = 'Stop'
$models = @('WhisperBaseEn')
if (!$SpeechOnly) { $models += 'Phi4Mini' }
if ($VerifyOnly) { & "$PSScriptRoot/scripts/Test-Assets.ps1" -Model $models -AssetRoot $AssetRoot }
else { & "$PSScriptRoot/scripts/Download-Models.ps1" -Model $models -AssetRoot $AssetRoot }
