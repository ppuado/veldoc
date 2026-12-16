# Run only the published local app against a new fictional Windows folder.
param([ValidateSet('Phi4Mini','QwenCoder7B')][string[]]$Model=@('Phi4Mini','QwenCoder7B'),
      [ValidateRange(8,512)][int]$MaxTokens=48)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Net.Http
$web=(Resolve-Path "$PSScriptRoot/../Web").Path
$dir=(New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('CodeAssistant-bench-'+[guid]::NewGuid()))).FullName
$root=(New-Item -ItemType Directory "$dir/Inventory").FullName
[IO.File]::WriteAllText("$root/Report.sql","SELECT 'Amber spool' AS Item, 8 AS Quantity;")
$id=[guid]::NewGuid().ToString('N')
$config=@{Owner=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Repositories=@(@{
    Id=$id;Root=$root;Name='Inventory'
})}
[IO.File]::WriteAllText("$dir/settings.json",($config|ConvertTo-Json -Depth 4))
if (Get-NetTCPConnection -State Listen -LocalPort 7164 -ErrorAction SilentlyContinue) {throw 'Test port is in use'}
$oldFile=$env:CodeAssistant__SettingsFile
$oldPort=$env:CODEASSISTANT_PORT
$handler=[Net.Http.HttpClientHandler]::new()
$handler.UseDefaultCredentials=$true
$handler.UseProxy=$false
$handler.AllowAutoRedirect=$false
$http=[Net.Http.HttpClient]::new($handler)
$http.BaseAddress=[uri]'https://localhost:7164/api/v1/'
$http.Timeout=[TimeSpan]::FromMinutes(12)
function Send-ModelRequest($route,$data) {
    $msg=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Post,$route)
    $msg.Content=[Net.Http.StringContent]::new(($data|ConvertTo-Json -Depth 8 -Compress),[Text.Encoding]::UTF8,'application/json')
    try {
        $res=$http.SendAsync($msg,[Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        $res.EnsureSuccessStatusCode()
    } finally { $msg.Dispose() }
}
try {
    $env:CODEASSISTANT_PORT='7164'
    $env:CodeAssistant__SettingsFile="$dir/settings.json"
    $proc=Start-Process "$web/bin/Release/net10.0/Web.exe" -WorkingDirectory $web -PassThru -WindowStyle Hidden
    Start-Sleep -Seconds 3
    if ($proc.HasExited -or !(Get-NetTCPConnection -State Listen -LocalPort 7164 -OwningProcess $proc.Id)) {throw 'Benchmark host unavailable'}
    $csrf=($http.GetStringAsync('workspaces').GetAwaiter().GetResult()|ConvertFrom-Json).csrf
    $http.DefaultRequestHeaders.Add('X-CSRF',$csrf)
    foreach ($name in $Model) {
        $choice=@{language=$name;provider='cpu';generation=@{maxTokens=$MaxTokens;context=4096}}
        $timer=[Diagnostics.Stopwatch]::StartNew()
        $load=Send-ModelRequest 'models/load' $choice
        $load.Dispose()
        $loadMs=$timer.ElapsedMilliseconds
        $proc.Refresh()
        $cpu=$proc.TotalProcessorTime
        $peak=$proc.WorkingSet64
        $first=$null
        $final=$null
        $timer.Restart()
        $response=Send-ModelRequest "repos/$id/chat/stream" @{
            text='What quantity does the report return? Give the number and cite the file and line.'
            files=@();history=@();context=@{instructions='';selection=$choice}
        }
        $reader=[IO.StreamReader]::new($response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
        try {
            while ($null -ne ($line=$reader.ReadLine())) {
                $frame=$line|ConvertFrom-Json
                if ($frame.error) {throw "Stream failed $($frame.error)"}
                if ($frame.partial -and $null -eq $first) {$first=$timer.ElapsedMilliseconds}
                if ($frame.result) {$final=$frame.result}
                $proc.Refresh()
                $peak=[Math]::Max($peak,$proc.WorkingSet64)
            }
        } finally { $reader.Dispose();$response.Dispose() }
        $timer.Stop()
        if (!$final.usage -or $null -eq $first) {throw 'No live model response'}
        [pscustomobject]@{
            Model=$name; LoadMs=$loadMs; FirstTextMs=$first; TotalMs=$timer.ElapsedMilliseconds
            OutputTokens=$final.usage.output
            TokensPerSecond=[math]::Round($final.usage.output/$timer.Elapsed.TotalSeconds,2)
            PeakSampleMiB=[math]::Round($peak/1MB)
            CpuSeconds=[math]::Round(($proc.TotalProcessorTime-$cpu).TotalSeconds,2)
            CorrectQuantity=$final.answer -match '\b8\b'
            CitedFile=$final.answer -match 'Report\.sql'
            RetrievedSource=$final.sources -contains 'Report.sql'
        }
        (Send-ModelRequest 'models/unload' @{}).Dispose()
    }
} finally {
    $http.Dispose()
    $env:CodeAssistant__SettingsFile=$oldFile
    $env:CODEASSISTANT_PORT=$oldPort
    if ($proc -and !$proc.HasExited) {Stop-Process -InputObject $proc}
}
