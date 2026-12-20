# 打包 ALH Pro 手机版 APK(适配分发)
# 用法:
#   .\publish.ps1                # 三个包都出
#   .\publish.ps1 -Only arm64    # 只出某一个(universal / arm64 / arm32)
#   .\publish.ps1 -SingleNode    # 受限环境(沙箱禁止 MSBuild 命名管道)下加单节点参数,否则会"静默失败"
#   .\publish.ps1 -Only arm64 -AndroidHome <sdk> -JavaHome <jdk17>
#
# 产出(ALHProMobile\bin\Release\net8.0-android\publish\):
#   ALHPro_universal.apk  通用版(arm64+arm32+x86_64 都含,谁都能装)
#   ALHPro_arm64.apk      纯 64 位(新手机,最小)
#   ALHPro_arm32.apk      纯 32 位(老手机)
#
# ⚠ 注意:限定架构必须用【复数】RuntimeIdentifiers,不能用单数 RuntimeIdentifier!
#   单数 -p:RuntimeIdentifier=android-arm64 不会收窄打包进 APK 的 ABI。
#   本脚本末尾会逐个断言 ABI,防止该问题回归。

param(
    [ValidateSet('all', 'universal', 'arm64', 'arm32')][string]$Only = 'all',
    [switch]$SingleNode,
    [string]$AndroidHome = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } elseif ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } else { '' }),
    [string]$JavaHome = $(if ($env:JAVA_HOME) { $env:JAVA_HOME } else { '' })
)
$ErrorActionPreference = 'Stop'

if ($JavaHome) {
    $env:JAVA_HOME = $JavaHome
    $env:Path = (Join-Path $JavaHome 'bin') + ';' + $env:Path
}
if ($AndroidHome) {
    $env:ANDROID_HOME = $AndroidHome
    $env:ANDROID_SDK_ROOT = $AndroidHome
}

$repoRoot = $PSScriptRoot
$proj = Join-Path $repoRoot 'ALHProMobile\ALHProMobile.csproj'
$base = Join-Path $repoRoot 'ALHProMobile\bin\Release\net8.0-android\publish'
New-Item -ItemType Directory -Force -Path $base | Out-Null

# 受限环境中 MSBuild 工作节点通信被禁 → 构建"生成失败/0 错误"却不产包;单节点进程内构建可解
$extra = @()
if ($SingleNode) { $env:MSBUILDDISABLENODEREUSE = "1"; $extra = @('-m:1', '-p:BuildInParallel=false', '-nodeReuse:false') }

function Build-One([string]$abiList, [string]$outName, [bool]$includeEmulator = $false) {
    $ridArg = if ($abiList) { @("-p:RuntimeIdentifiers=$abiList") } else { @() }
    $emuArg = if ($includeEmulator) { @('-p:IncludeEmulatorAbi=true') } else { @() }
    Write-Host "== 构建 $outName (RuntimeIdentifiers=$(if ($abiList) { $abiList } else { '全部(含 x86_64)' }))..." -ForegroundColor Cyan
    $args = @('publish', $proj, '-c', 'Release', '-f', 'net8.0-android',
              '-p:AndroidPackageFormats=apk', '--nologo', '-v', 'q') + $ridArg + $emuArg + $extra
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "构建失败($outName),退出码 $LASTEXITCODE" }

    $signed = Join-Path $base "com.alhhh.alhpro-Signed.apk"
    if (-not (Test-Path $signed)) { throw "找不到签名产物 $signed" }
    Copy-Item $signed (Join-Path $base $outName) -Force
}

# 注意:三个包产物路径相同,必须"构建一个 → 立刻改名留档"再进行下一个
if ($Only -in @('all', 'universal')) { Build-One $null 'ALHPro_universal.apk' $true }
if ($Only -in @('all', 'arm64')) { Build-One 'android-arm64' 'ALHPro_arm64.apk' $false }
if ($Only -in @('all', 'arm32')) { Build-One 'android-arm' 'ALHPro_arm32.apk' $false }

# ===== 断言:每个包真的只含预期 ABI(防止"以为分了架构、其实都是通用包")=====
Add-Type -AssemblyName System.IO.Compression.FileSystem
$expect = @{
    'ALHPro_universal.apk' = @('arm64-v8a', 'armeabi-v7a', 'x86_64')
    'ALHPro_arm64.apk'     = @('arm64-v8a')
    'ALHPro_arm32.apk'     = @('armeabi-v7a')
}
Write-Host "== 完成,产出:" -ForegroundColor Green
$bad = 0
foreach ($f in Get-ChildItem $base -Filter 'ALHPro_*.apk' | Sort-Object Name) {
    $z = [System.IO.Compression.ZipFile]::OpenRead($f.FullName)
    $abis = $z.Entries | Where-Object { $_.FullName -like 'lib/*' } |
        ForEach-Object { ($_.FullName -split '/')[1] } | Sort-Object -Unique
    $z.Dispose()
    $mb = [math]::Round($f.Length / 1MB, 1)
    $want = $expect[$f.Name]
    $ok = $want -and (($abis -join ',') -eq ($want -join ','))
    if (-not $ok) { $bad++ }
    Write-Host ("  {0,-24} {1,6} MB   ABI=[{2}]  {3}" -f $f.Name, $mb, ($abis -join ', '),
        $(if ($ok) { 'OK' } elseif ($want) { "不符合预期 [$($want -join ', ')]" } else { '' })) `
        -ForegroundColor $(if ($ok -or -not $want) { 'Gray' } else { 'Red' })
}
if ($bad -gt 0) {
    Write-Host "⚠ 有 $bad 个包的 ABI 与预期不一致,请检查 RuntimeIdentifiers 参数!" -ForegroundColor Red
    exit 1
}
