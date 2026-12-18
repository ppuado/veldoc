# Personal loopback profile. Seed only fictional folders. Further grants require explicit registration.
param([switch]$Stop)
$ErrorActionPreference='Stop'
$port=7165
$base=Join-Path $env:LOCALAPPDATA 'CodeAssistant\HarnessDemo'
$settings=Join-Path $base 'settings.json'
$server=Join-Path $PSScriptRoot '../Server'
$exe=Join-Path $server 'Web.exe'
if(Test-Path "$PSScriptRoot/../Web/Web.csproj"){
    $server=Join-Path $PSScriptRoot '../Web'
    $exe=Join-Path $server 'bin/Release/net10.0/Web.exe'
}
$exe=(Resolve-Path -LiteralPath $exe).Path
$listeners=Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
if($Stop){
    $marker=Get-Content -LiteralPath "$base/instance.json" -Raw | ConvertFrom-Json
    $running=Get-Process -Id $marker.Process
    if($running.Path -ne $exe -or $running.StartTime.ToFileTimeUtc().ToString() -ne $marker.Start -or
        $running.Id -notin $listeners.OwningProcess){throw 'Demo process could not be verified.'}
    Stop-Process -InputObject $running
    return
}
if($listeners){throw "Port $port is already in use. Check the existing demo."}
if(!(Test-Path -LiteralPath $settings)){
    $target=(New-Item -ItemType Directory "$base/Apps/Orders" -Force).FullName
    $reference=(New-Item -ItemType Directory "$base/Shared/Shipping" -Force).FullName
    New-Item -ItemType Directory "$target/docs" -Force | Out-Null
    function Write-DemoFile($path,$text){
        $stream=[IO.File]::Open($path,'CreateNew','Write')
        try { $stream.Write([Text.Encoding]::UTF8.GetBytes($text)) } finally {$stream.Dispose()}
    }
    Write-DemoFile "$target/Orders.cs" 'class Orders { public void Approve() { Shipping.QueueParcel(); } }'
    Write-DemoFile "$reference/Shipping.cs" 'class Shipping { public static void QueueParcel() { Run("dbo.ReserveStock"); } }'
    Write-DemoFile "$reference/ReserveStock.sql" "CREATE PROCEDURE dbo.ReserveStock AS SELECT 'Amber spool' AS Item, 8 AS Quantity;"
    $config=@{Owner=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Repositories=@(
        @{Id=[guid]::NewGuid().ToString('N');Name='Orders';Root=$target;CreateDocs=$true;UpdateDocs=$true},
        @{Id=[guid]::NewGuid().ToString('N');Name='Shipping';Root=$reference}
    )}
    Write-DemoFile $settings ($config|ConvertTo-Json -Depth 4)
}
$envBefore=$env:CODEASSISTANT_PORT
try {
    $env:CODEASSISTANT_PORT="$port"
    $demo=Start-Process -FilePath $exe -WorkingDirectory $server -WindowStyle Hidden -PassThru -ArgumentList @(
        "--CodeAssistant:Origin=https://localhost:$port",'--AllowedHosts=localhost',
        "--CodeAssistant:SettingsFile=`"$settings`"",'--CodeAssistant:AllowRootRegistration=true',
        '--CodeAssistant:AllowBrowserInference=true')
} finally {$env:CODEASSISTANT_PORT=$envBefore}
for($i=0;$i -lt 30;$i++){
    if($demo.HasExited){throw 'Demo failed. Check the .NET 10 runtime and localhost HTTPS certificate.'}
    if(Get-NetTCPConnection -LocalPort $port -State Listen -OwningProcess $demo.Id -ErrorAction SilentlyContinue){
        @{Process=$demo.Id;Start=$demo.StartTime.ToFileTimeUtc().ToString()} | ConvertTo-Json | Set-Content "$base/instance.json"
        Write-Host "Open https://localhost:$port/ and select Orders. In Investigation scope tick Shipping. Send /trace Approve"
        return
    }
    Start-Sleep -Milliseconds 400
}
throw "Demo PID $($demo.Id) did not bind port $port in time."
