param(
    [string]$NdkRoot = 'D:\android-sdk\ndk\29.0.14206865'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$srcs = @(
    (Join-Path $repoRoot 'ALHProMobile\Native\npu\alh_npu_ort.c'),
    (Join-Path $repoRoot 'ALHProMobile\Native\npu\alh_npu_litert.c')
)
$inc = Join-Path $repoRoot 'ALHProMobile\Native\npu\include'
$litertInc = Join-Path $repoRoot 'ALHProMobile\Native\npu\litert_include'
$bin = Join-Path $NdkRoot 'toolchains\llvm\prebuilt\windows-x86_64\bin'
$readelf = Join-Path $bin 'llvm-readelf.exe'
$nm = Join-Path $bin 'llvm-nm.exe'

$targets = @(
    @{ Abi = 'arm64-v8a';   CC = 'aarch64-linux-android24-clang.cmd' },
    @{ Abi = 'armeabi-v7a'; CC = 'armv7a-linux-androideabi24-clang.cmd' },
    @{ Abi = 'x86_64';      CC = 'x86_64-linux-android24-clang.cmd' }
)

$exports = @(
    'alh_npu_build_tag',
    'alh_npu_probe',
    'alh_npu_probe_ex',
    'alh_npu_session_create',
    'alh_npu_session_create_ex',
    'alh_npu_session_run',
    'alh_npu_session_run_nhwc',
    'alh_npu_session_destroy'
)

foreach ($t in $targets) {
    $ccPath = Join-Path $bin $t.CC
    $outDir = Join-Path $repoRoot "ALHProMobile\Platforms\Android\libs\$($t.Abi)"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $outSo = Join-Path $outDir 'libalhnpu.so'

    $args = @(
        '-std=c11', '-O2', '-shared', '-fPIC', '-fvisibility=hidden',
        '-Wall', '-Wextra', '-Wno-unused-parameter',
        '-I', $inc,
        '-I', $litertInc,
        '-Wl,-z,max-page-size=16384', '-Wl,--gc-sections',
        '-o', $outSo
    ) + $srcs + @('-ldl')

    Write-Host "=== Building $($t.Abi) -> $outSo ==="
    & $ccPath @args
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $($t.Abi) (exit=$LASTEXITCODE)" }

    $size = (Get-Item $outSo).Length
    Write-Host "Built $outSo ($size bytes)"

    # Verify zero hard DT_NEEDED dependency on ORT, QNN, LiteRT or NNAPI libs
    $dyn = (& $readelf -d $outSo) -join "`n"
    if ($dyn -match 'libonnxruntime\.so|libQnn|libLiteRt|libneuralnetworks\.so') {
        throw "$($t.Abi) unexpectedly has hard DT_NEEDED on ORT/QNN/LiteRT/NNAPI: $dyn"
    }

    # Verify 16KB LOAD alignment
    $ph = & $readelf -l $outSo
    $loads = $ph | Where-Object { $_ -match '^\s*LOAD\s+' }
    $badAlign = $loads | Where-Object { $_ -notmatch '0x4000\s*$' -and $_ -notmatch '0x10000\s*$' }
    if ($badAlign) { throw "$($t.Abi) LOAD alignment is not >= 16KB: $badAlign" }

    # Verify all 8 exported symbols
    $syms = (& $nm -D --defined-only $outSo) -join "`n"
    foreach ($sym in $exports) {
        if ($syms -notmatch "\b$sym\b") {
            throw "Missing export '$sym' in $($t.Abi)"
        }
    }
    Write-Host "Exports OK (8/8), 16KB LOAD align OK, zero hard runtime deps OK"
}

Write-Host "ALL ABIs built and verified."
