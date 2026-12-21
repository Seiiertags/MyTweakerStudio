$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "1/6 Testing and building Rust core (mytweaker_core.dll)..." -ForegroundColor Cyan
cargo test --manifest-path "$Root\rust-core\Cargo.toml"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

cargo build --release --manifest-path "$Root\rust-core\Cargo.toml"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "2/6 Running .NET unit tests (MyTweakerStudio.Tests)..." -ForegroundColor Cyan
dotnet test "$Root\tests\MyTweakerStudio.Tests\MyTweakerStudio.Tests.csproj" -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$Vcvars = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
$StylerCpp = "$Root\native-mod-sdk\notification_center_styler.cpp"
$StylerOut = "$Root\desktop-host\Assets\mytweaker_notif_styler.dll"
if ((Test-Path $Vcvars) -and (Test-Path $StylerCpp)) {
    Write-Host "2b/6 Building native Notification Center Styler DLL..." -ForegroundColor Cyan
    $clCmd = "call `"$Vcvars`" && cl /nologo /std:c++20 /O2 /EHsc /MT /LD `"$StylerCpp`" /I `"$Root\native-mod-sdk`" /Fo`"$Root\native-mod-sdk\notif_styler.obj`" /Fe:`"$StylerOut`" /link /DLL"
    cmd /c $clCmd
    if ($LASTEXITCODE -ne 0) { throw "Native Notification Styler build failed (exit $LASTEXITCODE)." }
    Remove-Item "$Root\native-mod-sdk\notif_styler.obj", "$Root\desktop-host\Assets\mytweaker_notif_styler.lib", "$Root\desktop-host\Assets\mytweaker_notif_styler.exp" -Force -ErrorAction SilentlyContinue
}
else {
    throw "Native Notification Styler build tools or source are missing; refusing to publish a stale DLL."
}

Write-Host "3/6 Publishing single-file MyTweakerStudio.exe..." -ForegroundColor Cyan
$Dist = "$Root\dist"
if (Test-Path $Dist) { Remove-Item $Dist -Recurse -Force }
New-Item -ItemType Directory -Force $Dist | Out-Null

dotnet publish "$Root\desktop-host\MyTweakerStudio.csproj" `
    -c Release `
    -r win-x64 `
    -o $Dist

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

try {
    if (Test-Path "$Root\WinTweakStudio.exe") { Remove-Item "$Root\WinTweakStudio.exe" -Force -ErrorAction Stop }
    Copy-Item "$Dist\MyTweakerStudio.exe" "$Root\MyTweakerStudio.exe" -Force -ErrorAction Stop
} catch {
    Write-Warning "Root copy MyTweakerStudio.exe skipped (file in use); updated EXE is ready in dist\MyTweakerStudio.exe."
}

Write-Host "4/6 Building Inno Setup Installer (MyTweakerStudio-Setup-1.4.0.exe)..." -ForegroundColor Cyan
$IsccPath = $null
$IsccCmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
if ($IsccCmd) {
    $IsccPath = $IsccCmd.Source
} else {
    $IsccCandidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
    )
    $IsccPath = $IsccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $IsccPath) {
    Write-Error "Inno Setup compiler (ISCC.exe) not found. Install Inno Setup 6/7 or add ISCC.exe to PATH."
    exit 1
}

& $IsccPath "$Root\installer\installer.iss"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "5/6 Creating portable archive (MyTweakerStudio-1.4.0-portable-x64.zip)..." -ForegroundColor Cyan
$PortableStage = "$Root\dist_portable"
if (Test-Path $PortableStage) { Remove-Item $PortableStage -Recurse -Force }
New-Item -ItemType Directory -Force $PortableStage | Out-Null

Copy-Item "$Dist\MyTweakerStudio.exe" "$PortableStage\MyTweakerStudio.exe" -Force
New-Item -ItemType File -Path "$PortableStage\portable.flag" -Force | Out-Null
$zipOk = $false
for ($attempt = 1; $attempt -le 5; $attempt++) {
    try {
        Start-Sleep -Seconds 2
        Compress-Archive -Path "$PortableStage\*" -DestinationPath "$Dist\MyTweakerStudio-1.4.0-portable-x64.zip" -Force -ErrorAction Stop
        $zipOk = $true
        break
    } catch {
        if ($attempt -eq 5) { throw }
        Write-Warning "Portable zip attempt $attempt locked (likely AV scan); retrying..."
    }
}
if ($zipOk) { Remove-Item $PortableStage -Recurse -Force }

Write-Host "6/6 Generating SHA256SUMS.txt..." -ForegroundColor Cyan
$ReleaseFiles = Get-ChildItem $Dist -File | Where-Object { $_.Name -ne "SHA256SUMS.txt" } | Sort-Object Name
$Checksums = foreach ($File in $ReleaseFiles) {
    $Hash = (Get-FileHash -Path $File.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$Hash  $($File.Name)"
}
Set-Content -Path "$Dist\SHA256SUMS.txt" -Value $Checksums -Encoding UTF8

Write-Host "Release artifacts in dist\:" -ForegroundColor Green
Get-ChildItem $Dist | Select-Object Name, Length
