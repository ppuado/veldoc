# Install the reviewed Web application in the current Windows profile.
$ErrorActionPreference='Stop'
$server=Join-Path $env:LOCALAPPDATA 'CodeAssistant\Server'
if (Get-Process Web -ErrorAction SilentlyContinue | Where-Object Path -eq "$server\Web.exe") {
    throw 'Close the installed CodeAssistant server before upgrading it.'
}
$assets=(Resolve-Path "$PSScriptRoot\..\assets").Path
dotnet publish "$PSScriptRoot\..\Web\Web.csproj" -c Release -o $server --no-restore
if ($LASTEXITCODE) {throw 'Web publish failed'}
$policy = Join-Path $server 'appsettings.Production.json'
if (!(Test-Path $policy)) {
    [IO.File]::WriteAllText($policy,(@{CodeAssistant=@{AssetRoot=$assets}}|ConvertTo-Json))
}
Write-Host "Installed the personal CodeAssistant server in $server"
