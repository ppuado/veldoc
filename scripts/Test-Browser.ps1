param([switch]$Dictation,[switch]$FileActions,[switch]$Harness,[switch]$Overview)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory (Join-Path $env:TEMP ('CodeAssistant-browser-'+[guid]::NewGuid()))).FullName
$web=(Resolve-Path "$PSScriptRoot/../Web").Path
$root=(New-Item -ItemType Directory "$dir/Inventory").FullName
New-Item -ItemType Directory "$root/docs" | Out-Null
[IO.File]::WriteAllText("$root/docs/Notes.md",'# Independent')
[IO.File]::WriteAllText("$root/First.sql",'SELECT 10 AS Stock')
$record=@{Owner=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Repositories=@(@{
    Id=[guid]::NewGuid().ToString('N');Root=$root;Name='Inventory';CreateDocs=$true;UpdateDocs=$true
})}
if($Harness) {
    $reference=(New-Item -ItemType Directory "$dir/Dispatch").FullName
    [IO.File]::WriteAllText("$reference/Second.sql",'SELECT 27 AS Reserved')
    $record.Repositories+=@{Id=[guid]::NewGuid().ToString('N');Root=$reference;Name='Dispatch'}
}
[IO.File]::WriteAllText("$dir/settings.json",($record|ConvertTo-Json -Depth 4))
if(Get-NetTCPConnection -LocalPort 7151 -State Listen -ErrorAction SilentlyContinue){throw 'Test port occupied'}
$before=@($env:CODEASSISTANT_PORT,$env:CodeAssistant__SettingsFile,$env:CodeAssistant__AllowBrowserInference,$env:VELDOC_TEST_ROOT)
try {
    $env:CODEASSISTANT_PORT='7151'
    $env:CodeAssistant__SettingsFile="$dir/settings.json"
    $env:CodeAssistant__AllowBrowserInference='true'
    $env:VELDOC_TEST_ROOT=$root
    $service=Start-Process "$web/bin/Release/net10.0/Web.exe" -WorkingDirectory $web -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 3
    if ($service.HasExited -or !(Get-NetTCPConnection -LocalPort 7151 -State Listen -OwningProcess $service.Id)){throw 'Test host unavailable'}
    if ($Overview) {
        node --experimental-websocket "$PSScriptRoot/../Tests/Browser.cjs" --overview
    } elseif ($Harness) {
        node --experimental-websocket "$PSScriptRoot/../Tests/Browser.cjs" --harness
    } elseif ($FileActions) {
        node --experimental-websocket "$PSScriptRoot/../Tests/Browser.cjs" --files
    } elseif ($Dictation) {
        Add-Type -AssemblyName System.Speech
        $voice=[Speech.Synthesis.SpeechSynthesizer]::new()
        try {
            $voice.SetOutputToWaveFile("$dir/fixture.wav")
            $voice.Speak('Please document the inventory report and explain how to use it.')
        } finally { $voice.Dispose() }
        node --experimental-websocket "$PSScriptRoot/../Tests/Browser.cjs" "$dir/fixture.wav"
    } else {
        node --experimental-websocket "$PSScriptRoot/../Tests/Browser.cjs"
    }
    if ($LASTEXITCODE) {throw 'Browser rehearsal failed'}
} finally {
    if($service -and !$service.HasExited) {Stop-Process -InputObject $service}
    $env:CODEASSISTANT_PORT,$env:CodeAssistant__SettingsFile,$env:CodeAssistant__AllowBrowserInference,$env:VELDOC_TEST_ROOT=$before
}
