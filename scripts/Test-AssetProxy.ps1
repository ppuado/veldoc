# Offline policy checks using fictional proxy settings.
$Model='QwenCoder7B'
$AssetRoot=$null
$All=$false
. "$PSScriptRoot/Assets.ps1"
$url=[uri]'https://assets.example/model'
$proxy=[Net.WebProxy]::new('http://proxy.example:8080')
# The Windows resolver can report IsBypassed=false and still return no endpoint.
Add-Type -TypeDefinition @'
using System;
using System.Net;
public sealed class VeldocProxyFixture : IWebProxy {
    public ICredentials Credentials {get;set;}
    public Uri Endpoint {get;set;}
    public bool IsBypassed(Uri target) => false;
    public Uri GetProxy(Uri target) => Endpoint;
}
'@
function Test-AssetRoute($resolver,[uri]$target,[bool]$expected) {
    $handler=New-AssetHandler $resolver $target
    try {
        if($handler.UseProxy -ne $expected -or $handler.AllowAutoRedirect){throw "Wrong route for $target"}
        if($expected){
            if($handler.Proxy.GetProxy($target) -ne $proxy.Address -or !$handler.Proxy.Credentials){throw 'Wrong proxy'}
        } elseif($handler.Proxy -or $handler.UseDefaultCredentials){throw 'Direct request inherited credentials or proxy'}
    } finally {$handler.Dispose()}
}
Test-AssetRoute $null $url $false
$fixture=[VeldocProxyFixture]::new()
Test-AssetRoute $fixture $url $false
$fixture.Endpoint=$url
Test-AssetRoute $fixture $url $false
$fixture.Endpoint=[uri]'ftp://proxy.example'
try {Resolve-AssetProxy $fixture $url | Out-Null;throw 'Unsupported proxy silently bypassed.'}
catch {if($_.Exception.Message -notmatch 'Unsupported Windows proxy'){throw}}
foreach ($ProxyUri in @([uri]'ftp://proxy.example',[uri]'http://user@proxy.example',[uri]'http://proxy.example/path')) {
    try {Request-WindowsAsset $url $null 0 | Out-Null; throw 'Invalid explicit proxy accepted.'}
    catch {if ($_.Exception.Message -notmatch 'Use a proxy endpoint'){throw}}
}
Test-AssetRoute $proxy $url $true
$proxy.BypassList=@('assets\.example')
Test-AssetRoute $proxy $url $false
Test-AssetRoute $proxy 'https://redirect.example/model' $true
foreach ($resolver in @($null,$proxy)) {
    try {Resolve-AssetProxy $resolver ([uri]'http://redirect.example/model') | Out-Null;throw 'Insecure redirect accepted'}
    catch {if ($_.Exception.Message -notmatch 'non-HTTPS'){throw}}
}
Write-Host 'Automatic proxy, DIRECT, bypass, redirect and invalid endpoint tests passed offline.'
