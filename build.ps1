param([switch]$PublicBuild, [switch]$ReuseTask, [version]$PackageVersion)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$folder = if ($PublicBuild) { 'public' } else { 'package' }
$out = "$PSScriptRoot\out\$folder"
$msix = if ($PublicBuild) { 'out\PrintToSvg-public.msix' } else { 'out\PrintToSvg.msix' }
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$sdk = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.26100.0\x64"
New-Item -ItemType Directory -Force $out | Out-Null
if ($ReuseTask -and ($PublicBuild -or !(Test-Path "$out\Task.dll"))) { throw "ReuseTask requires an existing development package" }
if (!$ReuseTask) {
cmd.exe /d /c "call `"$vs\Common7\Tools\VsDevCmd.bat`" -arch=x64 -host_arch=x64 -no_logo && cl /nologo /std:c++20 /EHsc /O2 /MT /LD /Foout\Task.obj Printer\Task.cpp windowsapp.lib ole32.lib /link /OUT:out\$folder\Task.dll /IMPLIB:out\Task.lib"
if ($LASTEXITCODE) { throw 'Task build failed' }
}
dotnet publish App --artifacts-path "out/build-$folder" -c Release -o $out -p:DebugType=None
if ($LASTEXITCODE) { throw 'App build failed' }
[xml]$manifest = Get-Content -Raw Printer/AppxManifest.xml
if ($PackageVersion) {
    if (!$PublicBuild -or $PackageVersion.Revision -lt 0) { throw 'PackageVersion needs -PublicBuild and four version components' }
    $manifest.Package.Identity.SetAttribute('Version', $PackageVersion.ToString(4))
}
$manifest.Save("$out\AppxManifest.xml")
Add-Type -AssemblyName System.Drawing
# Square44x44Logo is a logical resource. Start pins and the app list request
# different physical pixel sizes, even on the same display.
$icons = @{Icon=44;Logo=50;Tile=150}
foreach ($scale in 125,150,200,400) {
    $icons["Icon.scale-$scale"] = 44 * $scale / 100
}
foreach ($size in 16,20,24,30,32,36,40,48,60,64,72,80,96,256) {
    foreach ($variant in '', '_altform-unplated', '_altform-lightunplated') {
        $icons["Icon.targetsize-$size$variant"] = $size
    }
}
$source = [Drawing.Image]::FromFile("$PSScriptRoot\App\Assets\icon.png")
try {
    foreach ($entry in $icons.GetEnumerator()) {
        $n = [int]$entry.Value
        $bitmap = [Drawing.Bitmap]::new($n,$n)
        $g = [Drawing.Graphics]::FromImage($bitmap)
        try {
            $g.InterpolationMode = 'HighQualityBicubic'
            $g.PixelOffsetMode = 'HighQuality'
            $g.DrawImage($source, 0, 0, $n, $n)
            $bitmap.Save("$out\$($entry.Key).png",[Drawing.Imaging.ImageFormat]::Png)
        } finally {
            $g.Dispose()
            $bitmap.Dispose()
        }
    }
} finally { $source.Dispose() }
$sizes = [ordered]@{ISOA4='210000,297000';ISOA3='297000,420000';ISOA2='420000,594000';ISOA1='594000,841000';ISOA0='841000,1189000';ISOA5='148000,210000';NorthAmericaLetter='215900,279400'}
$options = foreach ($key in $sizes.Keys) {
    $w,$h = $sizes[$key].Split(',')
    $default = ($key -eq 'ISOA4').ToString().ToLowerInvariant()
@"
<k:$key f:psftype="Option" f:default="$default">
 <k:MediaSizeWidth f:psftype="ScoredProperty" xsi:type="xsd:integer">$w</k:MediaSizeWidth>
 <k:MediaSizeHeight f:psftype="ScoredProperty" xsi:type="xsd:integer">$h</k:MediaSizeHeight>
 <v:PortraitImageableSize f:psftype="Property" xsi:type="f:ImageableAreaType">0,0,$w,$h</v:PortraitImageableSize>
</k:$key>
"@
}
@"
<f:PrintDeviceCapabilities xmlns:f="http://schemas.microsoft.com/windows/2013/12/printing/printschemaframework2"
 xmlns:k="http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords"
 xmlns:v="http://schemas.microsoft.com/windows/2013/12/printing/printschemakeywordsv12"
 xmlns:s="urn:print-to-svg" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
 <k:PageMediaSize f:psftype="Feature">$options</k:PageMediaSize>
 <k:PageOrientation f:psftype="Feature"><k:Portrait f:psftype="Option" f:default="true"/><k:Landscape f:psftype="Option"/></k:PageOrientation>
 <k:PageResolution f:psftype="Feature"><s:Dpi600 f:psftype="Option" f:default="true">
 <k:ResolutionX f:psftype="ScoredProperty" xsi:type="xsd:integer">600</k:ResolutionX>
 <k:ResolutionY f:psftype="ScoredProperty" xsi:type="xsd:integer">600</k:ResolutionY>
 </s:Dpi600></k:PageResolution>
 <k:PageOutputColor f:psftype="Feature"><k:Color f:psftype="Option" f:default="true">
 <k:DeviceBitsPerPixel f:psftype="ScoredProperty" xsi:type="xsd:integer">24</k:DeviceBitsPerPixel>
 <k:DriverBitsPerPixel f:psftype="ScoredProperty" xsi:type="xsd:integer">24</k:DriverBitsPerPixel>
 </k:Color></k:PageOutputColor>
</f:PrintDeviceCapabilities>
"@ | Set-Content "$out\Printer.xml" -Encoding utf8
New-Item -ItemType Directory -Force "$out\Config" | Out-Null
Copy-Item "$out\Printer.xml" "$out\Config\Printer.pdc"
foreach ($language in 'en-US','zh-CN') {
    New-Item -Force -ItemType Directory "$out\Strings\$language" | Out-Null
    '<root><data name="PrinterName" xml:space="preserve"><value>Print to SVG</value></data></root>' | Set-Content "$out\Strings\$language\Resources.resw"
}
& "$sdk\makepri.exe" createconfig /cf out/priconfig.xml /dq en-US /o | Out-Null
if ($LASTEXITCODE) { throw 'Resource configuration failed' }
# Ship a standalone MSIX with all languages, without separate resource packs.
[xml]$pri = Get-Content -Raw out/priconfig.xml
$null = $pri.resources.RemoveChild($pri.resources.packaging)
$pri.Save("$PSScriptRoot\out\priconfig.xml")
& "$sdk\makepri.exe" new /pr $out /cf out/priconfig.xml /of "$out\resources.pri" /o | Out-Null
if ($LASTEXITCODE) { throw 'Resource indexing failed' }
& "$sdk\makeappx.exe" pack /d $out /p $msix /o
if ($LASTEXITCODE) { throw 'Packaging failed' }
