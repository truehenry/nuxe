$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\nuXe\nuXe.csproj'
$sdkVersion = '10.0.19041.0'
$minimumVersion = [version]'10.0.14393.0'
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

$buildId = [guid]::NewGuid().ToString('N')
$build = Join-Path ([IO.Path]::GetTempPath()) "nuxe-$buildId"
$output = Join-Path $root "artifacts\sideload\$buildId"
$cert = $null
$trustedRoot = $null
$trustStore = 'Cert:\CurrentUser\Root'
if ($env:GITHUB_ACTIONS -eq 'true') {
    # The hosted runner is disposable and its machine store avoids an interactive user trust prompt.
    $trustStore = 'Cert:\LocalMachine\Root'
}
try {
    New-Item -ItemType Directory -Path $build | Out-Null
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

    $archive = [IO.Compression.ZipFile]::OpenRead($app.FullName)
    try {
        $manifest = Read-PackageManifest $archive
        if ($manifest.Package.Identity.ProcessorArchitecture -ne 'arm') {
            throw "Package architecture is $($manifest.Package.Identity.ProcessorArchitecture); expected arm."
        }
        if ([version]$manifest.Package.Dependencies.TargetDeviceFamily.MinVersion -ne $minimumVersion) {
            throw 'The APPX manifest does not target the expected Mobile OS build floor.'
        }
        $executable = $archive.GetEntry([string]$manifest.Package.Applications.Application.Executable)
        if (!$executable) { throw 'Application executable is missing from APPX.' }
        $bytes = [IO.MemoryStream]::new()
        $stream = $executable.Open()
        try {
            $stream.CopyTo($bytes)
            $bytes.Position = 0x3c
            $pe = [IO.BinaryReader]::new($bytes)
            $bytes.Position = $pe.ReadInt32()
            if ($pe.ReadUInt32() -ne 0x00004550 -or $pe.ReadUInt16() -ne 0x01c4) {
                throw 'The packaged executable is not an ARM32 Thumb-2 PE.'
            }
        } finally {
            $stream.Dispose()
            $bytes.Dispose()
        }
    } finally {
        $archive.Dispose()
    }

    $staging = Join-Path $build 'sideload'
    $dependencies = Join-Path $staging 'Dependencies'
    New-Item -ItemType Directory -Path $dependencies | Out-Null
    $dependencyPackages = foreach ($file in $allPackages) {
        if ($file.DirectoryName -notmatch '[\\/]Dependencies([\\/]|$)') { continue }
        $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        try {
            $frameworkManifest = Read-PackageManifest $archive
            $identity = $frameworkManifest.Package.Identity
            $families = $frameworkManifest.SelectNodes("//*[local-name()='TargetDeviceFamily']")
            $mobileFamily = $families | Where-Object {
                $_.GetAttribute('Name') -in @('Windows.Universal', 'Windows.Mobile') -and
                [version]$_.GetAttribute('MinVersion') -le $minimumVersion
            } | Select-Object -First 1
            if ($identity.GetAttribute('ProcessorArchitecture') -in @('arm', 'neutral', '') -and
                ($families.Count -eq 0 -or $mobileFamily)) {
                [pscustomobject]@{ Identity = $identity; File = $file }
            }
        } finally {
            $archive.Dispose()
        }
    }
    foreach ($requirement in $manifest.SelectNodes("//*[local-name()='PackageDependency']")) {
        $candidate = $dependencyPackages | Where-Object {
            $_.Identity.Name -eq $requirement.GetAttribute('Name') -and
            (!$requirement.HasAttribute('Publisher') -or $_.Identity.Publisher -eq $requirement.GetAttribute('Publisher')) -and
            [version]$_.Identity.Version -ge [version]$requirement.GetAttribute('MinVersion')
        } | Sort-Object { [version]$_.Identity.Version } -Descending | Select-Object -First 1
        if (!$candidate) {
            throw "Missing compatible ARM32 framework package: $($requirement.GetAttribute('Name'))."
        }
        Copy-Item -LiteralPath $candidate.File.FullName -Destination $dependencies -Force
    }

    $packagePath = Join-Path $staging 'nuXe-ARM32.appx'
    Copy-Item -LiteralPath $app.FullName -Destination $packagePath
    Write-Host 'ARM32 package and dependencies validated. Signing the test package.'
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
    $certificatePath = Join-Path $staging 'nuXe-Development.cer'
    Export-Certificate -Cert $cert -FilePath $certificatePath | Out-Null
    & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint $packagePath
    if ($LASTEXITCODE -ne 0) {
        throw "APPX signing failed with exit code $LASTEXITCODE."
    }
    Write-Host "Verifying the APPX signature using $trustStore."
    $trustedRoot = Import-Certificate -FilePath $certificatePath -CertStoreLocation $trustStore
    & $signTool verify /pa /v $packagePath
    if ($LASTEXITCODE -ne 0) {
        throw "APPX signature verification failed with exit code $LASTEXITCODE."
    }

    Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $staging 'README.md')
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    Copy-Item -Path (Join-Path $staging '*') -Destination $output -Recurse -Force
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "artifact_path=$output" -Encoding UTF8
    }
    Write-Host "Verified ARM32 sideload files: $output"
} finally {
    if ($trustedRoot) { Remove-Item -LiteralPath "$trustStore\$($trustedRoot.Thumbprint)" }
    if ($cert) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey }
    if (Test-Path -LiteralPath $build) { Remove-Item -LiteralPath $build -Recurse -Force }
}
