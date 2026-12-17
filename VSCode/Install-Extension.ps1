param([string]$Package,[switch]$RegisterSpeech)
$ErrorActionPreference='Stop'
$meta=Get-Content "$PSScriptRoot/package.json" -Raw | ConvertFrom-Json
if(!$Package){
    & "$PSScriptRoot/Build.ps1"
    $Package="$PSScriptRoot/bin/CodeAssistant-$($meta.version).vsix"
}
$vsix=(Resolve-Path -LiteralPath $Package).Path
$cli=(Get-Command code.cmd -ErrorAction Stop).Source
& $cli --install-extension $vsix --force
if($LASTEXITCODE){throw 'VSIX installation failed.'}
$expected="$($meta.publisher).$($meta.name)@$($meta.version)"
if($expected -notin @(& $cli --list-extensions --show-versions)){throw "Expected $expected in the default profile."}
if($RegisterSpeech){& "$PSScriptRoot/Register-Speech.ps1"}
Write-Host "Installed $expected. Reload existing VS Code windows."
