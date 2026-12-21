param([switch]$Publish)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot

# Catch version drift before building DLLs or packaging an executable.
[xml]$Project = Get-Content "$Root\desktop-host\MyTweakerStudio.csproj" -Raw
$Version = [string]$Project.Project.PropertyGroup.Version
$Cargo = Get-Content "$Root\rust-core\Cargo.toml" -Raw
$Manifest = Get-Content "$Root\desktop-host\app.manifest" -Raw
$Plugin = Get-Content "$Root\desktop-host\Services\PluginSystemService.cs" -Raw
if ($Cargo -notmatch ('(?m)^version = "' + [regex]::Escape($Version) + '"\s*$') -or
    $Manifest -notmatch ('assemblyIdentity version="' + [regex]::Escape($Version) + '\.0"') -or
    $Plugin -notmatch ('CurrentAppVersion = "' + [regex]::Escape($Version) + '"')) {
    throw "Version mismatch between the host, native core, manifest or plugin version gate."
}

& cargo test --manifest-path "$Root\rust-core\Cargo.toml" -- --test-threads=1
if ($LASTEXITCODE -ne 0) { throw "Rust regression tests failed ($LASTEXITCODE)." }

& cargo build --release --manifest-path "$Root\rust-core\Cargo.toml"
if ($LASTEXITCODE -ne 0) { throw "Native core build failed ($LASTEXITCODE)." }

& dotnet test "$Root\tests\MyTweakerStudio.Tests\MyTweakerStudio.Tests.csproj" -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw ".NET regression tests failed ($LASTEXITCODE)." }

if ($Publish) {
    $Output = Join-Path $Root "dist\verified"
    & dotnet publish "$Root\desktop-host\MyTweakerStudio.csproj" -c Release -r win-x64 -o $Output --nologo
    if ($LASTEXITCODE -ne 0) { throw "Application publish failed ($LASTEXITCODE)." }
    $Exe = Join-Path $Output "MyTweakerStudio.exe"
    if (-not (Test-Path $Exe)) { throw "Published executable is missing." }
    $Hash = (Get-FileHash $Exe -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content (Join-Path $Output "SHA256SUMS.txt") "$Hash  MyTweakerStudio.exe" -Encoding ASCII
    Write-Host "Verified application: $Exe"
    Write-Host "SHA256: $Hash"
}
