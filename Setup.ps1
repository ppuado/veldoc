$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath "$PSScriptRoot\Sample\Inventory").FullName
& "$PSScriptRoot\Register-Repository.ps1" -Path $root -Name 'Inventory' -CreateDocs | Out-Null
Write-Output $root
