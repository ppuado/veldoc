param([string]$PublishFolder="$PSScriptRoot/../Web/obj/IIS")
$ErrorActionPreference='Stop'
$bin=Join-Path $env:ProgramFiles 'IIS Express'
$site=(Resolve-Path $PublishFolder).Path
$server=Join-Path $bin 'iisexpress.exe'
$module=Join-Path $bin 'Asp.Net Core Module/V2/aspnetcorev2.dll'
$origin='https://localhost:44364'
if(!(Test-Path $server) -or !(Test-Path $module)) {throw 'Install IIS Express and the in-process ASP.NET Core module.'}
if(Get-NetTCPConnection -State Listen -LocalPort 44364 -ErrorAction SilentlyContinue) { throw 'Test port 44364 is occupied' }
$work=(New-Item -ItemType Directory (Join-Path $env:TEMP ('CodeAssistant-IIS-'+[guid]::NewGuid()))).FullName
Write-Host "IIS Express test profile $work"
$root=(New-Item -ItemType Directory "$work/Inventory").FullName
New-Item -ItemType Directory "$root/docs" | Out-Null
[IO.File]::WriteAllText("$root/Report.sql",'SELECT 8 AS Quantity')
$id=[guid]::NewGuid().ToString('N')
$user=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$settings=@{Owner=$user;Repositories=@(@{Id=$id;Root=$root;Name='Inventory';CreateDocs=$true;UpdateDocs=$true})}
[IO.File]::WriteAllText("$work/settings.json",($settings|ConvertTo-Json -Depth 4))
[xml]$xml=Get-Content "$bin/config/templates/PersonalWebServer/applicationhost.config" -Raw
$xml.SelectSingleNode('//sites/site/application/virtualDirectory').SetAttribute('physicalPath',$site)
$xml.SelectSingleNode('//sites/site/application').SetAttribute('applicationPool','Clr4IntegratedAppPool')
$pool=$xml.SelectSingleNode('//applicationPools/add[@name="Clr4IntegratedAppPool"]')
$pool.SetAttribute('managedRuntimeVersion','')
$binding=$xml.SelectSingleNode('//sites/site/bindings/binding')
$binding.SetAttribute('protocol','https')
$binding.SetAttribute('bindingInformation','*:44364:localhost')
$xml.SelectSingleNode('//authentication/anonymousAuthentication').SetAttribute('enabled','false')
$xml.SelectSingleNode('//authentication/windowsAuthentication').SetAttribute('enabled','true')
$section=$xml.SelectSingleNode('//sectionGroup[@name="system.webServer"]')
if(!$section.SelectSingleNode('section[@name="aspNetCore"]')){
    $node=$xml.CreateElement('section')
    $node.SetAttribute('name','aspNetCore')
    $node.SetAttribute('overrideModeDefault','Allow')
    [void]$section.AppendChild($node)
}
$globalModules=$xml.SelectSingleNode('//globalModules')
if(!$globalModules.SelectSingleNode('add[@name="AspNetCoreModuleV2"]')){
    $node=$xml.CreateElement('add')
    $node.SetAttribute('name','AspNetCoreModuleV2')
    $node.SetAttribute('image',$module)
    [void]$globalModules.AppendChild($node)
}
$modules=$xml.SelectSingleNode('//modules')
if(!$modules.SelectSingleNode('add[@name="AspNetCoreModuleV2"]')){
    $node=$xml.CreateElement('add')
    $node.SetAttribute('name','AspNetCoreModuleV2')
    [void]$modules.AppendChild($node)
}
$xml.Save("$work/applicationhost.config")
$previous=@($env:CodeAssistant__Origin,$env:CodeAssistant__SettingsFile,$env:CodeAssistant__AllowRootRegistration)
function Start-TestSite([int]$attempt) {
    $process=Start-Process $server -ArgumentList ('/config:"'+$work+'\applicationhost.config" /siteid:1 /systray:false') -PassThru -WindowStyle Hidden -RedirectStandardOutput "$work/$attempt.out" -RedirectStandardError "$work/$attempt.err"
    Start-Sleep -Seconds 3
    if($process.HasExited) { throw "IIS Express failed to start. See $work/$attempt.out" }
    return $process
}
function Invoke-TestApi([string]$route,$body=$null) {
    $params=@{Uri="$origin/api/v1/$route";UseBasicParsing=$true;UseDefaultCredentials=$true;WebSession=$session;TimeoutSec=25}
    if ($null -ne $body) {
        $params.Method='POST'
        $params.Headers=@{'X-CSRF'=$csrf}
        $params.Body=$body|ConvertTo-Json -Depth 8 -Compress
        $params.ContentType='application/json'
    }
    try { (Invoke-WebRequest @params).Content | ConvertFrom-Json }
    catch {
        $detail=[regex]::Match($_.ErrorDetails.Message,'HTTP Error [^\r\n<]{1,120}')
        throw "IIS request failed $([int]$_.Exception.Response.StatusCode) $($detail.Value)"
    }
}
try {
    $env:CodeAssistant__Origin=$origin
    $env:CodeAssistant__SettingsFile="$work/settings.json"
    $env:CodeAssistant__AllowRootRegistration='false'
    for ($attempt=1;$attempt -le 2;$attempt++) {
        $p=Start-TestSite $attempt
        try {
            $status=0
            try {$status=(Invoke-WebRequest "$origin/api/v1/workspaces" -UseBasicParsing -TimeoutSec 15).StatusCode}
            catch { if (!$_.Exception.Response) {throw}; $status=[int]$_.Exception.Response.StatusCode }
            if ($status -ne 401) {throw "Expected an anonymous 401, received $status"}
            $session=New-Object Microsoft.PowerShell.Commands.WebRequestSession
            $snapshot=Invoke-TestApi 'workspaces'
            if ($snapshot.repositories[0].id -ne $id) {throw 'Missing grant'}
            $csrf=$snapshot.csrf
            $search=Invoke-TestApi "repos/$id/search" @{text='Quantity'}
            if ($search.matches[0].path -ne 'Report.sql') {throw 'Missing authorized evidence'}
            if ($attempt -eq 1) {
                $chat=Invoke-TestApi 'chats' @{title='';instructions='';items=@(@{repository=$id;kind='turn';text='Fictional inventory'})}
                $review=Invoke-TestApi "repos/$id/proposals" @{path='docs/check.md';text='# Inventory'}
                if (Test-Path "$root/docs/check.md") {throw 'Unexpected write during preview'}
                $receipt=Invoke-TestApi "repos/$id/proposals/$($review.id)/apply" @{digest=$review.digest;key=[guid]::NewGuid().ToString()}
                if ((Get-FileHash "$root/docs/check.md").Hash -ne $receipt.sha256) {throw 'Apply verification failed'}
            } else {
                $saved=Invoke-TestApi "chats/$($chat.id)"
                if ($saved.id -ne $chat.id -or $search.changed -ne 1) {throw 'Protected state was not recovered'}
            }
        } finally {
            if (!$p.HasExited) { Stop-Process -InputObject $p; $p.WaitForExit() }
        }
    }
    Write-Host 'IIS Express passed HTTPS, anonymous denial, Windows login, review, Apply, restart, search and protected chat recovery.'
} finally {
    $env:CodeAssistant__Origin,$env:CodeAssistant__SettingsFile,$env:CodeAssistant__AllowRootRegistration=$previous
}
