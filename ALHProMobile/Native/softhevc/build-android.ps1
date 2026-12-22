param(
    [string]$Sdk = $env:ANDROID_HOME,
    [string]$NdkVersion = '29.0.14206865',
    [string]$Work = (Join-Path $env:TEMP 'alh-hevc-2.3.2'),
    [switch]$Smoke
)
$ErrorActionPreference = 'Stop'
$ndk = Join-Path $Sdk "ndk\$NdkVersion"
$bin = Join-Path $Sdk 'cmake\3.22.1\bin'
$archive = Join-Path $Work 'kvazaar-2.3.2.zip'
$src = Join-Path $Work 'kvazaar-2.3.2'
$mobile = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
New-Item -Force -ItemType Directory -Path $Work | Out-Null
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri 'https://codeload.github.com/ultravideo/kvazaar/zip/refs/tags/v2.3.2' -OutFile $archive
}
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $archive).Hash -ne '9A2F4390F16935DD9A4D8A300128B0C5DB4A1013C83EB39DA99B49CE5CA39418') {
    throw 'Unexpected Kvazaar source archive'
}
Expand-Archive -LiteralPath $archive -DestinationPath $Work -Force
$test = if ($Smoke) { 'ON' } else { 'OFF' }
foreach ($abi in 'arm64-v8a','armeabi-v7a','x86_64') {
    $build = Join-Path $Work "kv-$abi"
    $options = @("-DCMAKE_MAKE_PROGRAM=$bin\ninja.exe", "-DANDROID_ABI=$abi", "-DANDROID_PLATFORM=android-24",
        "-DCMAKE_BUILD_TYPE=Release", "-DHEVC_TEST=$test", "-DKVZ_ROOT=$src", "-DCMAKE_TOOLCHAIN_FILE=$ndk\build\cmake\android.toolchain.cmake")
    & "$bin\cmake.exe" -G Ninja -S $PSScriptRoot -B $build @options
    if ($LASTEXITCODE) { throw "Configure failed for $abi" }
    & "$bin\cmake.exe" --build $build --parallel 6
    if ($LASTEXITCODE) { throw "Compile failed for $abi" }
    $lib = Join-Path $mobile "Platforms\Android\libs\$abi\libalhhevc.so"
    & "$ndk\toolchains\llvm\prebuilt\windows-x86_64\bin\llvm-strip.exe" --strip-unneeded -o $lib "$build\libalhhevc.so"
    if ($LASTEXITCODE) { throw "Strip failed for $abi" }
    Get-FileHash -LiteralPath $lib
}
Copy-Item -LiteralPath (Join-Path $src 'LICENSE') -Destination (Join-Path $mobile 'Assets\Kvazaar-LICENSE.txt') -Force
