# Foreground source checkout. Omit both parameters for localhost only.
param(
    [string]$DnsName,
    [string]$Thumbprint,
    [switch]$BrowserInference
)
$ErrorActionPreference='Stop'
$options=@('--CodeAssistant:Origin=https://localhost:7143','--AllowedHosts=localhost')
if ($DnsName -or $Thumbprint) {
    if ([uri]::CheckHostName($DnsName) -ne 'Dns' -or $DnsName -eq 'localhost') {
        throw 'Supply the network DNS name without https://, port or path.'
    }
    $Thumbprint=$Thumbprint -replace '\s',''
    if ($Thumbprint -notmatch '^[0-9a-fA-F]{40}$') {throw 'Supply the certificate Thumbprint from LocalMachine\My.'}
    $cert=Get-Item -LiteralPath "Cert:\LocalMachine\My\$Thumbprint"
    if (!$cert.HasPrivateKey -or !$cert.MatchesHostname($DnsName,$true,$false) -or !$cert.Verify()) {
        throw 'Check the certificate DNS SAN, private key, dates and trusted chain.'
    }
    $settings=Join-Path $env:LOCALAPPDATA 'CodeAssistant\settings.json'
    if (!(Test-Path -LiteralPath $settings -PathType Leaf)) {throw 'Run Setup.ps1 or Register-Repository.ps1 first.'}
    $options=@("--CodeAssistant:Origin=https://${DnsName}:7144","--AllowedHosts=localhost;$DnsName",
        "--CodeAssistant:SettingsFile=$settings","--CodeAssistant:CertificateThumbprint=$Thumbprint",
        '--CodeAssistant:AlsoListenLocalhost=true','--CodeAssistant:AllowRootRegistration=false')
    Write-Host "Laptop URL https://${DnsName}:7144/"
}
if ($BrowserInference) {$options+='--CodeAssistant:AllowBrowserInference=true'}
if ($env:CODEASSISTANT_PORT -and $env:CODEASSISTANT_PORT -ne '7143') {throw 'Clear CODEASSISTANT_PORT for this launcher.'}
Write-Host 'VM URL https://localhost:7143/   Stop with Ctrl+C'
if(Test-Path -LiteralPath "$PSScriptRoot/../Web/Web.csproj"){
    dotnet run --project "$PSScriptRoot/../Web/Web.csproj" --no-launch-profile --no-restore -- @options
} else {
    Push-Location -LiteralPath "$PSScriptRoot/../Server"
    try { dotnet Web.dll @options } finally { Pop-Location }
}
if ($LASTEXITCODE) {throw 'Kestrel failed. Check package restore, certificates and ports 7143/7144.'}
