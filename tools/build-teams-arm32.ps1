$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\nuTeams\nuTeams.csproj'
$sdkVersion = '10.0.19041.0'
$minimumVersion = [version]'10.0.14393.0'
$releaseTag = if ($env:OSMOSIS_RUNTIME_TAG) { $env:OSMOSIS_RUNTIME_TAG } else { 'runtime-0.1.0.1' }
$releaseBase = "https://github.com/truehenry/osmosis/releases/download/$releaseTag"
$programFilesX86 = ${env:ProgramFiles(x86)}
$sdk = Join-Path $programFilesX86 'Windows Kits\10'
$sdkBin = Join-Path $sdk "bin\$sdkVersion\x64"
$signTool = Join-Path $sdkBin 'signtool.exe'
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.ComponentGroup.UWP.NetCoreAndStandard -property installationPath
if (!$vs) {
    throw 'Visual Studio with the managed UWP workload was not found.'
}
$msBuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
foreach ($tool in @($msBuild, $signTool, (Join-Path $sdkBin 'makeappx.exe'), (Join-Path $sdk "Platforms\UAP\$sdkVersion\Platform.xml"))) {
    if (!(Test-Path -LiteralPath $tool -PathType Leaf)) {
        throw "Required UWP build component missing: $tool"
    }
}
Write-Host "Visual Studio: $vs. Windows SDK: $sdkVersion. Build platform: ARM."

Add-Type -AssemblyName System.IO.Compression.FileSystem
function Read-PackageManifest($archive) {
    $entry = $archive.GetEntry('AppxManifest.xml')
    if (!$entry) { throw 'APPX is missing AppxManifest.xml.' }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
}
function Get-EntryBytes($archive, $name) {
    $entry = $archive.GetEntry($name)
    if (!$entry) { return $null }
    $stream = $entry.Open()
    $memory = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($memory)
        return $memory.ToArray()
    } finally {
        $stream.Dispose()
        $memory.Dispose()
    }
}
function Assert-PeArm($archive, $entryName, $label) {
    $bytes = Get-EntryBytes $archive $entryName
    if (!$bytes) { throw "$label is missing from APPX." }
    if ($bytes.Length -lt 0x40) { throw "$label is too small to be a PE image." }
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
    if ($peOffset -lt 0 -or $peOffset + 6 -gt $bytes.Length) { throw "$label has an invalid PE header." }
    if ([BitConverter]::ToUInt32($bytes, $peOffset) -ne 0x00004550) { throw "$label is not a PE image." }
    $machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
    if ($machine -ne 0x01c4) { throw "$label is not an ARM32 Thumb-2 PE (machine 0x$($machine.ToString('x4')))." }
}
function Get-Sha256($path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# Pinned upstream runtime release from truehenry/osmosis. The runtime framework stays
# signed by OsmosisView Development; nuTeams only consumes it as a framework dependency.
$upstreamAssets = @(
    @{ Name = 'OsmosisView.Runtime.appx'; Sha256 = '4e9bd4b95f5b91bad3ac7328c6d50937857b64eab360d6b6397baafc631ecb3a' },
    @{ Name = 'OsmosisView.cer'; Sha256 = '60514a951e4ad4b795f632c9573c2a6e71dd7041ed8f1d12c5900b9f8265f027' },
    @{ Name = 'Microsoft.VCLibs.ARM.14.00.appx'; Sha256 = '7e332e4d7d5c9432dc6c9ce94ae085b1c3d7babbe59ee35071661456f5da79dd' },
    @{ Name = 'Microsoft.NET.Native.Framework.1.7.appx'; Sha256 = 'fa4d7185897e34ec6bb5e39ee73a151a85d950338eb30369a19ac39861736e17' },
    @{ Name = 'Microsoft.NET.Native.Runtime.1.7.appx'; Sha256 = 'a4327bb0e6765921cd815111312e7fdf006587c48fb91e36b4b7d2e5bbbebe91' }
)
$checksumNames = @{
    'OsmosisView.Runtime.appx' = 'OsmosisView.Runtime.appx'
    'OsmosisView.cer' = 'OsmosisView.cer'
    'Microsoft.VCLibs.ARM.14.00.appx' = 'Microsoft.VCLibs.ARM.14.00.appx'
    'Microsoft.NET.Native.Framework.1.7.appx' = 'Microsoft.NET.Native.Framework.1.7.appx'
    'Microsoft.NET.Native.Runtime.1.7.appx' = 'Microsoft.NET.Native.Runtime.1.7.appx'
}

$buildId = [guid]::NewGuid().ToString('N')
$build = Join-Path ([IO.Path]::GetTempPath()) "noteams-$buildId"
$output = Join-Path $root "artifacts\sideload\$buildId"
$cert = $null
$importedRoots = New-Object System.Collections.Generic.List[string]
$trustStore = 'Cert:\CurrentUser\Root'
if ($env:GITHUB_ACTIONS -eq 'true') {
    # The hosted runner is disposable and its machine store avoids an interactive user trust prompt.
    $trustStore = 'Cert:\LocalMachine\Root'
}
try {
    New-Item -ItemType Directory -Path $build | Out-Null
    $upstream = Join-Path $build 'upstream'
    New-Item -ItemType Directory -Path $upstream | Out-Null
    foreach ($asset in $upstreamAssets) {
        $destination = Join-Path $upstream $asset.Name
        $sourceDir = $env:OSMOSIS_LOCAL_DOWNLOAD
        if ($sourceDir) {
            $candidate = Join-Path $sourceDir $asset.Name
            if (!(Test-Path -LiteralPath $candidate -PathType Leaf)) {
                $nested = Join-Path $sourceDir ("Dependencies\" + $asset.Name)
                if (Test-Path -LiteralPath $nested -PathType Leaf) { $candidate = $nested }
            }
            if (!(Test-Path -LiteralPath $candidate -PathType Leaf)) {
                throw "Local Osmosis asset not found: $candidate"
            }
            Copy-Item -LiteralPath $candidate -Destination $destination -Force
        } else {
            $url = "$releaseBase/$($asset.Name)"
            Write-Host "Downloading $url"
            Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $destination
        }
        $actual = Get-Sha256 $destination
        if ($actual -ne $asset.Sha256) {
            throw "Checksum mismatch for $($asset.Name): expected $($asset.Sha256), got $actual."
        }
    }

    $runtimePath = Join-Path $upstream 'OsmosisView.Runtime.appx'
    $runtimeCertPath = Join-Path $upstream 'OsmosisView.cer'
    $vclibsPath = Join-Path $upstream 'Microsoft.VCLibs.ARM.14.00.appx'
    $netFrameworkPath = Join-Path $upstream 'Microsoft.NET.Native.Framework.1.7.appx'
    $netRuntimePath = Join-Path $upstream 'Microsoft.NET.Native.Runtime.1.7.appx'

    $packages = Join-Path $build 'AppPackages'
    $buildArguments = @(
        '/restore', '/m', '/verbosity:minimal', '/p:Configuration=Release', '/p:Platform=ARM',
        '/p:GenerateAppxPackageOnBuild=true', '/p:UapAppxPackageBuildMode=SideloadOnly',
        '/p:AppxBundle=Never', '/p:AppxPackageSigningEnabled=false', "/p:AppxPackageDir=$packages/"
    )
    & $msBuild $project @buildArguments
    if ($LASTEXITCODE -ne 0) {
        throw "ARM32 UWP build failed with exit code $LASTEXITCODE."
    }

    $allPackages = @(Get-ChildItem -LiteralPath $packages -Recurse -Filter '*.appx' -File)
    $apps = @($allPackages | Where-Object { $_.DirectoryName -notmatch '[\\/]Dependencies([\\/]|$)' })
    if ($apps.Count -ne 1) {
        throw "Expected a single application APPX, found $($apps.Count)."
    }
    $app = $apps[0]

    # ---- validate the application package ----
    $archive = [IO.Compression.ZipFile]::OpenRead($app.FullName)
    try {
        $manifest = Read-PackageManifest $archive
        $identity = $manifest.Package.Identity
        if ($identity.ProcessorArchitecture -ne 'arm') {
            throw "nuTeams package architecture is $($identity.ProcessorArchitecture); expected arm."
        }
        if ($identity.Publisher -ne 'CN=nuTeams Development') {
            throw "nuTeams publisher is $($identity.Publisher); expected CN=nuTeams Development."
        }
        $families = @($manifest.SelectNodes("//*[local-name()='TargetDeviceFamily']"))
        if ($families.Count -ne 1 -or [version]$families[0].GetAttribute('MinVersion') -ne $minimumVersion) {
            throw 'nuTeams manifest does not target Windows.Universal with MinVersion 10.0.14393.0.'
        }
        $requirements = @{}
        foreach ($dependency in $manifest.SelectNodes("//*[local-name()='PackageDependency']")) {
            $requirements[$dependency.GetAttribute('Name')] = $dependency
        }
        foreach ($required in @('Microsoft.VCLibs.140.00', 'Microsoft.NET.Native.Framework.1.7', 'Microsoft.NET.Native.Runtime.1.7', 'OsmosisView.Runtime')) {
            if (!$requirements.ContainsKey($required)) {
                throw "nuTeams manifest is missing PackageDependency $required."
            }
        }
        if ([version]$requirements['Microsoft.VCLibs.140.00'].GetAttribute('MinVersion') -lt [version]'14.0.24123.0') {
            throw 'nuTeams VCLibs dependency floor is lower than the validated 14.0.24123.0.'
        }
        $runtimeRequirement = $requirements['OsmosisView.Runtime']
        if ($runtimeRequirement.GetAttribute('Publisher') -ne 'CN=OsmosisView Development') {
            throw 'nuTeams OsmosisView.Runtime dependency has an unexpected publisher.'
        }
        if ([version]$runtimeRequirement.GetAttribute('MinVersion') -gt [version]'0.1.0.1') {
            throw 'nuTeams requires an OsmosisView.Runtime newer than the pinned release.'
        }
        $executableEntry = $archive.GetEntry([string]$manifest.Package.Applications.Application.Executable)
        if (!$executableEntry) { throw 'Application executable is missing from the nuTeams APPX.' }
        Assert-PeArm $archive ([string]$manifest.Package.Applications.Application.Executable) 'nuTeams executable'
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.ToLowerInvariant()
            if ($name.EndsWith('/webkit.dll') -or $name -eq 'webkit.dll' -or
                $name.EndsWith('/libegl.dll') -or $name -eq 'libegl.dll' -or
                $name.EndsWith('/libglesv2.dll') -or $name -eq 'libglesv2.dll' -or
                $name.EndsWith('/icudt77l.dat') -or $name -eq 'icudt77l.dat' -or
                $name.EndsWith('/cacert.pem') -or $name -eq 'cacert.pem' -or
                $name.EndsWith('/osmosisshim.dll') -or $name -eq 'osmosisshim.dll') {
                throw "nuTeams APPX must not carry a duplicate engine binary: $($entry.FullName)."
            }
        }
    } finally {
        $archive.Dispose()
    }

    # ---- validate the shared Osmosis runtime framework ----
    $runtimeArchive = [IO.Compression.ZipFile]::OpenRead($runtimePath)
    try {
        $runtimeManifest = Read-PackageManifest $runtimeArchive
        $runtimeIdentity = $runtimeManifest.Package.Identity
        if ($runtimeIdentity.Name -ne 'OsmosisView.Runtime' -or $runtimeIdentity.ProcessorArchitecture -ne 'arm') {
            throw 'OsmosisView.Runtime package identity or architecture is unexpected.'
        }
        if ($runtimeIdentity.Publisher -ne 'CN=OsmosisView Development') {
            throw 'OsmosisView.Runtime publisher is unexpected.'
        }
        if ([version]$runtimeIdentity.Version -lt [version]$runtimeRequirement.GetAttribute('MinVersion')) {
            throw 'OsmosisView.Runtime version does not satisfy nuTeams minimum.'
        }
        $runtimeFamilies = @($runtimeManifest.SelectNodes("//*[local-name()='TargetDeviceFamily']"))
        if ($runtimeFamilies.Count -lt 1 -or [version]$runtimeFamilies[0].GetAttribute('MinVersion') -gt $minimumVersion) {
            throw 'OsmosisView.Runtime does not target build 14393.'
        }
        if ($runtimeManifest.SelectNodes("//*[local-name()='PackageDependency']").Count -ne 0) {
            throw 'OsmosisView.Runtime framework must not declare its own PackageDependency.'
        }
        Assert-PeArm $runtimeArchive 'webkit.dll' 'Osmosis webkit.dll'
        foreach ($requiredFile in @('libEGL.dll', 'libGLESv2.dll', 'icudt77l.dat', 'cacert.pem', 'OsmosisShim.dll')) {
            if (!$runtimeArchive.GetEntry($requiredFile)) {
                throw "OsmosisView.Runtime is missing $requiredFile."
            }
        }
    } finally {
        $runtimeArchive.Dispose()
    }

    # ---- validate dependency packages satisfy the manifest ----
    $dependencyFiles = @(
        @{ Name = 'Microsoft.VCLibs.140.00'; File = $vclibsPath },
        @{ Name = 'Microsoft.NET.Native.Framework.1.7'; File = $netFrameworkPath },
        @{ Name = 'Microsoft.NET.Native.Runtime.1.7'; File = $netRuntimePath },
        @{ Name = 'OsmosisView.Runtime'; File = $runtimePath }
    )
    foreach ($dep in $dependencyFiles) {
        $depArchive = [IO.Compression.ZipFile]::OpenRead($dep.File)
        try {
            $depManifest = Read-PackageManifest $depArchive
            $depIdentity = $depManifest.Package.Identity
            $requirement = $requirements[$dep.Name]
            if ($depIdentity.Name -ne $dep.Name) {
                throw "Dependency package $($dep.File) has identity $($depIdentity.Name); expected $($dep.Name)."
            }
            if ($depIdentity.ProcessorArchitecture -ne 'arm') {
                throw "Dependency $($dep.Name) is not ARM."
            }
            if ($depIdentity.Publisher -ne $requirement.GetAttribute('Publisher')) {
                throw "Dependency $($dep.Name) publisher does not match the nuTeams manifest."
            }
            if ([version]$depIdentity.Version -lt [version]$requirement.GetAttribute('MinVersion')) {
                throw "Dependency $($dep.Name) version $($depIdentity.Version) is below required $($requirement.GetAttribute('MinVersion'))."
            }
            $depFamilies = @($depManifest.SelectNodes("//*[local-name()='TargetDeviceFamily']"))
            $mobileFamily = @($depFamilies | Where-Object {
                $_.GetAttribute('Name') -in @('Windows.Universal', 'Windows.Mobile') -and
                [version]$_.GetAttribute('MinVersion') -le $minimumVersion
            })
            if ($depFamilies.Count -gt 0 -and $mobileFamily.Count -eq 0) {
                throw "Dependency $($dep.Name) does not support build 14393."
            }
        } finally {
            $depArchive.Dispose()
        }
    }

    # ---- trust the original Osmosis certificate and verify the framework signature ----
    Write-Host "Importing Osmosis runtime certificate into $trustStore."
    $osmosisRoot = Import-Certificate -FilePath $runtimeCertPath -CertStoreLocation $trustStore
    $importedRoots.Add($osmosisRoot.Thumbprint)
    & $signTool verify /pa /v $runtimePath
    if ($LASTEXITCODE -ne 0) {
        throw "OsmosisView.Runtime signature verification failed with exit code $LASTEXITCODE."
    }

    # ---- sign and verify nuTeams ----
    $staging = Join-Path $build 'sideload'
    $dependencies = Join-Path $staging 'Dependencies'
    New-Item -ItemType Directory -Path $dependencies | Out-Null
    $packagePath = Join-Path $staging 'nuTeams-ARM32.appx'
    Copy-Item -LiteralPath $app.FullName -Destination $packagePath
    Copy-Item -LiteralPath $runtimePath -Destination $dependencies -Force
    Copy-Item -LiteralPath $vclibsPath -Destination $dependencies -Force
    Copy-Item -LiteralPath $netFrameworkPath -Destination $dependencies -Force
    Copy-Item -LiteralPath $netRuntimePath -Destination $dependencies -Force
    Copy-Item -LiteralPath $runtimeCertPath -Destination (Join-Path $staging 'OsmosisView.cer') -Force

    Write-Host 'ARM32 package and framework dependencies validated. Signing nuTeams.'
    $certificateParameters = @{
        Type = 'Custom'
        Subject = $manifest.Package.Identity.Publisher
        KeyUsage = 'DigitalSignature'
        KeyExportPolicy = 'NonExportable'
        KeyAlgorithm = 'RSA'
        KeyLength = 2048
        HashAlgorithm = 'SHA256'
        CertStoreLocation = 'Cert:\CurrentUser\My'
        TextExtension = @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    }
    $cert = New-SelfSignedCertificate @certificateParameters
    $certificatePath = Join-Path $staging 'nuTeams-Development.cer'
    Export-Certificate -Cert $cert -FilePath $certificatePath | Out-Null
    & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint $packagePath
    if ($LASTEXITCODE -ne 0) {
        throw "nuTeams APPX signing failed with exit code $LASTEXITCODE."
    }
    Write-Host "Verifying the nuTeams APPX signature using $trustStore."
    $teamsRoot = Import-Certificate -FilePath $certificatePath -CertStoreLocation $trustStore
    $importedRoots.Add($teamsRoot.Thumbprint)
    & $signTool verify /pa /v $packagePath
    if ($LASTEXITCODE -ne 0) {
        throw "nuTeams APPX signature verification failed with exit code $LASTEXITCODE."
    }

    $installText = @'
nuTeams for Windows Phone 10 (ARM32, build 14393 or newer)
Teams chat, channels, assignments and calendar in a native shell (spike build).

This ZIP is install-only. It contains the signed nuTeams APPX, the shared OsmosisView.Runtime
framework APPX, the required Microsoft runtime dependency APPXs, the two signing
certificates, and these instructions.

1. Transfer this ZIP to the phone or to a Windows PC connected to the phone, then
   extract it.
2. Enable sideloading on the phone:
   Settings > Update & security > For developers > Developer mode (or Sideload apps).
3. Install the certificates:
   - Tap/Open OsmosisView.cer and install it as a trusted certificate.
   - Tap/Open nuTeams-Development.cer and install it as a trusted certificate.
   If Windows Phone does not install a .cer by tapping, copy it to the phone and use
   File Explorer, or install it through Windows Device Portal / an MDM certificate step.
4. Install the four dependency packages in Dependencies\ first:
   - Microsoft.VCLibs.ARM.14.00.appx
   - Microsoft.NET.Native.Framework.1.7.appx
   - Microsoft.NET.Native.Runtime.1.7.appx
   - OsmosisView.Runtime.appx
5. Install nuTeams-ARM32.appx.
6. Launch nuTeams from the app list or its pinned Start tile.

Windows Device Portal (recommended on build 14393):
- On the phone, open Settings > Update & security > For developers and enable
  Device discovery / Device Portal, then note the phone's IP address and port.
- From a PC browser, open https://<phone-ip>:50443 and sign in with the phone's
  device portal credentials.
- Use Apps > Install App (or App Deployment) to upload each dependency APPX in step 4,
  then nuTeams-ARM32.appx. Use the certificate management page if needed to trust the two
  certificates before installing.
- Alternatively use WinAppDeployCmd.exe from the Windows SDK over USB/Wi-Fi.

Notes:
- Keep all four Dependencies\*.appx files together with nuTeams-ARM32.appx. The shared
  OsmosisView.Runtime framework is required and must not be replaced with a copy of
  the engine inside nuTeams.
- The first launch loads teams.microsoft.com (work or school account) through the Osmosis WebKit runtime.
- A second browser window is not possible on this phone; sign-in and pop-out links open in the main view.
- Calls, meetings, media playback, notifications/push and passkeys are out of scope for this build.
- If a certificate shows as expired later, obtain a newer signed nuTeams build.
'@
    Set-Content -LiteralPath (Join-Path $staging 'INSTALL.txt') -Value $installText -Encoding UTF8

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $zipPath = Join-Path $output 'nuTeams-Phone-ARM32.zip'
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    # Build the archive manually so every entry uses forward-slash separators.
    $zipArchive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $stagingRoot = (Resolve-Path -LiteralPath $staging).Path.TrimEnd('\')
        foreach ($file in Get-ChildItem -LiteralPath $staging -Recurse -File) {
            $relative = $file.FullName.Substring($stagingRoot.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zipArchive, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $zipArchive.Dispose()
    }

    # Verify the install-only archive contains exactly the expected install files.
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entries = @($zip.Entries | ForEach-Object { $_.FullName })
        foreach ($entryName in $entries) {
            if ($entryName.Contains('\')) {
                throw "Install ZIP entry uses a backslash separator: $entryName"
            }
        }
        $expected = @(
            'nuTeams-ARM32.appx', 'nuTeams-Development.cer', 'OsmosisView.cer', 'INSTALL.txt',
            'Dependencies/OsmosisView.Runtime.appx',
            'Dependencies/Microsoft.VCLibs.ARM.14.00.appx',
            'Dependencies/Microsoft.NET.Native.Framework.1.7.appx',
            'Dependencies/Microsoft.NET.Native.Runtime.1.7.appx'
        )
        foreach ($required in $expected) {
            if ($entries -notcontains $required) {
                throw "Install ZIP is missing $required."
            }
        }
        foreach ($entry in $entries) {
            if ($entry -match '\.(cs|xaml|csproj|sln|ps1|yml|yaml|pdb|pri)$' -or $entry -match '(^|/)src/' -or $entry -match 'source') {
                throw "Install ZIP must not contain source or development assets: $entry"
            }
        }
    } finally {
        $zip.Dispose()
    }
    Write-Host "SHA256 $((Get-Sha256 $zipPath))  $zipPath"
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "artifact_path=$zipPath" -Encoding UTF8
    }
    Write-Host "Verified install-only ARM32 package: $zipPath"
} finally {
    foreach ($thumbprint in $importedRoots) {
        try { Remove-Item -LiteralPath "$trustStore\$thumbprint" -ErrorAction SilentlyContinue } catch { }
    }
    if ($cert) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $build) { Remove-Item -LiteralPath $build -Recurse -Force }
}
