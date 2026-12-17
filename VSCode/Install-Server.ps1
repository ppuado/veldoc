# Install the reviewed Web application in the current Windows profile.
param([string]$Published)
$ErrorActionPreference='Stop'
$server=Join-Path $env:LOCALAPPDATA 'CodeAssistant\Server'
if (Get-Process Web -ErrorAction SilentlyContinue | Where-Object Path -eq "$server\Web.exe") {
    throw 'Close the installed CodeAssistant server before upgrading it.'
}
$assets=(Resolve-Path "$PSScriptRoot\..\assets").Path
if ($Published) {
    $source=(Resolve-Path -LiteralPath $Published).Path
    foreach($file in 'Web.exe','Web.dll','Web.runtimeconfig.json','wwwroot/site.js','.codeassistant/context/system.md'){
        if(!(Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)){throw "Incomplete publish. Missing $file"}
    }
    if(Test-Path -LiteralPath "$source/appsettings.Production.json"){throw 'Use a clean publish without machine settings.'}
    New-Item -ItemType Directory -Force -Path $server | Out-Null
    Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $server -Recurse -Force
} else {
    dotnet publish "$PSScriptRoot\..\Web\Web.csproj" -c Release -o $server --no-restore
    if ($LASTEXITCODE) {throw 'Web publish failed'}
}
$policy = Join-Path $server 'appsettings.Production.json'
if (!(Test-Path $policy)) {
    [IO.File]::WriteAllText($policy,(@{CodeAssistant=@{AssetRoot=$assets}}|ConvertTo-Json))
}
Write-Host "Installed the personal CodeAssistant server in $server"
