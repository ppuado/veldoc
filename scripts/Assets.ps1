# Shared by download, verification and export. No network calls outside Download.
$ErrorActionPreference = 'Stop'
$manifestText = Get-Content -LiteralPath "$PSScriptRoot/../assets/manifests/models.json" -Raw -Encoding UTF8
$catalog = $manifestText | ConvertFrom-Json
$central = [IO.Path]::GetFullPath("$PSScriptRoot/../assets")
$profileAssets = Join-Path $env:LOCALAPPDATA 'CodeAssistant/assets'
if (!$AssetRoot) { $AssetRoot = $central }
$AssetRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($AssetRoot)
if ($All -and $Model) { throw 'Choose -Model or -All.' }
if (!$Model) {
    if ($PSBoundParameters.ContainsKey('Model')) {throw 'Supply a non-empty -Model list.'}
    $Model = if ($All) { $catalog.id } else { ($catalog | Where-Object { !$_.optional }).id }
}
foreach ($id in $Model) { if ($id -notin $catalog.id) { throw "Unknown asset $id" } }
$deps = @($catalog | Where-Object { $_.id -in $Model } | ForEach-Object { $_.dependencies })
$items = $catalog | Where-Object { $_.id -in $Model -or $_.id -in $deps }

function Test-AssetFile($path,$file) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    if ((Get-Item -LiteralPath $path).Length -ne $file.size) { return $false }
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -eq $file.sha256
}
function Test-Package($path,$item) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
    $hash = [Security.Cryptography.SHA512]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { return [Convert]::ToBase64String($hash.ComputeHash($stream)) -ceq $item.integrity }
    finally { $stream.Dispose(); $hash.Dispose() }
}
function Find-ReusableAsset($file,$target) {
    foreach ($group in $catalog) {
        foreach ($candidate in $group.files) {
            if ($file.sha256 -ne $candidate.sha256) { continue }
            $dirs = @("$AssetRoot/$($group.directory)", "$central/$($group.directory)")
            if ($group.legacy) { $dirs += "$profileAssets/$($group.legacy)" }
            foreach ($dir in $dirs) {
                $path = [IO.Path]::GetFullPath("$dir/$($candidate.name)")
                if ($path -ne $target -and (Test-AssetFile $path $file)) { return $path }
            }
        }
    }
}
function Publish-Asset($part,$target) {
    if (Test-Path -LiteralPath $target) { [IO.File]::Replace($part,$target,[System.Management.Automation.Language.NullString]::Value) }
    else { [IO.File]::Move($part,$target) }
}
function Resolve-AssetProxy([Net.IWebProxy]$Proxy,[uri]$Url) {
    if ($Url.Scheme -ne 'https') { throw 'Blocked non-HTTPS redirect.' }
    if (!$Proxy -or $Proxy.IsBypassed($Url)) { return $null }
    $endpoint=$Proxy.GetProxy($Url)
    # Windows can signal DIRECT with either null or the original URL, even when IsBypassed is false.
    if (!$endpoint -or $endpoint -eq $Url) { return $null }
    if (!$endpoint.IsAbsoluteUri -or $endpoint.Scheme -notin 'http','https') {
        throw "Unsupported Windows proxy for $($Url.Host). Check Windows proxy settings."
    }
    return $endpoint
}
function New-AssetHandler([Net.IWebProxy]$Proxy,[uri]$Url) {
    $endpoint=Resolve-AssetProxy $Proxy $Url
    $handler=[Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect=$false
    $handler.UseProxy=$null -ne $endpoint
    if ($handler.UseProxy) {
        $handler.Proxy=[Net.WebProxy]::new($endpoint,$false)
        $handler.Proxy.Credentials=[Net.CredentialCache]::DefaultNetworkCredentials
    }
    return $handler
}
function Request-WindowsAsset([uri]$Url,$Part,[long]$Offset,[long]$Limit=[long]::MaxValue) {
    Add-Type -AssemblyName System.Net.Http
    if ($ProxyUri) {
        if (!$ProxyUri.IsAbsoluteUri -or $ProxyUri.Scheme -notin 'http','https' -or $ProxyUri.UserInfo -or
            $ProxyUri.Query -or $ProxyUri.Fragment -or $ProxyUri.AbsolutePath -ne '/') {
            throw 'Use a proxy endpoint such as http://proxy.example:8080 without credentials or a path.'
        }
        $proxy=[Net.WebProxy]::new($ProxyUri,$false)
    } else {
        $proxy=[Net.WebRequest]::GetSystemWebProxy()
    }
        for($hop=0;$hop -lt 8;$hop++){
            $handler=New-AssetHandler $proxy $Url
            $client=[Net.Http.HttpClient]::new($handler)
            $client.Timeout=[TimeSpan]::FromSeconds(60)
            $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,$Url)
            $response=$null
            try {
                $route=if($handler.UseProxy){'proxy'}else{'direct'}
                Write-Host "Connecting to $($Url.Host) ($route)"
                if($Offset){$request.Headers.Range=[Net.Http.Headers.RangeHeaderValue]::new($Offset,$null)}
                $response=$client.SendAsync($request,[Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
                $status=[int]$response.StatusCode
                Write-Host "$($Url.Host) HTTP $status"
                if($status -in 301,302,303,307,308){
                    $Url=[uri]::new($Url,$response.Headers.Location)
                    continue
                }
                if($status -eq 416 -and $Offset){return 33}
                if($status -notin 200,206){throw "HTTP $status"}
                if(!$Part){return 0}
                $mode=[IO.FileMode]::Create
                if($status -eq 206){
                    if($response.Content.Headers.ContentRange.From -ne $Offset){throw 'Unexpected range'}
                    if($Offset){$mode=[IO.FileMode]::Append}
                }
                $inputStream=$response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                $outputStream=[IO.File]::Open($Part,$mode,[IO.FileAccess]::Write)
                try {
                    $buffer=[byte[]]::new(131072)
                    $total=$outputStream.Position
                    while($true){
                        $timer=[Threading.CancellationTokenSource]::new(120000)
                        try {$count=$inputStream.ReadAsync($buffer,0,$buffer.Length,$timer.Token).GetAwaiter().GetResult()}
                        finally {$timer.Dispose()}
                        if(!$count){break}
                        if($total+$count -gt $Limit){throw 'Response exceeded expected length.'}
                        $outputStream.Write($buffer,0,$count)
                        $total+=$count
                        if($total % 32MB -lt $count){Write-Host "$([int]($total/1MB)) MiB received"}
                    }
                } finally {$outputStream.Dispose()}
                return 0
            } catch {throw "$($Url.Host) - $($_.Exception.GetBaseException().Message.Split('?')[0])"}
            finally {if($response){$response.Dispose()};$request.Dispose();$client.Dispose()}
        }
        throw 'Too many redirects.'
}
function Receive-Asset($url,$part,$file,$item,$row) {
    $archive = !$file
    for ($attempt=0; $attempt -lt 2; $attempt++) {
        $offset = if (Test-Path -LiteralPath $part) { (Get-Item -LiteralPath $part).Length } else { 0 }
        if ($offset -gt 0 -and ($attempt -or (!$archive -and $offset -ge $file.size))) {
            Remove-Item -LiteralPath $part
            $offset = 0
        }
        Write-Host "Downloading $url (offset $offset)"
        $limit=if($archive){[long]::MaxValue}else{[long]$file.size}
        $code=Request-WindowsAsset $url $part $offset $limit
        if (Test-Path -LiteralPath $part) {
            $row.Transferred += [math]::Max([long]0, [long]((Get-Item -LiteralPath $part).Length-$offset))
        }
        if ($code -eq 33 -and $offset) { continue }
        if ($code) { throw "Download failed. Rerun to resume $part" }
        $ok = if ($archive) { Test-Package $part $item } else { Test-AssetFile $part $file }
        if ($ok) {
            if ($offset) { $row.Resumed++ }
            return
        }
        if (!$offset) { break }
    }
    throw "Invalid length or checksum for $part. The previous installation is unchanged."
}
function Install-Asset($item,$file,$target,$row) {
    $part = "$target.partial"
    $reuse = if (!$Force) { Find-ReusableAsset $file $target }
    $complete = !$Force -and (Test-AssetFile $part $file)
    if ($DryRun) {
        $action = if ($reuse) { 'Reuse' } elseif ($complete) { 'Publish' }
            elseif (Test-Path -LiteralPath $part) { 'Resume' } else { 'Download or extract' }
        Write-Host "$action $target"
        return
    }
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    if ($complete) { $row.Reused++ }
    elseif ($reuse) {
        Write-Host "Reusing $reuse"
        if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part }
        # Link only large, verified profile weights into the personal checkout on the same volume.
        if ($AssetRoot -eq $central -and $file.size -gt 100MB -and $reuse.StartsWith($profileAssets) -and
            [IO.Path]::GetPathRoot($reuse) -eq [IO.Path]::GetPathRoot($target)) {
            try { New-Item -ItemType HardLink -Path $part -Target $reuse | Out-Null }
            catch { Copy-Item -LiteralPath $reuse -Destination $part }
        } else { Copy-Item -LiteralPath $reuse -Destination $part }
        $row.Reused++
    } elseif ($item.integrity) {
        $cache = Join-Path $AssetRoot 'downloads'
        $archive = Join-Path $cache "$($item.id)-$($item.revision).tgz"
        if (!$packages.ContainsKey($archive)) {
            New-Item -ItemType Directory -Force -Path $cache | Out-Null
            $download = $Force -or !(Test-Package $archive $item)
            if ($download) {
                if ($Force -or !(Test-Package "$archive.partial" $item)) {
                    Receive-Asset $item.source "$archive.partial" $null $item $row
                }
                Publish-Asset "$archive.partial" $archive
            }
            $packages[$archive] = $download
        }
        tar.exe -xzf $archive -C $cache "package/dist/$($file.name)"
        if ($LASTEXITCODE) { throw "Cannot extract $($file.name)" }
        Move-Item -LiteralPath "$cache/package/dist/$($file.name)" -Destination $part -Force
        if ($packages[$archive]) { $row.Downloaded++ } else { $row.Reused++ }
    } else {
        Receive-Asset "$($item.source)/$($file.name)" $part $file $item $row
        $row.Downloaded++
    }
    if (!(Test-AssetFile $part $file)) { throw "Failed verification of $part" }
    Publish-Asset $part $target
}

function Get-ModelTreeUrl($item) {
    if($item.source -cnotmatch '^https://huggingface\.co/([\w.-]+/[\w.-]+)/resolve/([a-f0-9]{40})$' -or
        $Matches[2] -cne $item.revision){throw "Invalid pinned revision for $($item.id)"}
    return "https://huggingface.co/api/models/$($Matches[1])/tree/$($item.revision)"
}

function Read-ModelReceipt($item,$path) {
    if((Get-Item -LiteralPath $path).Length -gt 65536){throw 'Oversized checksum receipt.'}
    $receipt=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
    if($receipt.revision -cne $item.revision -or $receipt.id -cne $item.id -or
        $receipt.files.Count -ne $item.requiredFiles.Count){throw "Wrong checksum receipt for $($item.id)"}
    foreach($name in $item.requiredFiles){
        $entry=@($receipt.files | Where-Object name -CEQ $name)
        if($entry.Count -ne 1 -or $entry[0].sha256 -notmatch '^[0-9a-f]{64}$' -or
            [long]$entry[0].size -lt 1 -or [long]$entry[0].size -gt 4GB){throw "Invalid receipt entry for $name"}
        [pscustomobject]@{name=$name;size=[long]$entry[0].size;sha256=$entry[0].sha256}
    }
}

function New-ModelReceipt($item,$path) {
    # Resolve only an immutable commit. Never take download paths from the remote tree.
    $tmp=[IO.Path]::GetTempFileName()
    try {
        $null=Request-WindowsAsset (Get-ModelTreeUrl $item) $tmp 0 1MB
        $tree=Get-Content -LiteralPath $tmp -Raw -Encoding UTF8 | ConvertFrom-Json
        $files=foreach($name in $item.requiredFiles){
            $found=@($tree | Where-Object {$_.type -eq 'file' -and $_.path -ceq $name})
            if($found.Count -ne 1){throw "Missing or ambiguous upstream file $name"}
            $node=$found[0]
            $size=[long]$node.size
            if($size -lt 1 -or $size -gt 4GB){throw "Unexpected size for $name"}
            if($node.lfs){
                $digest=$node.lfs.oid
                if($digest -notmatch '^[a-f0-9]{64}$' -or $node.lfs.size -ne $size){throw "Bad LFS metadata for $name"}
            } else {
                # Small Git blobs expose a Git object ID instead of a content SHA256.
                if($size -gt 2MB -or $node.oid -notmatch '^[a-f0-9]{40}$'){throw "Missing LFS checksum for $name"}
                $null=Request-WindowsAsset "$($item.source)/$name" $tmp 0 $size
                $bytes=[IO.File]::ReadAllBytes($tmp)
                $prefix=[Text.Encoding]::ASCII.GetBytes("blob $size"+[char]0)
                $git=[Convert]::ToHexString([Security.Cryptography.SHA1]::HashData([byte[]]($prefix+$bytes)))
                if($bytes.Length -ne $size -or $git -ne $node.oid){throw "Wrong Git blob for $name"}
                $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                if(!$Force){
                    $target=Join-Path (Split-Path $path) $name
                    if(!(Test-Path -LiteralPath $target)){
                        [IO.File]::WriteAllBytes("$target.partial",$bytes)
                    }
                }
            }
            [pscustomobject]@{name=$name;size=$size;sha256=$digest.ToLowerInvariant()}
        }
        $receipt=@{id=$item.id;revision=$item.revision;files=@($files)} | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText("$path.partial",$receipt)
        $null=Read-ModelReceipt $item "$path.partial"
        Publish-Asset "$path.partial" $path
    } finally {Remove-Item -LiteralPath $tmp -Force}
}

function Invoke-Assets($operation) {
    $packages = @{}
    $rows = @()
    $bad = 0
    Write-Host "Asset root: $AssetRoot"
    foreach ($item in $items) {
        Write-Host "Selected $($item.id) ($($item.revision))"
        if($item.requiredFiles){
            $receiptPath=Join-Path "$AssetRoot/$($item.directory)" 'checksums.json'
            if($DryRun -and !(Test-Path -LiteralPath $receiptPath)){
                Write-Host "Would stage about $([math]::Round($item.estimatedBytes/1e9,2)) GB from $($item.source)"
                foreach($name in $item.requiredFiles){Write-Host "Check or download $($item.directory)/$name"}
                continue
            }
            if($operation -eq 'Download' -and !$DryRun -and ($Force -or !(Test-Path -LiteralPath $receiptPath))){
                [IO.Directory]::CreateDirectory((Split-Path $receiptPath)) | Out-Null
                New-ModelReceipt $item $receiptPath
            }
            if(!(Test-Path -LiteralPath $receiptPath)){throw "Missing $receiptPath. Transfer the complete model folder including checksums.json."}
            $item.files=@(Read-ModelReceipt $item $receiptPath)
            $item.files+= [pscustomobject]@{name='checksums.json';size=(Get-Item -LiteralPath $receiptPath).Length;
                sha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $receiptPath).Hash}
        }
        $row = [pscustomobject]@{Component=$item.id;Expected=$item.files.Count;Valid=0;Skipped=0;
            Reused=0;Downloaded=0;Resumed=0;Missing=0;Invalid=0;Installed=[long]0;Transferred=[long]0}
        $rows += $row
        foreach ($file in $item.files) {
            $relative = "$($item.directory)/$($file.name)"
            $target = [IO.Path]::GetFullPath("$AssetRoot/$relative")
            try {
                $exists = Test-Path -LiteralPath $target -PathType Leaf
                $valid = $exists -and (Test-AssetFile $target $file)
                if ($valid) { $row.Valid++ }
                elseif ($exists) { $row.Invalid++ }
                else { $row.Missing++ }
                if ($operation -eq 'Download' -and ($Force -or !$valid)) {
                    Install-Asset $item $file $target $row
                    if ($DryRun -and !$valid) { continue }
                } elseif (!$valid) {
                    if (!$exists) { throw "MISSING - expected $target ($($file.size) bytes)" }
                    $length=(Get-Item -LiteralPath $target).Length
                    if ($length -ne $file.size) {
                        throw "SIZE mismatch - expected $($file.size) bytes, found $length bytes at $target"
                    }
                    $actual=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
                    throw "SHA256 mismatch at $target. Expected $($file.sha256), found $actual"
                }
                elseif ($operation -eq 'Export') {
                    $out = [IO.Path]::GetFullPath("$Destination/assets/$relative")
                    if (Test-AssetFile $out $file) { $row.Skipped++ }
                    else {
                        New-Item -ItemType Directory -Force -Path (Split-Path $out) | Out-Null
                        Copy-Item -LiteralPath $target -Destination "$out.partial" -Force
                        if (!(Test-AssetFile "$out.partial" $file)) { throw "Failed export verification" }
                        Publish-Asset "$out.partial" $out
                    }
                } else { $row.Skipped++ }
                $row.Installed += $file.size
            } catch {
                $bad++
                Write-Warning "$relative - $($_.Exception.Message)"
            }
        }
    }
    if(!$rows.Count -and $DryRun){Write-Host 'Dry run only. No changes made.';return}
    $rows | Format-Table Component,Expected,Valid,Skipped,Reused,Downloaded,Resumed,Missing,Invalid,Installed,Transferred -AutoSize | Out-String -Width 190 | Write-Host
    $totals = $rows | Measure-Object -Property Installed,Transferred -Sum
    Write-Host "Installed bytes: $($totals[0].Sum)  Downloaded bytes: $($totals[1].Sum)"
    if ($bad) { throw "Not ready. $bad files failed. Check paths, permissions and free space, then rerun." }
    if ($DryRun) { Write-Host 'Dry run only. No changes made.' }
    else { Write-Host 'Ready. Selected assets passed integrity validation.' }
}
