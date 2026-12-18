param([string]$Model='Phi4Mini')
$ErrorActionPreference = 'Stop'
$bridge = Join-Path $PSScriptRoot 'bin/Bridge.dll'
$sample = (Resolve-Path (Join-Path $PSScriptRoot '../Sample/Inventory')).Path
function Invoke-AssistantBridge($path, $body = $null) {
    $method = if ($null -eq $body) { 'GET' } else { 'POST' }
    $request = @{method=$method;path=$path;body=$body} | ConvertTo-Json -Compress -Depth 10
    $response = $request | dotnet $bridge
    if ($LASTEXITCODE) { throw "Bridge $method failed with exit code $LASTEXITCODE and HTTP status $response" }
    $response | ConvertFrom-Json
}
$root = Invoke-AssistantBridge 'workspaces/match' @($sample)
$base = "repos/$($root.id)"
$tree = Invoke-AssistantBridge "$base/tree"
$sql = $tree.entries | Where-Object path -eq 'Report.sql'
$doc = $tree.entries | Where-Object path -eq 'docs/overview.md'
if (!$sql.id -or !$doc.id) { throw 'Missing Inventory files' }
$context = @{instructions='';selection=@{language=$Model;provider='cpu'}}
$reply = Invoke-AssistantBridge "$base/chat" @{text='What quantity does the report return? Answer in digits.';files=@($sql.id);history=@();context=$context}
if ($reply.answer -notmatch '\b8\b' -or $reply.sources -notcontains 'Report.sql') { throw 'Unexpected SQL answer or source' }
Write-Host 'The local model returned the expected quantity and source.'
$prompt = 'Edit docs/overview.md to add a usage example.'
$route = Invoke-AssistantBridge "$base/chat" @{text=$prompt;files=@();history=@();context=$context}
if ($route.editDocumentId -ne $doc.id) { throw 'Incorrect edit destination' }
$data = Invoke-AssistantBridge "$base/markdown/$($doc.id)"
if ($data.existing.id -ne $doc.id) { throw 'Missing existing Markdown' }
$endpoint = "$base/documentation"
if ($data.target) { $endpoint += "/$($data.target.file)" }
$draft = Invoke-AssistantBridge $endpoint @{instructions=$prompt;documentId=$doc.id;markdown=$data.existing.text;context=$context}
if (!$draft.text.Trim()) { throw 'Missing draft' }
$check = Invoke-AssistantBridge "$base/markdown/$($doc.id)"
if ($check.existing.version -ne $data.existing.version) { throw 'Inventory overview changed during the test' }
Write-Host 'The edit request produced a draft and the saved version is unchanged.'
