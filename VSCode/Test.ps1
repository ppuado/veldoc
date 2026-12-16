param([switch]$Workflow)
$ErrorActionPreference = 'Stop'
$sample = (Resolve-Path (Join-Path $PSScriptRoot '../Sample/Inventory')).Path
$tests = (Resolve-Path (Join-Path $PSScriptRoot 'test/smoke.js')).Path
$version = (Get-Content -LiteralPath "$PSScriptRoot/package.json" -Raw | ConvertFrom-Json).version
$vsix = (Resolve-Path (Join-Path $PSScriptRoot "bin/CodeAssistant-$version.vsix")).Path
$cli = (Get-Command code.cmd -ErrorAction Stop).Source
$exe = (Resolve-Path (Join-Path (Split-Path $cli) '../Code.exe')).Path
$profileDir = (New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("veldoc-vscode-"+[guid]::NewGuid()))).FullName
Write-Host "Temporary VS Code profile and logs in $profileDir"
& $cli --user-data-dir "$profileDir/data" --extensions-dir "$profileDir/extensions" --install-extension $vsix --force
if ($LASTEXITCODE) { throw 'Installation failed' }
$extension = (Resolve-Path "$profileDir/extensions/veldoc.veldoc-codeassistant-$version").Path
$report = Join-Path $profileDir 'passed.txt'
$service = $null
$oldFixture = $env:VELDOC_FIXTURE
$env:VELDOC_FIXTURE = $null
try {
if ($Workflow) {
    $sample = (New-Item -ItemType Directory "$profileDir/Inventory").FullName
    New-Item -ItemType Directory "$sample/docs","$profileDir/data/User" -Force | Out-Null
    $env:VELDOC_FIXTURE = $sample
    [IO.File]::WriteAllText("$sample/docs/overview.md",'# Original')
    [IO.File]::WriteAllText("$sample/Report.sql","SELECT 'Amber spool' AS Item, 8 AS Quantity;")
    $port = 7163
    if (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue) {throw 'Test port in use'}
    [IO.File]::WriteAllText("$profileDir/data/User/settings.json",'{"codeassistant.port":7163}')
    $config = @{Owner=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Repositories=@(@{
        Id=[guid]::NewGuid().ToString('N');Root=$sample;Name='Inventory';CreateDocs=$true;UpdateDocs=$true
    })}
    [IO.File]::WriteAllText("$profileDir/settings.json",($config|ConvertTo-Json -Depth 4))
    $oldPort=$env:CODEASSISTANT_PORT
    $oldFile=$env:CodeAssistant__SettingsFile
    try {
        $env:CODEASSISTANT_PORT=$port
        $env:CodeAssistant__SettingsFile="$profileDir/settings.json"
        $web=(Resolve-Path "$PSScriptRoot/../Web").Path
        $service=Start-Process -FilePath "$web/bin/Release/net10.0/Web.exe" -WorkingDirectory $web -WindowStyle Hidden -PassThru
    } finally {
        $env:CODEASSISTANT_PORT=$oldPort
        $env:CodeAssistant__SettingsFile=$oldFile
    }
    Start-Sleep -Seconds 3
    if ($service.HasExited -or !(Get-NetTCPConnection -State Listen -LocalPort $port -OwningProcess $service.Id)) { throw 'Test service unavailable' }
}
$flags = @(
    # Only the isolated test profile opens the fixed Inventory fixture without a trust prompt.
    '--disable-workspace-trust','--disable-extension-updates',
    '--skip-welcome','--skip-release-notes','--disable-updates','--disable-telemetry',
    '--disable-gpu','--disable-extensions','--disable-crash-reporter',
    ('--user-data-dir="'+$profileDir+'/data"'),('--extensions-dir="'+$profileDir+'/testext"'),
    ('--extensionDevelopmentPath="'+$extension+'"'),('--extensionTestsPath="'+$tests+'"'),
    ('"'+$sample+'"')
)
$oldRun = $env:ELECTRON_RUN_AS_NODE
$oldReport = $env:VELDOC_TEST_REPORT
try {
    $env:ELECTRON_RUN_AS_NODE = $null
    $env:VELDOC_TEST_REPORT = $report
    $proc = Start-Process -FilePath $exe -ArgumentList $flags -WindowStyle Hidden -PassThru -RedirectStandardOutput "$profileDir/out.log" -RedirectStandardError "$profileDir/err.log"
} finally {
    $env:ELECTRON_RUN_AS_NODE = $oldRun
    $env:VELDOC_TEST_REPORT = $oldReport
}
$limit = if ($Workflow) { 600000 } else { 45000 }
if (!$proc.WaitForExit($limit)) { throw "Timed out waiting for test host $($proc.Id). Check the temporary logs." }
if (!(Test-Path -LiteralPath $report) -or $proc.ExitCode) { throw 'Extension test failed. Check that Inventory is registered and the local site is running.' }
Write-Host 'CodeAssistant passed activation, registered root matching, editor selection and panel opening.'
if ($Workflow) { Write-Host 'Live chat, resume, citation, dirty buffer, stale edit, compare, review and Apply passed.' }
} finally {
    $env:VELDOC_FIXTURE=$oldFixture
    if ($service -and !$service.HasExited) { Stop-Process -InputObject $service }
}
