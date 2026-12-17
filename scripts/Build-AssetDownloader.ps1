param([string]$OutputFile=(Join-Path $PSScriptRoot '..\Get-VelDocAssets.ps1'))
$ErrorActionPreference='Stop'
$entry=[IO.File]::ReadAllText("$PSScriptRoot/Get-VelDocAssets.ps1")
$entry=$entry.Replace('(Split-Path -Parent $PSScriptRoot)','$PSScriptRoot')
$shared=[IO.File]::ReadAllText("$PSScriptRoot/Assets.ps1")
$manifest=[IO.File]::ReadAllText("$PSScriptRoot/../assets/manifests/models.json")
$embedded='$manifestText = @'''+ "`n" + $manifest.Trim() + "`n'@"
$shared=$shared.Replace(($shared.Split("`n") | Where-Object { $_.StartsWith('$manifestText =') }).TrimEnd(),$embedded)
$shared=$shared.Replace('$central = [IO.Path]::GetFullPath("$PSScriptRoot/../assets")','$central = $AssetRoot')
$script=$entry.Replace('. "$PSScriptRoot/Assets.ps1"',$shared)
$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($script,[ref]$null,[ref]$errors)
if($errors){throw $errors[0]}
$path=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)
if($path -eq [IO.Path]::GetFullPath("$PSScriptRoot/Get-VelDocAssets.ps1")){throw 'Choose an output outside the source script.'}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
[IO.File]::WriteAllText($path,$script,[Text.UTF8Encoding]::new($true))
Write-Host "Portable downloader: $path"
