param([switch]$Inference,[ValidateRange(1024,65535)][int]$Port=7143,[string]$Model='Phi4Mini')
$ErrorActionPreference='Stop'
$url="https://localhost:$Port"
$api="$url/api/v1"
$web=Invoke-WebRequest "$url/" -UseBasicParsing -UseDefaultCredentials -MaximumRedirection 0 -TimeoutSec 15
if ($web.Content -notmatch 'CodeAssistant') {throw 'Unexpected site on this port.'}
$auth=@{UseDefaultCredentials=$true;MaximumRedirection=0;TimeoutSec=30}
$session=Invoke-RestMethod "$api/workspaces" @auth -SessionVariable cookies
if (!$session.csrf) {throw 'Missing authenticated session.'}
$models=Invoke-RestMethod "$api/models" @auth
$cpu=@($models.models | Where-Object {$_.installed -and $_.enabled -and $_.model.purpose -eq 'server'})
Write-Host "Authenticated site $url returned HTTP $($web.StatusCode). Registered roots: $(@($session.repositories).Count)"
Write-Host "Available CPU models: $($cpu.model.id -join ', ')"
if (!$cpu.Count){Write-Warning 'No server model available. Check the staged assets and restart.'}
if (!$Inference){return}
if ($Model -notin $cpu.model.id) {throw "Stage $Model before this test."}
$Model=($cpu | Where-Object {$_.model.id -eq $Model}).model.id
$sample=(Resolve-Path "$PSScriptRoot/../Sample/Inventory").Path
$auth.WebSession=$cookies
$auth.Headers=@{'X-CSRF'=$session.csrf}
$auth.ContentType='application/json'
$auth.TimeoutSec=300
$match=Invoke-RestMethod "$api/workspaces/match" @auth -Method Post -Body (ConvertTo-Json -InputObject @($sample) -Compress)
$repo="$api/repos/$($match.id)"
$tree=Invoke-RestMethod "$repo/tree" @auth
$sql=$tree.entries | Where-Object path -eq 'Report.sql'
if (!$sql.id){throw 'Sample Report.sql missing.'}
$body=@{text='What quantity does the report return? Answer in digits.';files=@($sql.id);history=@()
    context=@{instructions='';selection=@{language=$Model;provider='cpu'}}} | ConvertTo-Json -Depth 6
$result=Invoke-RestMethod "$repo/chat" @auth -Method Post -Body $body
if ($result.answer -notmatch '\b8\b' -or 'Report.sql' -notin $result.sources){throw 'Unexpected result. Check the sample and selected model.'}
Write-Host "$Model CPU returned the expected quantity and citation."
