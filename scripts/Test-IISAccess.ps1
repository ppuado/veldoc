# Run separately in each Windows user's session against the approved HTTPS site.
[CmdletBinding(DefaultParameterSetName='Allowed')]
param(
    [Parameter(Mandatory)][uri]$Origin,
    [Parameter(Mandatory,ParameterSetName='Allowed')][string[]]$ExpectedRoots,
    [Parameter(Mandatory,ParameterSetName='Denied')][switch]$ExpectDenied,
    [Parameter(ParameterSetName='Allowed')][guid]$OtherChat
)
$ErrorActionPreference='Stop'
if ($Origin.Scheme -ne 'https' -or $Origin.HostNameType -ne 'Dns' -or $Origin.UserInfo -or
    $Origin.PathAndQuery -ne '/' -or $Origin.Fragment) {throw 'Use the approved HTTPS DNS origin.'}
Add-Type -AssemblyName System.Net.Http
$handler=[Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect=$false
$handler.UseProxy=$false
$handler.UseDefaultCredentials=$true
$http=[Net.Http.HttpClient]::new($handler)
$http.BaseAddress=[uri]::new($Origin,'/api/v1/')
try {
    $response=$http.GetAsync('workspaces').GetAwaiter().GetResult()
    if ($ExpectDenied) {
        if ([int]$response.StatusCode -notin 401,403) {throw 'The unlisted account was not denied.'}
        Write-Output 'The unlisted Windows account was denied.'
        return
    }
    if (!$response.IsSuccessStatusCode) {throw 'The configured user could not authenticate.'}
    $state=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    $actual=@($state.repositories | ForEach-Object {$_.id})
    if ($actual.Count -ne $ExpectedRoots.Count -or (Compare-Object $actual $ExpectedRoots)) {throw 'Unexpected account grants'}
    if ($OtherChat) {
        $result=$http.GetAsync("chats/$OtherChat").GetAwaiter().GetResult()
        if ([int]$result.StatusCode -ne 404) {throw 'Expected an inaccessible chat to return 404.'}
    }
    Write-Output 'Account grants and requested isolation checks passed.'
} finally { $http.Dispose() }
