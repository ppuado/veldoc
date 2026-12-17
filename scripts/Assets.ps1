# Shared by download, verification and export. No network calls outside Download.
$ErrorActionPreference = 'Stop'
$manifestText = Get-Content -LiteralPath "$PSScriptRoot/../assets/manifests/models.json" -Raw -Encoding UTF8
$catalog = $manifestText | ConvertFrom-Json
$central = [IO.Path]::GetFullPath("$PSScriptRoot/../assets")
$profileAssets = Join-Path $env:LOCALAPPDATA 'CodeAssistant/assets'
if (!$AssetRoot) { $AssetRoot = $central }
$AssetRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($AssetRoot)
if ($All -and $Model) { throw 'Choose -Model or -All.' }
if (!$Model) { $Model = $catalog.id }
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
function Request-WindowsAsset([uri]$Url,$Part,[long]$Offset) {
    Add-Type -AssemblyName System.Net.Http
    $handler=[Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect=$false
    $handler.Proxy=[Net.WebRequest]::GetSystemWebProxy()
    $handler.Proxy.Credentials=[Net.CredentialCache]::DefaultNetworkCredentials
    $client=[Net.Http.HttpClient]::new($handler)
    $client.Timeout=[TimeSpan]::FromSeconds(60)
    try {
        for($hop=0;$hop -lt 8;$hop++){
            if($Url.Scheme -ne 'https'){throw 'Blocked non-HTTPS redirect.'}
            $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,$Url)
            $response=$null
            try {
                Write-Host "Connecting to $($Url.Host)"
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
                        $outputStream.Write($buffer,0,$count)
                        $total+=$count
                        if($total % 32MB -lt $count){Write-Host "$([int]($total/1MB)) MiB received"}
                    }
                } finally {$outputStream.Dispose()}
                return 0
            } catch {throw "$($Url.Host) - $($_.Exception.GetBaseException().Message.Split('?')[0])"}
            finally {if($response){$response.Dispose()};$request.Dispose()}
        }
        throw 'Too many redirects.'
    } finally {$client.Dispose()}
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
        $argsList = @('--fail','--location','--progress-bar','--proto','=https','--proto-redir','=https',
            '--retry','4','--connect-timeout','30','--speed-limit','1024','--speed-time','120','--output',$part)
        if ($offset) { $argsList += @('--continue-at','-') }
        if($WindowsProxy){
            $code=Request-WindowsAsset $url $part $offset
        } else {
            curl.exe @argsList $url
            $code = $LASTEXITCODE
        }
        if (Test-Path -LiteralPath $part) {
            $row.Transferred += [math]::Max([long]0, [long]((Get-Item -LiteralPath $part).Length-$offset))
        }
        if ($code -and $offset -and $code -in 22,33,36) { continue }
        if ($code) { throw "curl exit $code. Rerun to resume $part" }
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

function Invoke-Assets($operation) {
    $packages = @{}
    $rows = @()
    $bad = 0
    Write-Host "Asset root: $AssetRoot"
    foreach ($item in $items) {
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
    $rows | Format-Table Component,Expected,Valid,Skipped,Reused,Downloaded,Resumed,Missing,Invalid,Installed,Transferred -AutoSize | Out-String -Width 190 | Write-Host
    $totals = $rows | Measure-Object -Property Installed,Transferred -Sum
    Write-Host "Installed bytes: $($totals[0].Sum)  Downloaded bytes: $($totals[1].Sum)"
    if ($bad) { throw "Not ready. $bad files failed. Check paths, permissions and free space, then rerun." }
    if ($DryRun) { Write-Host 'Dry run only. No changes made.' }
    else { Write-Host 'Ready. Selected assets passed integrity validation.' }
}
