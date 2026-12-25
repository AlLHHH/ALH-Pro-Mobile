param([ValidateSet('arm64','x64','arm','universal')][string]$Arch='universal',[switch]$SkipPub,[switch]$PrepareOnly)
$ErrorActionPreference='Stop'
if (!$env:FLUTTER_ROOT) {$env:FLUTTER_ROOT=Split-Path (Split-Path (Get-Command flutter.bat).Source)}
if (!$env:ANDROID_HOME -or !$env:JAVA_HOME) { throw 'Set ANDROID_HOME and JAVA_HOME first' }
$env:ANDROID_SDK_ROOT=$env:ANDROID_HOME
$env:PATH="$env:FLUTTER_ROOT\bin;$env:JAVA_HOME\bin;$env:PATH"
$env:FLUTTER_SUPPRESS_ANALYTICS='true'
$architectures = if ($Arch -eq 'universal') { @('arm64','arm','x64') } else { @($Arch) }
$target="android-$(@($architectures)[0])"
$abi=@{arm64='arm64-v8a';arm='armeabi-v7a';x64='x86_64'}
Push-Location $PSScriptRoot
try {
  $base="$PSScriptRoot\build\host"
  $lib="$base\libs"
  New-Item -ItemType Directory -Force -Path $lib,"$PSScriptRoot\assets" | Out-Null
  Copy-Item ..\ALHProMobile\Resources\Images\logo.png,..\ALHProMobile\Resources\Images\zanshang.jpg,..\ALHProMobile\Resources\Images\qrcode_qq.png assets
  New-Item -ItemType Directory -Force -Path "assets\legal" | Out-Null
  $notices = @("..\LICENSE","..\THIRD_PARTY_NOTICES.md","..\LICENSES\CC-BY-4.0.txt","..\LICENSES\ArtCNN.txt","..\LICENSES\ReLinker.txt","..\LICENSES\Flutter.txt","..\ALHProMobile\Assets\Kvazaar-LICENSE.txt")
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
  if ((Get-FileHash -LiteralPath $aar).Hash -ne 'B03B4D113A9FEF79400AE854C17757C2915725E6FFD1D61116EADAEB5613374A') {throw 'Unexpected ReLinker artifact'}
  $zip=[IO.Compression.ZipFile]::OpenRead($aar)
  try {[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry("classes.jar"),"$base\relinker.jar",$true)}
  finally {$zip.Dispose()}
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
  dotnet publish ..\ALHProMobile\ALHProMobile.csproj -c Release -f net8.0-android -p:FlutterUI=true "-p:AndroidManifest=..\flutter_ui\build\host\AndroidManifest.xml" "-p:FlutterAbi=$($abi[$Arch])" @rid "-p:IncludeEmulatorAbi=$emulator" "-p:AndroidSdkDirectory=$env:ANDROID_HOME" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:OutputPath=$base\out\$Arch/" "-p:IntermediateOutputPath=obj\Flutter\$Arch/" -m:1 --nologo -v:q
  if($LASTEXITCODE){throw 'Android build failed'}
  $apk=Get-ChildItem "$base\out\$Arch" -Filter '*-Signed.apk' -File -Recurse | Sort-Object LastWriteTime -Descending |Select-Object -First 1
  if(!$apk){throw 'No signed APK'}
  $zip=[IO.Compression.ZipFile]::OpenRead($apk.FullName)
  try {
    foreach ($source in $notices) {
      $noticeName = [IO.Path]::GetFileName($source)
      if (!$zip.GetEntry("assets/flutter_assets/assets/legal/$noticeName")) { throw "Missing license $noticeName" }
    }
    foreach($a in $architectures){
     $platform=$abi[$a]
     foreach($entry in @("lib/$platform/libapp.so","lib/$platform/libflutter.so","lib/$platform/libncnn.so","lib/$platform/libalhhevc.so","lib/$platform/libalhpix.so","assets/Kvazaar-LICENSE.txt","assets/flutter_assets/AssetManifest.bin","assets/flutter_assets/shaders/dock_glass.frag","assets/models/upx/lsdir_compact_r3_video_x2.ncnn.param","assets/models/upx/lsdir_compact_r3_video_x3.ncnn.param","assets/models/upx/realesr_general_x4v3_video_x3.ncnn.param","assets/models/upx/realesr_animevideov3_x3.ncnn.param","assets/models/upx/realesr_cugan_up2x_denoise3x.ncnn.param","assets/models/upx/realesr_cugan_up2x_denoise3x.ncnn.bin","assets/models/upx/realesr_cugan_up3x_denoise3x.ncnn.param","assets/models/upx/realesr_cugan_up3x_denoise3x.ncnn.bin","assets/models/upx/artcnn_c4f32_ds_x2.ncnn.param","assets/models/upx/artcnn_c4f32_ds_x2.ncnn.bin","assets/models/upx/artcnn_c4f32_ds_x4.ncnn.param","assets/models/upx/artcnn_c4f32_ds_x4.ncnn.bin","assets/models/upx/nomosuni_span_x2.ncnn.param","assets/models/upx/nomosuni_span_x2.ncnn.bin","assets/models/upx/nomosuni_span_x4.ncnn.param","assets/models/upx/nomosuni_span_x4.ncnn.bin","assets/models/upx/nomosuni_compact_x2.ncnn.param","assets/models/upx/nomosuni_compact_x2.ncnn.bin","assets/flutter_assets/assets/legal/ArtCNN.txt","assets/models/upx/realesrgan-x4plus.param","assets/models/upx/realesrgan-x4plus.bin","assets/flutter_assets/assets/logo.png","assets/flutter_assets/assets/qrcode_qq.png")){
      if(!$zip.GetEntry($entry)){throw "APK missing $entry"}
     }
    }
  } finally {$zip.Dispose()}
  $aapt=(Get-ChildItem -Path "$env:ANDROID_HOME\build-tools\*\aapt.exe"|Sort-Object FullName -Descending|Select-Object -First 1).FullName
  $info=& $aapt dump badging $apk.FullName
  if(!($info -match "launchable-activity: name='com.alhhh.alhpro.FlutterHome'")){throw 'Missing Flutter launcher'}
  $tree=& $aapt dump xmltree $apk.FullName AndroidManifest.xml
  if($LASTEXITCODE -or ($tree -match 'com\.alhhh\.alhpro\.ClassicActivity')){throw 'Invalid manifest or classic UI still packaged'}
  Copy-Item -LiteralPath $apk.FullName -Destination "build\ALHPro-Flutter-$Arch.apk"
  Get-FileHash "build\ALHPro-Flutter-$Arch.apk"
} finally {Pop-Location}
