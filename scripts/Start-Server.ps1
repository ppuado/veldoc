param([switch]$Development,[string]$ServerDirectory="$env:LOCALAPPDATA\CodeAssistant\Server",
    [ValidateRange(1024,65535)][int]$Port=7143)
$ErrorActionPreference='Stop'
if(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue){
    Write-Host "Port $Port already in use. Checking the existing site."
    & "$PSScriptRoot/Test-Server.ps1" -Port $Port
    return
}
$oldPort=$env:CODEASSISTANT_PORT
try {
    $env:CODEASSISTANT_PORT="$Port"
    if($Development){
        dotnet run --project "$PSScriptRoot/../Web/Web.csproj" --no-launch-profile --no-restore
        if($LASTEXITCODE){throw 'Web exited with an error.'}
        return
    }
    $exe=(Resolve-Path -LiteralPath "$ServerDirectory/Web.exe").Path
    $process=Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -WindowStyle Hidden -PassThru
    Write-Host "Started Web.exe PID $($process.Id)"
    for($i=0;$i -lt 20;$i++){
        if($process.HasExited){throw 'Web exited. Run Web.exe from its installation folder to see startup errors.'}
        if(Get-NetTCPConnection -LocalPort $Port -State Listen -OwningProcess $process.Id -ErrorAction SilentlyContinue){
            & "$PSScriptRoot/Test-Server.ps1" -Port $Port
            return
        }
        Start-Sleep -Milliseconds 500
    }
    throw 'Listener not ready. Check the printed PID and run Test-Server.ps1 again.'
} finally {$env:CODEASSISTANT_PORT=$oldPort}
