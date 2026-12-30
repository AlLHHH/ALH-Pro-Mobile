param(
    [string]$NdkRoot = 'D:\android-sdk\ndk\29.0.14206865'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$src = Join-Path $repoRoot 'ALHProMobile\Native\pixfast\alh_pixfast.c'
$bin = Join-Path $NdkRoot 'toolchains\llvm\prebuilt\windows-x86_64\bin'
$readelf = Join-Path $bin 'llvm-readelf.exe'
$nm = Join-Path $bin 'llvm-nm.exe'

$targets = @(
    @{ Abi = 'arm64-v8a';   CC = 'aarch64-linux-android24-clang.cmd';    Extra = @() },
    @{ Abi = 'armeabi-v7a'; CC = 'armv7a-linux-androideabi24-clang.cmd'; Extra = @('-mfpu=neon', '-mfloat-abi=softfp') },
    @{ Abi = 'x86_64';      CC = 'x86_64-linux-android24-clang.cmd';     Extra = @('-msse4.1') }
)

$exports = @(
    'alh_pix_build_tag',
    'alh_adaptive_luma',
    'alh_yuv_rows_to_bgra',
    'alh_bgra_rows_to_yuv420',
    'alh_resize_bgra_rows',
    'alh_bgra_to_nchw_rows',
    'alh_nchw_to_bgra_rows',
    'alh_motion_gles_create',
    'alh_motion_gles_sample',
    'alh_motion_gles_destroy',
    'alh_motion_blend_i420',
    'alh_motion_sample_rows'
)

foreach ($t in $targets) {
    $ccPath = Join-Path $bin $t.CC
    $outDir = Join-Path $repoRoot "ALHProMobile\Platforms\Android\libs\$($t.Abi)"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $outSo = Join-Path $outDir 'libalhpix.so'

    $args = @(
        '-std=c99', '-O3', '-shared', '-fPIC', '-fvisibility=hidden',
        '-Wall', '-Wextra', '-Wno-unused-parameter',
        '-Wl,-z,max-page-size=16384', '-Wl,--gc-sections',
        '-Wl,-s', '-o', $outSo, $src, '-ldl', '-lm'
    ) + $t.Extra

    Write-Host "=== Building $($t.Abi) -> $outSo ==="
    & $ccPath @args
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $($t.Abi) (exit=$LASTEXITCODE)" }

    $size = (Get-Item $outSo).Length
    Write-Host "Built $outSo ($size bytes)"

    # Verify 16KB LOAD alignment
    $ph = & $readelf -l $outSo
    $loads = $ph | Where-Object { $_ -match '^\s*LOAD\s+' }
    Write-Host "LOAD segments:"
    $loads | ForEach-Object { Write-Host "  $_" }
    $badAlign = $loads | Where-Object { $_ -notmatch '0x4000\s*$' -and $_ -notmatch '0x10000\s*$' }
    if ($badAlign) { throw "$($t.Abi) LOAD alignment is not >= 16KB: $badAlign" }

    # Verify every required export
    $syms = (& $nm -D --defined-only $outSo) -join "`n"
    foreach ($sym in $exports) {
        if ($syms -notmatch "\b$sym\b") {
            throw "Missing export '$sym' in $($t.Abi)"
        }
    }
    Write-Host "Exports OK ($($exports.Count)/$($exports.Count))"
}

Write-Host "ALL ABIs built and verified."
