# Run from any directory. Host tests never install the app, even when a phone is connected.
[CmdletBinding()]
param(
    [string] $Apk,
    [string] $Avd,
    [switch] $Media,
    [ValidateRange(5554,5682)][int] $Port = 5588,
    [string] $SignerSha256,
    [ValidateRange(1,20)][int] $Repeat = 1,
    [ValidateRange(1,20)][int] $Starts = 2,
    [switch] $Offline,
    [switch] $Coverage
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($Media -and !$Avd) { throw 'Specify -Avd to run -Media' }
if ($PSBoundParameters.ContainsKey('Starts') -and !$Avd) { throw 'Specify -Avd to run -Starts' }
if ($Avd -or $SignerSha256) {
    if (!$Apk) { throw 'Specify -Apk when using -Avd or -SignerSha256' }
}
if ($Apk) { $Apk = (Resolve-Path -LiteralPath $Apk).Path }
$results = [System.Collections.Generic.List[object]]::new()
function Invoke-RegressionStage([string]$Name, [string]$Directory, [string]$Exe, [string[]]$Arguments) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $status = 'FAIL'
    Write-Host ">>> $Name"
    Push-Location -LiteralPath $Directory
    try {
        & $Exe @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$Exe exited with code $LASTEXITCODE" }
        $status = 'PASS'
    } catch {
        Write-Warning "$Name failed. $_"
    } finally {
        Pop-Location
        $results.Add([pscustomobject]@{ Stage=$Name; Result=$status; Seconds=[math]::Round($watch.Elapsed.TotalSeconds,2) })
    }
}

$ui = Join-Path $root 'flutter_ui'
$flutter = if ($env:FLUTTER_ROOT) { Join-Path $env:FLUTTER_ROOT 'bin\flutter.bat' } else { 'flutter.bat' }
if (!$Offline) {
    Invoke-RegressionStage 'Flutter dependencies' $ui $flutter @('pub','get')
}
Invoke-RegressionStage 'Flutter analyze' $ui $flutter @('analyze','--no-pub')
$projects = [ordered]@{
    Backend = 'tests/InferenceLifecycle/InferenceLifecycle.csproj'
    Timebase = '_timebase_service_tests/TimebaseServiceTests.csproj'
    Dedup = '_dedup_service_tests/DedupServiceTests.csproj'
    ServicePerf = '_service_perf_tests/ServicePerfTests.csproj'
    RIFE = '_rife_phase2_tests/RifePhase2Tests.csproj'
}
for ($iteration=1; $iteration -le $Repeat; $iteration++) {
    foreach ($project in $projects.GetEnumerator()) {
        $options = @('run','--project',$project.Value,'-c','Release')
        if ($Offline) { $options += '--no-restore' }
        if ($project.Key -ne 'Backend') { $options += @('--',$root) }
        Invoke-RegressionStage "$($project.Key) $iteration" $root 'dotnet' $options
    }
    $options = @('test','--no-pub','--reporter','expanded','--timeout','90s')
    if ($Repeat -gt 1) { $options += "--test-randomize-ordering-seed=$iteration" }
    if ($Coverage -and $iteration -eq $Repeat) {
        $options += @('--coverage','--coverage-path=build/regression/lcov.info')
    }
    Invoke-RegressionStage "Flutter $iteration" $ui $flutter $options
}
if ($Coverage -and $results[-1].Result -eq 'PASS') {
    $file = Join-Path $ui 'build/regression/lcov.info'
    $total = 0
    $covered = 0
    $include = $false
    foreach ($line in [IO.File]::ReadLines($file)) {
        if ($line.StartsWith('SF:')) { $include = $line -match '^SF:(.*[\\/])?lib[\\/]' }
        if ($include -and $line -match '^DA:\d+,(\d+)') {
            $total++
            if ([long]$Matches[1] -gt 0) { $covered++ }
        }
    }
    if (!$total) { throw "No Flutter line coverage in $file" }
    Write-Host ("Flutter lib lines {0}/{1} ({2:P1})" -f $covered,$total,($covered/$total))
}
if ($Apk) {
    Invoke-RegressionStage 'Startup diagnostics' $root 'python' @('-B','tests/test_android_startup.py')
    $options = @('-B','tests/android_checks.py',$Apk)
    if ($SignerSha256) { $options += @('--cert',$SignerSha256) }
    if ($Avd) { $options += @('--avd',$Avd,'--port',"$Port",'--starts',"$Starts") }
    if ($Media) { $options += '--media' }
    Invoke-RegressionStage 'Android package and requested device checks' $root 'python' $options
}
$results | Format-Table -AutoSize
if ($results.Where({$_.Result -ne 'PASS'}).Count) { throw 'One or more regression stages failed' }
