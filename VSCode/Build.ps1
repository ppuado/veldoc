param([switch]$NoRestore)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $PSScriptRoot 'bin'
$restoreArgs=@(if($NoRestore){'--no-restore'})
dotnet publish "$PSScriptRoot/Bridge/Bridge.csproj" -c Release -o $bin @restoreArgs
if ($LASTEXITCODE) { throw 'Bridge publish failed' }
$meta = Get-Content -LiteralPath "$PSScriptRoot/package.json" -Raw | ConvertFrom-Json
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
<Metadata>
<Identity Language="en-US" Id="$($meta.name)" Version="$($meta.version)" Publisher="$($meta.publisher)" />
<DisplayName>$($meta.displayName)</DisplayName>
<Description xml:space="preserve">$($meta.description)</Description>
<Properties><Property Id="Microsoft.VisualStudio.Code.Engine" Value="$($meta.engines.vscode)" />
<Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="ui" /></Properties>
</Metadata>
<Installation><InstallationTarget Id="Microsoft.VisualStudio.Code"/></Installation>
<Dependencies/>
<Assets><Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true"/></Assets>
</PackageManifest>
"@
$types = @'
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
<Default Extension="vsixmanifest" ContentType="text/xml"/>
<Default Extension="json" ContentType="application/json"/>
<Default Extension="js" ContentType="application/javascript"/>
<Default Extension="html" ContentType="text/html"/>
<Default Extension="svg" ContentType="image/svg+xml"/>
<Default Extension="dll" ContentType="application/octet-stream"/>
<Default Extension="txt" ContentType="text/plain"/>
</Types>
'@
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$out = Join-Path $bin "CodeAssistant-$($meta.version).vsix"
$stream = [IO.File]::Create($out)
try {
    $zip = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
    foreach ($item in @{'extension.vsixmanifest'=$manifest;'[Content_Types].xml'=$types}.GetEnumerator()) {
        $writer = [IO.StreamWriter]::new($zip.CreateEntry($item.Key).Open())
        try { $writer.Write($item.Value) } finally { $writer.Dispose() }
    }
    foreach ($file in 'package.json','extension.js','service.js','speech.js','panel.html','icon.svg','bin/Bridge.dll','bin/Bridge.deps.json','bin/Bridge.runtimeconfig.json',
        'bin/Microsoft.ML.OnnxRuntime.dll','bin/onnxruntime.dll','bin/onnxruntime_providers_shared.dll','bin/System.Numerics.Tensors.dll',
        'bin/ONNX-LICENSE.txt','bin/ONNX-ThirdPartyNotices.txt') {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $PSScriptRoot $file),"extension/$file") | Out-Null
    }
} finally {
    if ($zip) { $zip.Dispose() }
    $stream.Dispose()
}
Write-Output $out
