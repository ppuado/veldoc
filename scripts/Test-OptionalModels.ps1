# Exercise staging and transfer with synthetic files. No network traffic or real inference.
$ErrorActionPreference='Stop'
$AssetRoot=[IO.Directory]::CreateTempSubdirectory('veldoc-assets-').FullName
$Destination=Join-Path $AssetRoot 'transfer'
$All=$Force=$DryRun=$false
$Model=@('Qwen3_4B','Granite41_3B','Qwen3_1_7B','Qwen25_1_5B')
. "$PSScriptRoot/Assets.ps1"
if($items.Count -ne 4 -or ($items | Where-Object { $_.purpose -ne 'server' -or !$_.optional })){throw 'Unexpected assets'}
# At this revision the tokenizer is a regular Git file larger than the old 2 MiB limit.
# Its content hash must be available offline, independent of remote LFS metadata.
$granite=$items | Where-Object id -eq 'Granite41_3B'
if($granite.revision -eq '960bf053f3a36171a55c65ee1a2914af503bc7c8'){
    $tokenizer=@($granite.files | Where-Object name -ceq 'tokenizer.json')
    if($tokenizer.Count -ne 1 -or $tokenizer[0].size -ne 7153434 -or
        $tokenizer[0].sha256 -ne '24665f2815ee47aba521e4710bfc52f8ca045a552ec3f60925cce5e0edecb657'){
        throw 'Missing or incorrect Granite tokenizer pin.'
    }
}
$requests=[Collections.Generic.List[string]]::new()
function Get-FixtureBytes($name) {return ,[Text.Encoding]::UTF8.GetBytes("fictional:$name")}
foreach($profile in $items){
    if($profile.files.Count -ne 6){throw "Incomplete profile $($profile.id)"}
    foreach($f in $profile.files){
        if($f.sha256 -notmatch '^[a-f0-9]{64}$' -or $f.size -lt 1){throw "Invalid pin for $($f.name)"}
        $bytes=Get-FixtureBytes $f.name
        $f.size=$bytes.Length
        $f.sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    }
}
function Request-WindowsAsset([uri]$Url,$Part,[long]$Offset,[long]$Limit) {
    if(!$Part -or $Url.Host -ne 'huggingface.co' -or !$Url.AbsolutePath.Contains($item.revision)){
        throw 'Expected a pinned staging request'
    }
    $requests.Add($Url.AbsolutePath)
    $bytes=Get-FixtureBytes $Url.Segments[-1]
    if($Limit -ne $bytes.Length){throw 'Expected a bounded response'}
    [IO.File]::WriteAllBytes($Part,$bytes)
    return 0
}
Invoke-Assets Download
$initial=$requests.Count
# All four synthetic packages share the same six hashes.
if($initial -ne 6){throw "Unexpected number of staging requests $initial"}
Invoke-Assets Download
Invoke-Assets Test
Invoke-Assets Export
if($initial -ne $requests.Count){throw 'Repeated download or offline operation used network'}
$AssetRoot="$Destination/assets"
Invoke-Assets Test
$folder=Join-Path $AssetRoot $items[0].directory
[IO.File]::WriteAllText("$folder/model.onnx",'corrupted')
$blocked=$false
try { Invoke-Assets Test 3>$null }
catch {if($_.Exception.Message -notmatch 'Not ready'){throw};$blocked=$true}
if(!$blocked){throw 'Corrupt model accepted'}
$items=@($items[1])
Invoke-Assets Test

# The standalone script also carries a copy of the catalogue. Simulate an older transfer.
& "$PSScriptRoot/Build-AssetDownloader.ps1" -OutputFile "$Destination/Get-VelDocAssets.ps1"
$manifest="$Destination/assets/manifests/models.json"
[IO.Directory]::CreateDirectory((Split-Path $manifest)) | Out-Null
[IO.File]::WriteAllText($manifest,'[]')
& "$Destination/Get-VelDocAssets.ps1" -UpdateManifest
$backups=@(Get-ChildItem "$manifest.*.bak")
if($backups.Count -ne 1 -or [IO.File]::ReadAllText($backups[0].FullName) -ne '[]'){throw 'Old catalogue backup failed'}
$profiles=& "$Destination/Get-VelDocAssets.ps1" -ListModels
foreach($id in $Model){
    if($id -notin $profiles.id -or $id -notin (Get-Content -Raw $manifest | ConvertFrom-Json).id){throw "Missing $id"}
}
Write-Host 'Optional model staging, reuse, selective verification, transfer, manifest refresh and corruption checks passed.'
