param([Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference = 'Stop'
$version = & "$PSScriptRoot/Version.ps1" -Tag $Tag
$root = Split-Path $PSScriptRoot
$package = "$root/out/PrintToSvg-public.msix"
$cer = "$PSScriptRoot/PrintToSvg.cer"
$sdk = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits/10/bin/10.0.26100.0/x64'
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry('AppxManifest.xml').Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally { $zip.Dispose() }
if ($manifest.Package.Identity.Version -ne $version) { throw "Expected MSIX version $version" }
if (!$env:MSIX_PFX_BASE64 -or !$env:MSIX_PFX_PASSWORD) { throw 'Configure MSIX_PFX_BASE64 and MSIX_PFX_PASSWORD.' }
$expected = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)
$bytes = [Convert]::FromBase64String($env:MSIX_PFX_BASE64)
$password = $env:MSIX_PFX_PASSWORD
$env:MSIX_PFX_BASE64 = $env:MSIX_PFX_PASSWORD = $null
$key = [Security.Cryptography.X509Certificates.X509Certificate2]::new($bytes, $password,
    [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
if (!$key.HasPrivateKey -or $key.Thumbprint -ne $expected.Thumbprint -or
    $key.Subject -cne $manifest.Package.Identity.Publisher -or $key.NotAfter -lt (Get-Date)) {
    throw 'Invalid or expired key, or mismatched publisher/certificate.'
}
$dir = [IO.Directory]::CreateTempSubdirectory('PrintToSvg-sign-')
$pfx = Join-Path $dir.FullName 'sign.pfx'
$dest = "$root/out/release"
New-Item -ItemType Directory -Force $dest | Out-Null
$name = "PrintToSvg-$Tag-x64.msix"
try {
    [IO.File]::WriteAllBytes($pfx, $bytes)
    Copy-Item -LiteralPath $package -Destination "$dest/$name" -Force
    & "$sdk/signtool.exe" sign /fd SHA256 /f $pfx /p $password "$dest/$name"
    if ($LASTEXITCODE) { throw 'MSIX signing failed' }
} finally {
    $key.Dispose()
    $password = $null
    [Array]::Clear($bytes, 0, $bytes.Length)
    if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
    $dir.Delete()
}
# Verify the embedded signature against the pinned public certificate without
# changing the runner's trust store. MSIX prefixes its CMS data with PKCX.
$signed = [IO.Compression.ZipFile]::OpenRead("$dest/$name")
try {
    $stream = $signed.GetEntry('AppxSignature.p7x').Open()
    $buffer = [IO.MemoryStream]::new()
    try { $stream.CopyTo($buffer); $signature = $buffer.ToArray() }
    finally { $stream.Dispose(); $buffer.Dispose() }
} finally { $signed.Dispose() }
if ([Text.Encoding]::ASCII.GetString($signature, 0, 4) -cne 'PKCX') { throw 'Invalid MSIX signature header' }
$cms = [Security.Cryptography.Pkcs.SignedCms]::new()
$cms.Decode([byte[]]$signature[4..($signature.Length - 1)])
$cms.CheckSignature($true)
if ($cms.SignerInfos.Count -ne 1 -or
    $cms.SignerInfos[0].Certificate.GetCertHashString('SHA256') -ne $expected.GetCertHashString('SHA256')) {
    throw 'Unexpected signing certificate'
}
Copy-Item -LiteralPath $cer -Destination "$dest/PrintToSvg.cer" -Force
