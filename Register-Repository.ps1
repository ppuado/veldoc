[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][string]$Path,
    [string]$Name,
    [switch]$CreateDocs,
    [switch]$UpdateDocs
)
$ErrorActionPreference = 'Stop'
if ($UpdateDocs) { $CreateDocs = $true }
$folder = Get-Item -LiteralPath $Path -Force
if ($folder -isnot [IO.DirectoryInfo] -or !$folder.Parent -or
    $folder.FullName -notmatch '^[A-Za-z]:\\' -or
    [IO.DriveInfo]::new($folder.Root.FullName).DriveType -ne 'Fixed') {
    throw 'Choose a local directory below a fixed drive root.'
}
for ($part=$folder; $part; $part=$part.Parent) {
    if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Linked directories are unsupported.'
    }
}
if (!$Name) { $Name = $folder.Name }
if ($CreateDocs -and (Test-Path -LiteralPath (Join-Path $folder.FullName docs))) {
    $docs = Get-Item -LiteralPath (Join-Path $folder.FullName docs) -Force
    if (!$docs.PSIsContainer -or ($docs.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'The docs entry must be an unlinked directory.'
    }
}
$base = Join-Path $env:LOCALAPPDATA CodeAssistant
New-Item -ItemType Directory -Force -Path $base | Out-Null
$file = Join-Path $base settings.json
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$config = @{Owner=$sid; Repositories=@()}
$existing = $null
if (Test-Path -LiteralPath $file) {
    $config = Get-Content -LiteralPath $file -Raw -Encoding utf8 | ConvertFrom-Json
    if ($config.Owner -ne $sid) { throw 'Settings belong to a different user.' }
    $existing = $config.Repositories | Where-Object { $_.Root -eq $folder.FullName }
    if ($existing -and !$CreateDocs) { throw 'Already registered.' }
    if (!$existing -and $config.Repositories.Name -contains $Name) { throw 'Choose a distinct display name using -Name.' }
    Copy-Item -LiteralPath $file -Destination "$file.$([guid]::NewGuid()).bak"
}
if ($existing) {
    if ($UpdateDocs) { $existing | Add-Member -NotePropertyName UpdateDocs -NotePropertyValue $true -Force }
    $existing | Add-Member -NotePropertyName CreateDocs -NotePropertyValue $true -Force
} else {
    $config.Repositories = @(@{Id=[guid]::NewGuid().ToString('N'); Name=$Name; Root=$folder.FullName; CreateDocs=[bool]$CreateDocs; UpdateDocs=[bool]$UpdateDocs}) + @($config.Repositories)
}
$config | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $file -Encoding utf8
Write-Output "Registered $Name. Reviewed docs creation enabled = $([bool]$CreateDocs). Restart Web."
