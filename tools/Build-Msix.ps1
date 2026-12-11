[CmdletBinding()]
param(
    [ValidateSet('Local','Store')][string]$Channel = 'Local',
    [string]$IdentityName,
    [string]$Publisher,
    [string]$PublisherDisplayName,
    [ValidatePattern('^\d+\.\d+\.\d+\.0$')][string]$Version = '0.5.0.0',
    [ValidateSet('x64','arm64')][string]$Architecture = 'x64',
    [ValidatePattern('^[a-fA-F0-9]{40}$')][string]$SigningThumbprint,
    [string]$WindowsSdkBin,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/msix')
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ($Channel -eq 'Store') {
    if (!$IdentityName -or !$Publisher -or !$PublisherDisplayName) {
        throw 'Store packaging requires IdentityName, Publisher and PublisherDisplayName from Partner Center.'
    }
    if ($IdentityName -eq 'FluentInk.Dev' -or $Publisher -eq 'CN=FluentInk Development') {
        throw 'Use the reserved Store package identity and publisher for the Store channel.'
    }
    if ($SigningThumbprint) { throw 'Upload the Store package for Microsoft Store signing.' }
} else {
    if (!$IdentityName) { $IdentityName = 'FluentInk.Dev' }
    if (!$Publisher) { $Publisher = 'CN=FluentInk Development' }
    if (!$PublisherDisplayName) { $PublisherDisplayName = 'FluentInk Development' }
}
if ($IdentityName -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]{2,49}$') { throw 'Invalid package identity.' }

if (!$WindowsSdkBin) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $sdk = Get-ChildItem $kits -Directory | Where-Object {
        Test-Path (Join-Path $_.FullName 'x64/makeappx.exe')
    } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$sdk) { throw 'MakeAppx.exe was not found. Install the Windows SDK or set WindowsSdkBin.' }
    $WindowsSdkBin = Join-Path $sdk.FullName 'x64'
}
$makeAppx = Join-Path $WindowsSdkBin 'makeappx.exe'
$signTool = Join-Path $WindowsSdkBin 'signtool.exe'
if ($SigningThumbprint) {
    $signer = Get-Item -LiteralPath "Cert:\CurrentUser\My\$SigningThumbprint"
    if ($signer.Subject -cne $Publisher -or !$signer.HasPrivateKey) {
        throw 'The signing certificate needs a private key and a Subject matching Publisher.'
    }
}
$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$baseName = "${IdentityName}_${Version}_${Architecture}"
$layoutRoot = Join-Path $output '.layout'
$layout = Join-Path $layoutRoot ("${baseName}-" + [guid]::NewGuid().ToString('N'))

# Publish into a fresh directory so previous runtime files cannot enter a new package.
dotnet publish (Join-Path $repo 'FluentInk.UI/FluentInk.UI.csproj') -c Release -r "win-$Architecture" --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $layout
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $repo 'packaging/Assets') -Destination $layout -Recurse
[xml]$manifest = Get-Content -LiteralPath (Join-Path $repo 'packaging/AppxManifest.xml') -Raw
$manifest.Package.Identity.Name = $IdentityName
$manifest.Package.Identity.Publisher = $Publisher
$manifest.Package.Identity.Version = $Version
$manifest.Package.Identity.ProcessorArchitecture = $Architecture
$manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
$manifestPath = Join-Path $layout 'AppxManifest.xml'
$manifest.Save($manifestPath)

$package = Join-Path $output "$baseName.msix"
# Commit the output only after packaging and optional signing succeed.
$tempPackage = Join-Path $output ("$baseName-" + [guid]::NewGuid().ToString('N') + '.msix')
$packLog = Join-Path $output "$baseName.makeappx.log"
try {
    & $makeAppx pack /d $layout /p $tempPackage /h SHA256 > $packLog
    if ($LASTEXITCODE) {
        Get-Content -LiteralPath $packLog -Tail 16 | Write-Host
        throw "MakeAppx failed ($LASTEXITCODE). See $packLog."
    }
    if ($SigningThumbprint) {
        & $signTool sign /fd SHA256 /sha1 $SigningThumbprint $tempPackage
        if ($LASTEXITCODE) { throw "SignTool failed ($LASTEXITCODE)." }
    }
    Move-Item -LiteralPath $tempPackage -Destination $package -Force
} finally {
    if (Test-Path -LiteralPath $tempPackage) { Remove-Item -LiteralPath $tempPackage }
}
[pscustomobject]@{ Channel = $Channel; Package = $package; Manifest = $manifestPath; Signed = [bool]$SigningThumbprint }
