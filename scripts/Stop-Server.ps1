param([string]$ServerDirectory="$env:LOCALAPPDATA\CodeAssistant\Server",
    [ValidateRange(1024,65535)][int]$Port=7143)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath "$ServerDirectory/Web.exe").Path
$listener=Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue | Select-Object -First 1
if(!$listener){Write-Host 'No listener.';return}
$server=Get-Process -Id $listener.OwningProcess
if($server.Path -ne $exe){throw 'Different process owns the port. Use Ctrl+C for a foreground development host.'}
Stop-Process -InputObject $server -Force
if(!$server.WaitForExit(10000)){throw 'Server still running.'}
Write-Host 'Stopped the standalone server.'
