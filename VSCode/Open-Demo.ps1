# Start the fictional server if needed. Only the dedicated VS Code profile uses port 7165.
param([switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$cli=(Get-Command code.cmd -ErrorAction Stop).Source
$base=Join-Path $env:LOCALAPPDATA 'CodeAssistant\HarnessDemo'
if(!(Get-NetTCPConnection -State Listen -LocalPort 7165 -ErrorAction SilentlyContinue)){
    & "$PSScriptRoot/../scripts/Start-Demo.ps1"
}
$marker=Get-Content -LiteralPath "$base/instance.json" -Raw | ConvertFrom-Json
$running=Get-Process -Id $marker.Process
if($running.StartTime.ToFileTimeUtc().ToString() -ne $marker.Start -or
    !(Get-NetTCPConnection -LocalPort 7165 -State Listen -OwningProcess $running.Id -ErrorAction SilentlyContinue)){
    throw 'Port 7165 is in use by another application.'
}
$catalogue=Invoke-RestMethod -Uri 'https://localhost:7165/api/v1/workspaces' -UseDefaultCredentials -NoProxy
if($catalogue.canRegister -ne $true -or $catalogue.overview -ne $true){
    throw 'The running demo needs an update. Run .\scripts\Start-Demo.ps1 -Stop in its original folder, then rerun this launcher from the updated release.'
}
$orders=(Resolve-Path -LiteralPath "$base/Apps/Orders").Path
$version=(Get-Content "$PSScriptRoot/package.json" -Raw | ConvertFrom-Json).version
$package=(Resolve-Path -LiteralPath "$PSScriptRoot/bin/CodeAssistant-$version.vsix").Path
$data=Join-Path $base 'VSCode/data'
$extensions=Join-Path $base 'VSCode/extensions'
[IO.Directory]::CreateDirectory("$data/User") | Out-Null
$file=Join-Path $data 'User/settings.json'
if(!(Test-Path -LiteralPath $file)) {
    @{'codeassistant.port'=7165;'codeassistant.autoStart'=$false;'telemetry.telemetryLevel'='off'
      'extensions.autoCheckUpdates'=$false;'extensions.autoUpdate'=$false;'update.mode'='none'
      'workbench.startupEditor'='none'} | ConvertTo-Json | Out-File -LiteralPath $file -Encoding utf8 -NoClobber
}
$profileArgs=@('--user-data-dir',$data,'--extensions-dir',$extensions)
& $cli @profileArgs --install-extension $package --force
if($LASTEXITCODE){throw 'Demo VSIX installation failed.'}
Write-Host 'Open CodeAssistant in the secondary sidebar. Use File > Open Folder and Register this folder to work on another checkout.'
if(!$PrepareOnly){
    & $cli @profileArgs --new-window $orders
    if($LASTEXITCODE){throw 'VS Code could not open the demo folder.'}
}
