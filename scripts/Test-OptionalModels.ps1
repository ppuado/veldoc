# Exercise staging and transfer with synthetic files. No network traffic or real inference.
$ErrorActionPreference='Stop'
$AssetRoot=[IO.Directory]::CreateTempSubdirectory('veldoc-assets-').FullName
$Destination=Join-Path $AssetRoot 'transfer'
$All=$Force=$DryRun=$false
$Model=@('Qwen3_4B','Granite41_3B','Qwen3_1_7B')
. "$PSScriptRoot/Assets.ps1"
if($items.Count -ne 3 -or ($items | Where-Object { $_.purpose -ne 'server' -or !$_.optional })){throw 'Unexpected assets'}
$requests=[Collections.Generic.List[string]]::new()
function Request-WindowsAsset([uri]$Url,$Part,[long]$Offset,[long]$Limit) {
    if(!$Part -or $Url.Host -ne 'huggingface.co' -or !$Url.AbsolutePath.Contains($item.revision)){
        throw 'Expected a pinned staging request'
    }
    $requests.Add($Url.AbsolutePath)
    function Get-FixtureBytes($name) {return ,[Text.Encoding]::UTF8.GetBytes("fictional:$name")}
    if($Url.AbsolutePath.StartsWith('/api/models/')){
        $meta=foreach($name in $item.requiredFiles){
            $bytes=Get-FixtureBytes $name
            $row=@{path=$name;type='file';size=$bytes.Length}
            if($name -match 'onnx|^tokenizer.json'){
                $row.lfs=@{oid=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes));size=$bytes.Length}
            } else {
                $prefix=[Text.Encoding]::ASCII.GetBytes("blob $($bytes.Length)"+[char]0)
                $row.oid=[Convert]::ToHexString([Security.Cryptography.SHA1]::HashData([byte[]]($prefix+$bytes)))
            }
            $row
        }
        [IO.File]::WriteAllText($Part,($meta|ConvertTo-Json -Depth 5))
    } else {
        $bytes=Get-FixtureBytes $Url.Segments[-1]
        if($Limit -ne $bytes.Length){throw 'Expected a bounded response'}
        [IO.File]::WriteAllBytes($Part,$bytes)
    }
    return 0
}
Invoke-Assets Download
$initial=$requests.Count
# Three tree requests, nine small Git blobs, three LFS objects reused across profiles.
if($initial -ne 15){throw "Unexpected number of staging requests $initial"}
Invoke-Assets Download
Invoke-Assets Test
Invoke-Assets Export
if($initial -ne $requests.Count){throw 'Repeated download or offline operation used network'}
& "$PSScriptRoot/Get-VelDocAssets.ps1" -Model $Model -Destination $Destination -VerifyOnly
$folder=Join-Path "$Destination/assets" $items[0].directory
[IO.File]::WriteAllText("$folder/model.onnx",'corrupted')
$blocked=$false
try { & "$PSScriptRoot/Test-Assets.ps1" -Model $Model[0] -AssetRoot "$Destination/assets" -WarningAction SilentlyContinue }
catch {if($_.Exception.Message -notmatch 'Not ready'){throw};$blocked=$true}
if(!$blocked){throw 'Corrupt model accepted'}
& "$PSScriptRoot/Get-VelDocAssets.ps1" -Model $Model[1] -Destination $Destination -VerifyOnly
Write-Host 'Optional model staging, reuse, selective verification, transfer and corruption checks passed.'
