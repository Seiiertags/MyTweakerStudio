[CmdletBinding()]
param(
    [ValidateSet("All", "1", "2", "3", "4")]
    [string]$Tier = "All",

    [ValidateSet("All", "Core", "UI", "Workshop", "CrossFeature")]
    [string]$Suite = "All",

    [string]$ResultsDir = "",

    [switch]$SkipRustTests,

    [switch]$SkipBuild,

    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",

    [string]$Feature = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$HarnessProj = Join-Path $PSScriptRoot "E2E.Harness\E2E.Harness.csproj"
$CargoToml = Join-Path $RepoRoot "rust-core\Cargo.toml"
$CoreReleaseDll = Join-Path $RepoRoot "rust-core\target\release\mytweaker_core.dll"

if ([string]::IsNullOrWhiteSpace($ResultsDir)) {
    $ResultsDir = Join-Path $PSScriptRoot "artifacts"
}
$ResultsDir = [System.IO.Path]::GetFullPath($ResultsDir)
$ScreenshotsDir = Join-Path $ResultsDir "screenshots"
New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null
New-Item -ItemType Directory -Force -Path $ScreenshotsDir | Out-Null

$SummaryPath = Join-Path $ResultsDir "e2e-summary.json"
$TrxPath = Join-Path $ResultsDir "e2e-results.trx"

$IsElevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $IsElevated -and ($Suite -in @("All", "UI", "Workshop", "CrossFeature"))) {
    Write-Warning "Running Suite=$Suite non-elevated (IsElevated=False). Interactive/elevated checks may require __COMPAT_LAYER=RunAsInvoker or Administrator elevation."
}

function Invoke-NativeCommand {
    param(
        [string]$FilePath,
        [string[]]$Arguments
    )
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $FilePath @Arguments 2>&1 | ForEach-Object {
            if ($_ -is [System.Management.Automation.ErrorRecord]) {
                Write-Host $_.ToString()
            } else {
                Write-Host $_
            }
        }
        return [int]$LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }
}

$rustTestsRan = $false
$rustExit = 0
$buildExit = 0
$dotnetExit = 0
$filterParts = @()
if ($Suite -ne "All") { $filterParts += "Suite=$Suite" }
if ($Tier -ne "All") { $filterParts += "Tier=$Tier" }
if (-not [string]::IsNullOrWhiteSpace($Feature)) { $filterParts += "Feature=$Feature" }
$filterExpr = $filterParts -join "&"

$startedUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")

# 1. Rust unit/integration tests
if (-not $SkipRustTests -and ($Suite -in @("All", "Core"))) {
    Write-Host "=== [1/3] Running cargo test (rust-core) ===" -ForegroundColor Cyan
    $rustTestsRan = $true
    $rustExit = Invoke-NativeCommand -FilePath "cargo" -Arguments @("test", "--manifest-path", $CargoToml)
    if ($rustExit -ne 0) {
        Write-Warning "cargo test exited with code $rustExit."
    }
}

# 2. Build Rust release DLL + E2E.Harness
if (-not $SkipBuild) {
    $needRustBuild = (-not (Test-Path $CoreReleaseDll)) -or ($Suite -in @("All", "Core", "Workshop", "CrossFeature"))
    if ($needRustBuild) {
        Write-Host "=== [2/3] Building rust-core release DLL ===" -ForegroundColor Cyan
        $cargoBuildExit = Invoke-NativeCommand -FilePath "cargo" -Arguments @("build", "--release", "--manifest-path", $CargoToml)
        if ($cargoBuildExit -ne 0) {
            $buildExit = $cargoBuildExit
        }
    }

    if ($buildExit -eq 0) {
        Write-Host "=== [2/3] Building E2E.Harness ($Configuration) ===" -ForegroundColor Cyan
        $buildExit = Invoke-NativeCommand -FilePath "dotnet" -Arguments @("build", $HarnessProj, "-c", $Configuration, "--nologo")
    }

    if ($buildExit -ne 0) {
        $failSummary = [ordered]@{
            timestamp_utc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
            started_utc = $startedUtc
            suite = $Suite
            tier = $Tier
            feature = $Feature
            filter = $filterExpr
            configuration = $Configuration
            is_elevated = $IsElevated
            rust_tests_ran = $rustTestsRan
            rust_exit_code = $rustExit
            build_exit_code = $buildExit
            dotnet_exit_code = $null
            trx_present = $false
            outcome = "BuildFailed"
            total = 0
            executed = 0
            passed = 0
            failed = 0
            error = 0
            aborted = 0
            timeout = 0
            inconclusive = 0
            not_executed = 0
            zero_matched = $true
            all_passed = $false
            screenshots = @()
            failed_tests = @()
        }
        $failSummary | ConvertTo-Json -Depth 6 | Set-Content -Path $SummaryPath -Encoding UTF8
        Write-Error "Build step failed with exit code $buildExit."
        exit $buildExit
    }
}

# 3. Execute dotnet test with TRX logger
Write-Host "=== [3/3] Running E2E.Harness (Filter: '$filterExpr') ===" -ForegroundColor Cyan
if (Test-Path $TrxPath) {
    Remove-Item $TrxPath -Force
}

$env:WTS_E2E_RESULTS_DIR = $ResultsDir
$env:WTS_E2E_CONFIGURATION = $Configuration

$dotnetArgs = @(
    "test", $HarnessProj,
    "-c", $Configuration,
    "--no-build",
    "--nologo",
    "--logger", "trx;LogFileName=e2e-results.trx",
    "--results-directory", $ResultsDir
)
if (-not [string]::IsNullOrWhiteSpace($filterExpr)) {
    $dotnetArgs += @("--filter", $filterExpr)
}

$dotnetExit = Invoke-NativeCommand -FilePath "dotnet" -Arguments $dotnetArgs

# 4. Parse language-neutral TRX counters
$trxPresent = Test-Path $TrxPath
$outcome = "MissingTrx"
$total = 0
$executed = 0
$passed = 0
$failed = 0
$errorCount = 0
$aborted = 0
$timeout = 0
$inconclusive = 0
$notExecuted = 0
$failedTests = @()

if ($trxPresent) {
    [xml]$trxXml = Get-Content -Path $TrxPath -Encoding UTF8
    $ns = New-Object System.Xml.XmlNamespaceManager($trxXml.NameTable)
    $ns.AddNamespace("t", $trxXml.DocumentElement.NamespaceURI)

    $rs = $trxXml.SelectSingleNode("//t:ResultSummary", $ns)
    if ($null -ne $rs) {
        $outcome = [string]$rs.GetAttribute("outcome")
        $c = $rs.SelectSingleNode("t:Counters", $ns)
        if ($null -ne $c) {
            $total = [int]$c.GetAttribute("total")
            $executed = [int]$c.GetAttribute("executed")
            $passed = [int]$c.GetAttribute("passed")
            $failed = [int]$c.GetAttribute("failed")
            $errorCount = [int]$c.GetAttribute("error")
            $aborted = [int]$c.GetAttribute("aborted")
            $timeout = [int]$c.GetAttribute("timeout")
            $inconclusive = [int]$c.GetAttribute("inconclusive")
            $notExecuted = [int]$c.GetAttribute("notExecuted")
        }
    }

    $unitResults = $trxXml.SelectNodes("//t:UnitTestResult", $ns)
    if ($null -ne $unitResults) {
        foreach ($r in $unitResults) {
            $rOutcome = [string]$r.GetAttribute("outcome")
            if ($rOutcome -ne "Passed") {
                $errNode = $r.SelectSingleNode("t:Output/t:ErrorInfo/t:Message", $ns)
                $errMsg = if ($null -ne $errNode) { [string]$errNode.InnerText } else { "" }
                $failedTests += [ordered]@{
                    test_name = [string]$r.GetAttribute("testName")
                    outcome = $rOutcome
                    duration = [string]$r.GetAttribute("duration")
                    message = $errMsg
                }
            }
        }
    }
}

$screenshots = @()
if (Test-Path $ScreenshotsDir) {
    $screenshots = @(Get-ChildItem -Path $ScreenshotsDir -Filter "*.png" -File -ErrorAction SilentlyContinue |
        Sort-Object Name |
        ForEach-Object { $_.FullName })
}

$zeroMatched = $trxPresent -and (($total -le 0) -or ($executed -le 0))
$allPassed = $trxPresent `
    -and (-not $zeroMatched) `
    -and ($executed -eq $total) `
    -and ($passed -eq $executed) `
    -and ($failed -eq 0) `
    -and ($errorCount -eq 0) `
    -and ($aborted -eq 0) `
    -and ($timeout -eq 0) `
    -and ($inconclusive -eq 0) `
    -and ($dotnetExit -eq 0) `
    -and ($rustExit -eq 0)

$summary = [ordered]@{
    timestamp_utc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    started_utc = $startedUtc
    suite = $Suite
    tier = $Tier
    feature = $Feature
    filter = $filterExpr
    configuration = $Configuration
    is_elevated = $IsElevated
    rust_tests_ran = $rustTestsRan
    rust_exit_code = $rustExit
    build_exit_code = $buildExit
    dotnet_exit_code = $dotnetExit
    trx_present = $trxPresent
    trx_path = $TrxPath
    outcome = $outcome
    total = $total
    executed = $executed
    passed = $passed
    failed = $failed
    error = $errorCount
    aborted = $aborted
    timeout = $timeout
    inconclusive = $inconclusive
    not_executed = $notExecuted
    zero_matched = $zeroMatched
    all_passed = $allPassed
    screenshots = $screenshots
    failed_tests = $failedTests
}

$summary | ConvertTo-Json -Depth 6 | Set-Content -Path $SummaryPath -Encoding UTF8

Write-Host ""
Write-Host "=== E2E Summary ===" -ForegroundColor Cyan
Write-Host ("Total: {0} | Executed: {1} | Passed: {2} | Failed: {3} | Error: {4} | RustExit: {5} | DotnetExit: {6}" -f `
    $total, $executed, $passed, $failed, $errorCount, $rustExit, $dotnetExit)
Write-Host "Summary JSON: $SummaryPath"

if (-not $trxPresent) {
    Write-Host "ERROR: Test results file '$TrxPath' was not created (outcome: $outcome, DotnetExit: $dotnetExit)." -ForegroundColor Red
    if ($dotnetExit -ne 0) { exit $dotnetExit }
    exit 1
}

if ($zeroMatched) {
    Write-Host "ERROR: 0 tests matched filter '$filterExpr' (zero-match guard triggered)." -ForegroundColor Red
    exit 2
}

if (-not $allPassed) {
    Write-Host "E2E run FAILED. See '$SummaryPath' and '$TrxPath' for details." -ForegroundColor Red
    if ($dotnetExit -ne 0) { exit $dotnetExit }
    if ($rustExit -ne 0) { exit $rustExit }
    exit 1
}

Write-Host "E2E run PASSED." -ForegroundColor Green
exit 0
