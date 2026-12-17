param([string]$AssetRoot="$PSScriptRoot\..\assets")
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $AssetRoot).Path
if ($root -notmatch '^[A-Za-z]:\\' -or !(Test-Path -LiteralPath "$root\models\speech" -PathType Container)) {
    throw 'Choose a local staged assets folder containing models\speech.'
}
$homeDir=Join-Path $env:LOCALAPPDATA 'CodeAssistant'
[IO.Directory]::CreateDirectory($homeDir) | Out-Null
[IO.File]::WriteAllText((Join-Path $homeDir 'vscode-assets.txt'),$root)
Write-Host "Registered the speech asset directory for this Windows user. Refresh the CodeAssistant sidebar."
