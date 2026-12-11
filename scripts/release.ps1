# Builds the release zip and its SHA-256 checksum.
# Usage, from the repository root:  powershell -ExecutionPolicy Bypass -File scripts\release.ps1
# Output: publish\release\RetroPlanner-<version>-win-x64.zip and .zip.sha256
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
if (-not $version) { throw 'No <Version> in Directory.Build.props.' }

Write-Host "Testing..."
dotnet test --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Tests failed; no release built.' }

Write-Host "Publishing $version..."
dotnet publish src/RetroPlanner -p:PublishProfile=win-x64 --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$exe = Join-Path $root 'publish\win-x64\RetroPlanner.exe'
$reported = & $exe --version
if ($reported -notmatch [regex]::Escape($version)) { throw "The exe reports '$reported', expected $version." }
$smoke = & $exe --smoke-test
$smoke | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'The packaged exe failed its smoke test.' }

[xml]$profile = Get-Content (Join-Path $root 'src\RetroPlanner\Properties\PublishProfiles\win-x64.pubxml')
$runtime = $profile.Project.PropertyGroup.RuntimeFrameworkVersion
if (-not $runtime) { throw 'No <RuntimeFrameworkVersion> in the win-x64 publish profile.' }
if (-not ($smoke -match "\.NET runtime: $([regex]::Escape($runtime)) ")) { throw "The exe does not run on the pinned .NET runtime $runtime." }

$name = "RetroPlanner-$version-win-x64"
$out = Join-Path $root 'publish\release'
$stage = Join-Path $out $name
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $exe, README.md, LICENSE, THIRD-PARTY-NOTICES.md, CHANGELOG.md -Destination $stage

$zip = Join-Path $out "$name.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name.zip" | Out-File -FilePath "$zip.sha256" -Encoding ascii -NoNewline
Write-Host ""
Write-Host "Release: $zip"
Write-Host "SHA-256: $hash"
