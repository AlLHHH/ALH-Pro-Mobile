# ALH Frame 原生内核溯源（手机版）

本目录保存原生库的版本信息、接口头文件和校验记录。运行时实际加载的是
`ALHProMobile/Platforms/Android/libs/<abi>/libalhift.so`，由上游 ALH-Frame 原生内核源码构建而来。

## 上游来源

| 项 | 值 |
|---|---|
| 上游组件 | ALH-Frame Native Core（Apache-2.0） |
| 源码提交 | `22dc7b1e689142b8faca811c9beb6815700b4f93` |
| 工具链 | Android NDK r29（29.0.14206865） |
| 目标目录 | ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so |
| 构建标签 | alhift-5.1+g83c733a7+abi2 |
| 接口与档位 | ABI v2，兼容 v1，ALH_TIER_TABLE_VERSION 22 |
| 构建时间 | 2026-12-28 17:27:01 |

Lite、标准、Pro 的指纹分别为 01B2E6EF、B51B52A2、3FFCC033。三档均支持跨帧运动估计。标准和 Pro 加强了亚像素对齐和细节保护。高质量运动模糊使用标准档，按曝光时间采样。应用在 v1 和 v2 路径上统一管理转场与去重。

## 复现

在 ALH-Frame 仓库中检出上述提交，保持 LF 换行。进入 native 目录，使用 NDK r29 执行以下命令。

    ./build.ps1 -Ndk $env:NDK_HOME -NoWin

核对 dist/BUILD.txt 的构建标签与上表一致，再按架构校验 dist/android 下的库。此版本直接使用上游产物。旧版移动端补丁针对较早的光流合成器，升级时无需叠加。运行 tests/alh_quality.cpp 校验三档指纹、纯色渐变、亮度下限、连续帧与重置行为。

## 当前二进制校验

| ABI | 字节 | SHA-256 |
|---|---|---|
| arm64-v8a | 3032416 | 1835B6A86EA330938FB77D9AE276C31B4D9D040D09E9F06E494F381511F80EAB |
| armeabi-v7a | 2349084 | 8AE6BC6BE5FC73C5FB377B0122FC5E0CB78C39D4B85444216FE4E23122CEFD19 |
| x86_64 | 2908216 | 697B9E3A7AADEF099069EC4C0E4B42A9134EB2116CBEE8CB10B54A1F6853C886 |

## 校验方法

将 `$env:NDK_HOME` 指向本机 Android NDK r29 目录后执行：

```powershell
$bin = Join-Path $env:NDK_HOME 'toolchains\llvm\prebuilt\windows-x86_64\bin'
& "$bin\llvm-nm.exe" -D --defined-only ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-readelf.exe" -d ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-strings.exe" -a ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so | Select-String 'alhift-5.1'
```

判定口径：三 ABI 均导出齐全 13 个 `alh_*` 符号（含 `alh_set_flags`）；`NEEDED` 仅 `libm.so / liblog.so /
libdl.so / libc.so`，不含 `libc++_shared.so` 或 `libatomic`（纯 C++ 静态链接）；字符串含
构建标签 `alhift-5.1+g83c733a7+abi2`，且不含已废弃的 `ALH_OB3 / ALH_OBW / ALH_PM / ALH_TPRED`。
