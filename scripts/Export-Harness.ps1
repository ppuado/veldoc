# Package an already restored, reviewed checkout. Assets travel separately.
param([string]$Destination="$PSScriptRoot/../bin/Veldoc-Harness.zip")
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if(Test-Path -LiteralPath $out){throw 'Choose a new ZIP filename with -Destination.'}
$stage=Join-Path $root ('bin/transfer-'+[guid]::NewGuid())
$server=Join-Path $stage Server
# Isolate compilation from a running local Release server. Use only restored packages.
dotnet publish "$root/Web" -c Release --no-restore "-p:BaseOutputPath=bin/Export/" -o $server
if($LASTEXITCODE){throw 'Server publish failed. Check the offline restore.'}
$version=(Get-Content "$root/VSCode/package.json" -Raw | ConvertFrom-Json).version
$files=@('Register-Repository.ps1','docs/Kestrel.md','docs/Harness.md','assets/manifests/models.json','VSCode/Open-Demo.ps1',
    'VSCode/Install-Extension.ps1','VSCode/Register-Speech.ps1','VSCode/package.json',"VSCode/bin/CodeAssistant-$version.vsix",
    'scripts/Start-Demo.ps1','scripts/Start-Kestrel.ps1','scripts/Get-VelDocAssets.ps1','scripts/Assets.ps1','scripts/Test-Server.ps1',
    'scripts/Measure-Models.ps1','scripts/Export-Assets.ps1','scripts/Test-Assets.ps1','Sample/Inventory/Report.sql')
foreach($relative in $files) {
    $dest=Join-Path $stage $relative
    [IO.Directory]::CreateDirectory((Split-Path $dest)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $dest
}
Copy-Item -LiteralPath "$root/docs/Harness.md" -Destination "$stage/START-HERE.md"
$zip=[IO.Compression.ZipFile]::Open($out,'Create')
try {
    foreach($file in Get-ChildItem -LiteralPath $stage -File -Recurse -Force){
        $name=[IO.Path]::GetRelativePath($stage,$file.FullName).Replace('\','/')
        if($name -match '^Server/runtimes/(?!win(-x64)?/)' -or $name -match '\.pdb$') {continue}
        if($name -match '\.(pfx|key|chat|sqlite|onnx|gguf)$|appsettings\..+\.json$'){throw "Unexpected private file $name"}
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$name) | Out-Null
    }
} finally {$zip.Dispose()}
Get-FileHash -LiteralPath $out -Algorithm SHA256
