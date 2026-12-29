param([ValidateSet('arm64','x64','arm','universal')][string]$Arch='universal',[switch]$SkipPub,[switch]$PrepareOnly,[switch]$NoQnnRuntime)
$ErrorActionPreference='Stop'
if (!$env:FLUTTER_ROOT) {$env:FLUTTER_ROOT=Split-Path (Split-Path (Get-Command flutter.bat).Source)}
if (!$env:ANDROID_HOME -or !$env:JAVA_HOME) { throw 'Set ANDROID_HOME and JAVA_HOME first' }
$env:ANDROID_SDK_ROOT=$env:ANDROID_HOME
$env:PATH="$env:FLUTTER_ROOT\bin;$env:JAVA_HOME\bin;$env:PATH"
$env:FLUTTER_SUPPRESS_ANALYTICS='true'
# Prefer the optional per-user Android SDK installation without replacing the
# .NET SDK used for the desktop or classic MAUI builds.
$dotnet = 'dotnet'
$androidDotnet = Join-Path $env:USERPROFILE '.dotnet\alh-android9\dotnet.exe'
if (Test-Path -LiteralPath $androidDotnet) { $dotnet = $androidDotnet }
$architectures = if ($Arch -eq 'universal') { @('arm64','arm','x64') } else { @($Arch) }
$target="android-$(@($architectures)[0])"
$abi=@{arm64='arm64-v8a';arm='armeabi-v7a';x64='x86_64'}
$qnnLibs=@(
  'libQnnHtp.so','libQnnSystem.so','libQnnHtpPrepare.so',
  'libQnnHtpV68Stub.so','libQnnHtpV68Skel.so',
  'libQnnHtpV69Stub.so','libQnnHtpV69Skel.so',
  'libQnnHtpV73Stub.so','libQnnHtpV73Skel.so',
  'libQnnHtpV75Stub.so','libQnnHtpV75Skel.so',
  'libQnnHtpV79Stub.so','libQnnHtpV79Skel.so',
  'libQnnHtpV81Stub.so','libQnnHtpV81Skel.so',
  'libQnnHtpV85Stub.so','libQnnHtpV85Skel.so'
)
$npuArmLibs=@(
  'libonnxruntime.so','libonnxruntime_providers_qnn.so',
  'libLiteRt.so',
  'libLiteRtCompilerPlugin_MediaTek.so','libLiteRtDispatch_MediaTek.so',
  'libLiteRtCompilerPlugin_google_tensor.so','libLiteRtDispatch_GoogleTensor.so'
) + $qnnLibs
$bundleNpu=(!$NoQnnRuntime) -and ($architectures -contains 'arm64')
function Assert-Sha256([string]$Path,[string]$Expected,[string]$Label){
  $actual=(certutil -hashfile $Path SHA256 | Select-Object -Skip 1 -First 1).Replace(' ','').ToUpperInvariant()
  if($actual -ne $Expected){ throw "Unexpected $Label digest: $actual" }
}
function Assert-AndroidPageAlignment([IO.Compression.ZipArchive]$Archive) {
  # Inspect the packaged CPU binaries. QNN Skel files run on the DSP.
  foreach($entry in $Archive.Entries) {
    if ($entry.FullName -notmatch '^lib/(arm64-v8a|x86_64)/(.+\.so)$') { continue }
    if ($Matches[2] -match '^libQnnHtpV\d+Skel\.so$') { continue }
    $machine = if ($Matches[1] -eq 'arm64-v8a') { 183 } else { 62 }
    $reader = [IO.BinaryReader]::new($entry.Open())
    try {
      $header = $reader.ReadBytes(64)
      if ($header.Length -ne 64 -or [BitConverter]::ToUInt32($header,0) -ne 0x464c457f -or
          $header[4] -ne 2 -or $header[5] -ne 1 -or [BitConverter]::ToUInt16($header,18) -ne $machine) {
        throw "Invalid 64-bit native library $($entry.FullName)"
      }
      $offset = [BitConverter]::ToUInt64($header,32)
      $size = [BitConverter]::ToUInt16($header,54)
      $count = [BitConverter]::ToUInt16($header,56)
      if ($offset -lt 64 -or $offset -gt 65536 -or $size -ne 56) { throw "Invalid ELF table $($entry.FullName)" }
      [void]$reader.ReadBytes([int]$offset - 64)
      $loads = 0
      for($i=0;$i -lt $count;$i++) {
        $segment = $reader.ReadBytes($size)
        if ([BitConverter]::ToUInt32($segment,0) -ne 1) { continue }
        $loads++
        $alignment = [BitConverter]::ToUInt64($segment,48)
        if ($alignment -lt 16384 -or
            ([BitConverter]::ToUInt64($segment,8) % 16384) -ne ([BitConverter]::ToUInt64($segment,16) % 16384)) {
          throw "Incompatible 16 KiB LOAD segment $($entry.FullName)"
        }
      }
      if (!$loads) { throw "No LOAD segments $($entry.FullName)" }
    } finally { $reader.Dispose() }
  }
}
function Ensure-Aar([string]$FilePath,[string]$Url,[string]$ExpectedHash,[string]$Label){
  if(!(Test-Path -LiteralPath $FilePath)){
    curl.exe -sSL -f --retry 3 --retry-delay 2 -o $FilePath $Url
    if($LASTEXITCODE){throw "Failed to download $Label"}
  }
  Assert-Sha256 $FilePath $ExpectedHash $Label
}
function Extract-Entry([string]$AarPath,[string]$EntryPath,[string]$DestPath,[string]$Label){
  $z=[IO.Compression.ZipFile]::OpenRead($AarPath)
  try {
    $e=$z.GetEntry($EntryPath)
    if(!$e){throw "$Label missing $EntryPath"}
    [IO.Compression.ZipFileExtensions]::ExtractToFile($e,$DestPath,$true)
    # Maven AAR entries share fixed epoch timestamps (1980-02-01), which breaks MSBuild incremental copy checks.
    [IO.File]::SetLastWriteTimeUtc($DestPath,[DateTime]::UtcNow)
  } finally {$z.Dispose()}
}
Push-Location $PSScriptRoot
try {
  $base="$PSScriptRoot\build\host"
  $lib="$base\libs"
  New-Item -ItemType Directory -Force -Path $lib,"$PSScriptRoot\assets" | Out-Null
  Copy-Item ..\ALHProMobile\Resources\Images\logo.png,..\ALHProMobile\Resources\Images\zanshang.jpg,..\ALHProMobile\Resources\Images\qrcode_qq.png assets
  New-Item -ItemType Directory -Force -Path "assets\legal" | Out-Null
  $notices = @("..\LICENSE","..\THIRD_PARTY_NOTICES.md","..\LICENSES\CC-BY-4.0.txt","..\LICENSES\ArtCNN.txt","..\LICENSES\ReLinker.txt","..\LICENSES\Kyant-Backdrop.txt","..\LICENSES\Flutter.txt","..\LICENSES\rife.cpp.txt","..\LICENSES\rife.cpp-NOTICE.txt","..\ALHProMobile\Assets\Kvazaar-LICENSE.txt")
  $notices += @('ONNXRuntime','ONNXRuntime-QNN','ONNXRuntime-ThirdParty','ONNXRuntime-QNN-ThirdParty') |
    ForEach-Object { "..\LICENSES\$_.txt" }
  Copy-Item -LiteralPath $notices -Destination "assets\legal" -Force
  $manifest=Get-Content ..\ALHProMobile\Platforms\Android\AndroidManifest.xml -Raw -Encoding utf8
  $activity=Get-Content android\launcher.xml -Raw
  [IO.File]::WriteAllText("$base\AndroidManifest.xml",$manifest.Replace('</application>',$activity+'</application>'))
  $engine="$env:FLUTTER_ROOT\bin\cache\artifacts\engine\$target-release\flutter.jar"
  if(!(Test-Path $engine)){flutter.bat precache --android; if ($LASTEXITCODE) {throw 'Flutter SDK missing Android engine'}}
  Copy-Item -LiteralPath $engine -Destination "$base\embedding.jar" -Force
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $aar="$base\relinker.aar"
  if (!(Test-Path -LiteralPath $aar)) {
    Invoke-WebRequest 'https://repo.maven.apache.org/maven2/com/getkeepsafe/relinker/relinker/1.4.5/relinker-1.4.5.aar' -OutFile $aar
  }
  Assert-Sha256 $aar 'B03B4D113A9FEF79400AE854C17757C2915725E6FFD1D61116EADAEB5613374A' 'ReLinker artifact'
  Extract-Entry $aar 'classes.jar' "$base\relinker.jar" 'ReLinker AAR'
  # Original Backdrop Android runtime from Maven Central. The Flutter host supplies
  # layout and input, so keep only the shader runtime and its unmodified programs.
  $kyant="$base\backdrop-android-2.0.2.aar"
  Ensure-Aar $kyant 'https://repo.maven.apache.org/maven2/io/github/kyant0/backdrop-android/2.0.2/backdrop-android-2.0.2.aar' 'D4A83E9A5303345321BA7C2C09BF1CABED611F17726532BFACB7CD890733B095' 'Kyant Backdrop 2.0.2'
  $runtime="$base\kyant-runtime.jar"
  Extract-Entry $kyant 'classes.jar' $runtime 'Kyant Backdrop'
  $classes=@('AndroidRuntimeShader','RuntimeShader','RuntimeShaderKt','RuntimeShaderCache','RuntimeShaderCacheImpl','internal/ShadersKt') |
    ForEach-Object { "com/kyant/backdrop/$_.class" }
  $kyantJar=[IO.Compression.ZipFile]::Open($runtime,'Update')
  try {
    foreach($entry in @($kyantJar.Entries)){
      if($entry.FullName -cnotin $classes){$entry.Delete()}
    }
    foreach($entry in $classes){
      if(!$kyantJar.GetEntry($entry)){throw "Missing Kyant runtime class $entry"}
    }
  } finally {$kyantJar.Dispose()}
  # Match the Gradle release packaging step. Strip only SDK copies in build/host.
  $strip=Get-ChildItem "$env:ANDROID_HOME\ndk\*\toolchains\llvm\prebuilt\windows-x86_64\bin\llvm-strip.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
  foreach ($a in $architectures) {
    $platform=$abi[$a]
    New-Item -ItemType Directory -Force -Path "$lib\$platform"|Out-Null
    $jar=[IO.Compression.ZipFile]::OpenRead("$env:FLUTTER_ROOT\bin\cache\artifacts\engine\android-$a-release\flutter.jar")
    try {[IO.Compression.ZipFileExtensions]::ExtractToFile($jar.GetEntry("lib/$platform/libflutter.so"),"$lib\$platform\libflutter.so",$true)}
    finally {$jar.Dispose()}
    if($strip){
      & $strip.FullName --strip-unneeded "$lib\$platform\libflutter.so"
      if($LASTEXITCODE){throw "Strip failed for $platform"}
    }
  }
  $armDir="$lib\arm64-v8a"
  if($bundleNpu){
    New-Item -ItemType Directory -Force -Path $armDir | Out-Null
    # Do not run llvm-strip on any third-party/vendor prebuilt or signed DSP .so binaries.
    $ortAar="$base\onnxruntime-android-1.32.0.aar"
    Ensure-Aar $ortAar 'https://repo1.maven.org/maven2/com/microsoft/onnxruntime/onnxruntime-android/1.32.0/onnxruntime-android-1.32.0.aar' '8E8DBB412ED4939675A157702F0C1E3621B436A645AF7F7244536AC20BFAD628' 'ONNX Runtime Android 1.32.0 AAR'
    Extract-Entry $ortAar 'jni/arm64-v8a/libonnxruntime.so' "$armDir\libonnxruntime.so" 'ORT 1.32.0 AAR'

    $qtiEpAar="$base\qti-onnxruntime-android-qnn-2.9.0.aar"
    Ensure-Aar $qtiEpAar 'https://repo1.maven.org/maven2/com/qualcomm/qti/onnxruntime-android-qnn/2.9.0/onnxruntime-android-qnn-2.9.0.aar' 'A232F448629C0207532193D72D16640C6F46EB5712CC5CDCFB63681278B2133A' 'QTI ORT-QNN EP 2.9.0 AAR'
    Extract-Entry $qtiEpAar 'jni/arm64-v8a/libonnxruntime_providers_qnn.so' "$armDir\libonnxruntime_providers_qnn.so" 'QTI ORT-QNN EP 2.9.0 AAR'

    $qnnAar="$base\qnn-runtime-2.53.0.aar"
    Ensure-Aar $qnnAar 'https://repo1.maven.org/maven2/com/qualcomm/qti/qnn-runtime/2.53.0/qnn-runtime-2.53.0.aar' '19145BE81C2A0D9D067A8B9570DBDA29686946757F482337CFF25FD8126BCCB7' 'QNN Runtime 2.53.0 AAR'
    $qz=[IO.Compression.ZipFile]::OpenRead($qnnAar)
    try {
      foreach($so in $qnnLibs){
        $entry=$qz.GetEntry("jni/arm64-v8a/$so")
        if(!$entry){throw "qnn-runtime 2.53.0 AAR missing $so"}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$armDir\$so",$true)
        [IO.File]::SetLastWriteTimeUtc("$armDir\$so",[DateTime]::UtcNow)
      }
    } finally {$qz.Dispose()}

    $lrtAar="$base\litert-2.5.0.aar"
    Ensure-Aar $lrtAar 'https://dl.google.com/dl/android/maven2/com/google/ai/edge/litert/litert/2.5.0/litert-2.5.0.aar' 'C78466C9DA615542E4CC81E785F3F89392F464BD9093E94F8E2D66F6BE8A96A8' 'LiteRT 2.5.0 AAR'
    Extract-Entry $lrtAar 'jni/arm64-v8a/libLiteRt.so' "$armDir\libLiteRt.so" 'LiteRT 2.5.0 AAR'

    $mtkAar="$base\litert-npu-runtime-mediatek-2.5.0.aar"
    Ensure-Aar $mtkAar 'https://dl.google.com/dl/android/maven2/com/google/ai/edge/litert/litert-npu-runtime-mediatek/2.5.0/litert-npu-runtime-mediatek-2.5.0.aar' 'C448BF7296BE1F1C227F2366171442C014FB9C33AF41C4E48729C33C481CE3DF' 'LiteRT MediaTek NPU 2.5.0 AAR'
    Extract-Entry $mtkAar 'jni/arm64-v8a/libLiteRtCompilerPlugin_MediaTek.so' "$armDir\libLiteRtCompilerPlugin_MediaTek.so" 'LiteRT MediaTek AAR'
    Extract-Entry $mtkAar 'jni/arm64-v8a/libLiteRtDispatch_MediaTek.so' "$armDir\libLiteRtDispatch_MediaTek.so" 'LiteRT MediaTek AAR'

    $gtAar="$base\litert-npu-runtime-google-tensor-2.5.0.aar"
    Ensure-Aar $gtAar 'https://dl.google.com/dl/android/maven2/com/google/ai/edge/litert/litert-npu-runtime-google-tensor/2.5.0/litert-npu-runtime-google-tensor-2.5.0.aar' '59D8D5CA02987F7B593085F4796626ED3FB3DFF72FFF93322B928ECA937C519C' 'LiteRT Google Tensor NPU 2.5.0 AAR'
    Extract-Entry $gtAar 'jni/arm64-v8a/libLiteRtCompilerPlugin_google_tensor.so' "$armDir\libLiteRtCompilerPlugin_google_tensor.so" 'LiteRT Google Tensor AAR'
    Extract-Entry $gtAar 'jni/arm64-v8a/libLiteRtDispatch_GoogleTensor.so' "$armDir\libLiteRtDispatch_GoogleTensor.so" 'LiteRT Google Tensor AAR'
  } elseif (Test-Path -LiteralPath $armDir) {
    foreach($so in $npuArmLibs){
      $stale=Join-Path $armDir $so
      if(Test-Path -LiteralPath $stale){ Remove-Item -LiteralPath $stale -Force }
    }
  }
  # Extract the notices from the same verified artifacts as the ARM64 libraries.
  $runtimeNotices=@(
    @('qnn-runtime-2.53.0', 'LICENSE.pdf', 'QNN-LICENSE.pdf'),
    @('qnn-runtime-2.53.0', 'NOTICE.txt', 'QNN-NOTICE.txt'),
    @('litert-2.5.0', 'LICENSE', 'LiteRT-LICENSE.txt'),
    @('litert-2.5.0', 'THIRD_PARTY_NOTICE.txt', 'LiteRT-NOTICE.txt'),
    @('litert-npu-runtime-mediatek-2.5.0', 'LICENSE', 'MediaTek-LICENSE.txt'),
    @('litert-npu-runtime-mediatek-2.5.0', 'THIRD_PARTY_NOTICE.txt', 'MediaTek-NOTICE.txt'),
    @('litert-npu-runtime-google-tensor-2.5.0', 'LICENSE', 'GoogleTensor-LICENSE.txt'),
    @('litert-npu-runtime-google-tensor-2.5.0', 'THIRD_PARTY_NOTICE.txt', 'GoogleTensor-NOTICE.txt')
  )
  foreach($item in $runtimeNotices){
    $artifact,$entry,$file = $item
    $dest = "$PSScriptRoot\assets\legal\$file"
    if ($bundleNpu) {
      Extract-Entry "$base\$artifact.aar" $entry $dest $artifact
      $notices += $dest
    } elseif (Test-Path -LiteralPath $dest) {
      Remove-Item -LiteralPath $dest
    }
  }
  $jar=[IO.Compression.ZipFile]::Open("$base\embedding.jar",'Update')
  try {
    $jar.GetEntry("lib/$($abi[@($architectures)[0]])/libflutter.so").Delete()
  } finally {$jar.Dispose()}
  if($PrepareOnly){return}
  if(!$SkipPub){ flutter.bat pub get; if($LASTEXITCODE){throw 'pub get failed'} }
  $targets=@($architectures | ForEach-Object { "android_aot_bundle_release_android-$_" })
  $androidArchs=($architectures | ForEach-Object { "android-$_" }) -join ' '
  flutter.bat --no-version-check assemble --output=build/host -dTargetPlatform=android -dBuildMode=release "-dTargetFile=lib/main.dart" "-dAndroidArchs=$androidArchs" -dTreeShakeIcons=false aot_android_asset_bundle @targets
  if($LASTEXITCODE){throw 'Flutter AOT failed'}
  foreach ($a in $architectures) {
    $platform=$abi[$a]
    Copy-Item "$base\$platform\app.so" "$lib\$platform\libapp.so" -Force
  }
  $emulator=$architectures -contains 'x64'
  $rid = @(if($Arch -ne 'universal') { "-p:RuntimeIdentifiers=$target" })
  & $dotnet publish ..\ALHProMobile\ALHProMobile.csproj -c Release -f net9.0-android -p:FlutterUI=true "-p:AndroidManifest=..\flutter_ui\build\host\AndroidManifest.xml" "-p:FlutterAbi=$($abi[$Arch])" @rid "-p:IncludeEmulatorAbi=$emulator" "-p:AndroidSdkDirectory=$env:ANDROID_HOME" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:OutputPath=$base\out\$Arch/" "-p:IntermediateOutputPath=obj\Flutter9\$Arch/" -m:1 --nologo -v:q
  if($LASTEXITCODE){throw 'Android build failed'}
  $apk=Get-ChildItem "$base\out\$Arch" -Filter '*-Signed.apk' -File -Recurse | Sort-Object LastWriteTime -Descending |Select-Object -First 1
  if(!$apk){throw 'No signed APK'}
  $zip=[IO.Compression.ZipFile]::OpenRead($apk.FullName)
  try {
    Assert-AndroidPageAlignment $zip
    foreach ($source in $notices) {
      $noticeName = [IO.Path]::GetFileName($source)
      $packed = $zip.GetEntry("assets/flutter_assets/assets/legal/$noticeName")
      if (!$packed -or $packed.Length -ne (Get-Item -LiteralPath $source).Length) { throw "Missing or outdated license $noticeName" }
    }
    # Runtime classes must reach DEX, not just the intermediate Java classpath.
    $expectedTypes = @('Lcom/kyant/backdrop/RuntimeShaderCacheImpl;', 'Lcom/kyant/backdrop/AndroidRuntimeShader;', 'Lcom/kyant/backdrop/internal/ShadersKt;', 'Lcom/alhhh/alhpro/KyantDock;')
    foreach ($dex in $zip.Entries | Where-Object FullName -Match '^classes[0-9]*\.dex$') {
      $reader = [IO.StreamReader]::new($dex.Open(), [Text.Encoding]::ASCII)
      try { $types = $reader.ReadToEnd() } finally { $reader.Dispose() }
      $expectedTypes = @($expectedTypes | Where-Object { !$types.Contains($_) })
      if (!$expectedTypes.Count) {break}
    }
    if ($expectedTypes.Count) {throw "Missing Backdrop runtime in APK: $expectedTypes"}
    foreach($a in $architectures){
     $platform=$abi[$a]
     $checks=@("lib/$platform/libapp.so","lib/$platform/libflutter.so","lib/$platform/libncnn.so","lib/$platform/libalhhevc.so","lib/$platform/libalhpix.so","lib/$platform/libalhnpu.so","assets/Kvazaar-LICENSE.txt","assets/flutter_assets/AssetManifest.bin","assets/flutter_assets/shaders/dock_glass.frag","assets/flutter_assets/shaders/dock_surface.frag","assets/models/upx/lsdir_compact_r3_video_x2.ncnn.param","assets/models/upx/lsdir_compact_r3_video_x3.ncnn.param","assets/models/upx/realesr_general_x4v3_video_x3.ncnn.param","assets/models/upx/realesr_animevideov3_x3.ncnn.param","assets/models/upx/realesr_cugan_up2x_denoise3x.ncnn.param","assets/models/upx/realesr_cugan_up2x_denoise3x.ncnn.bin","assets/models/upx/realesr_cugan_up3x_denoise3x.ncnn.param","assets/models/upx/realesr_cugan_up3x_denoise3x.ncnn.bin","assets/models/upx/artcnn_c4f32_ds_x2.ncnn.param","assets/models/upx/artcnn_c4f32_ds_x2.ncnn.bin","assets/models/upx/artcnn_c4f32_ds_x4.ncnn.param","assets/models/upx/artcnn_c4f32_ds_x4.ncnn.bin","assets/models/upx/nomosuni_span_x2.ncnn.param","assets/models/upx/nomosuni_span_x2.ncnn.bin","assets/models/upx/nomosuni_span_x4.ncnn.param","assets/models/upx/nomosuni_span_x4.ncnn.bin","assets/models/upx/nomosuni_compact_x2.ncnn.param","assets/models/upx/nomosuni_compact_x2.ncnn.bin","assets/flutter_assets/assets/legal/ArtCNN.txt","assets/models/upx/realesrgan-x4plus.param","assets/models/upx/realesrgan-x4plus.bin","assets/flutter_assets/assets/logo.png","assets/flutter_assets/assets/qrcode_qq.png")
     if($bundleNpu -and $a -eq 'arm64'){
       $checks += @(
         "lib/arm64-v8a/libonnxruntime.so",
         "lib/arm64-v8a/libonnxruntime_providers_qnn.so",
         "lib/arm64-v8a/libQnnHtp.so",
         "lib/arm64-v8a/libQnnHtpPrepare.so",
         "lib/arm64-v8a/libQnnSystem.so",
         "lib/arm64-v8a/libQnnHtpV81Skel.so",
         "lib/arm64-v8a/libQnnHtpV85Skel.so",
         "lib/arm64-v8a/libLiteRt.so",
         "lib/arm64-v8a/libLiteRtCompilerPlugin_MediaTek.so",
         "lib/arm64-v8a/libLiteRtDispatch_MediaTek.so",
         "lib/arm64-v8a/libLiteRtCompilerPlugin_google_tensor.so",
         "lib/arm64-v8a/libLiteRtDispatch_GoogleTensor.so"
       )
     }
     foreach($entry in $checks){
      if(!$zip.GetEntry($entry)){throw "APK missing $entry"}
     }
     if($bundleNpu -and $a -eq 'arm64'){
       foreach($so in $npuArmLibs){
         $apkEntry=$zip.GetEntry("lib/arm64-v8a/$so")
         $expectedLen=(Get-Item (Join-Path $armDir $so)).Length
         if(!$apkEntry -or $apkEntry.Length -ne $expectedLen){
           throw "APK stale or mismatched lib/arm64-v8a/$so (apk=$($apkEntry.Length), expected=$expectedLen)"
         }
       }
     }
    }
  } finally {$zip.Dispose()}
  $aapt=(Get-ChildItem -Path "$env:ANDROID_HOME\build-tools\*\aapt.exe"|Sort-Object FullName -Descending|Select-Object -First 1).FullName
  $info=& $aapt dump badging $apk.FullName
  if(!($info -match "launchable-activity: name='com.alhhh.alhpro.FlutterHome'")){throw 'Missing Flutter launcher'}
  $tree=& $aapt dump xmltree $apk.FullName AndroidManifest.xml
  if($LASTEXITCODE -or ($tree -match 'com\.alhhh\.alhpro\.ClassicActivity')){throw 'Invalid manifest or classic UI still packaged'}
  Copy-Item -LiteralPath $apk.FullName -Destination "build\ALHPro-Flutter-$Arch.apk"
  $apkHash=(certutil -hashfile "build\ALHPro-Flutter-$Arch.apk" SHA256 | Select-Object -Skip 1 -First 1).Replace(' ','').ToUpperInvariant()
  Write-Output "APK=build\ALHPro-Flutter-$Arch.apk SIZE=$((Get-Item "build\ALHPro-Flutter-$Arch.apk").Length) SHA256=$apkHash"
} finally {Pop-Location}
