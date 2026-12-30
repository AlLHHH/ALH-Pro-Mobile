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
| 构建标签 | alhift-5.1+g38c6908e+abi2 |
| 接口与档位 | ABI v2，兼容 v1，ALH_TIER_TABLE_VERSION 22 |
| 构建时间 | 2026-12-30 12:21:12 |

Lite、标准、Pro 的指纹分别为 01B2E6EF、B51B52A2、3FFCC033。三档均支持跨帧运动估计。标准和 Pro 加强了亚像素对齐和细节保护。高质量运动模糊使用标准档，按曝光时间采样。应用在 v1 和 v2 路径上统一管理转场与去重。

## 移动端改动与复现

移动端在上述源码基础上应用 mobile-flow.patch。多尺度匹配和中间帧合成的部分循环改成按行分批取任务。每个像素仍由单个线程顺序计算。子像素迭代保留最后一次接受的残差，仅对它求 L1 代价。8×8 块的梯度矩用整数累计后按 2 或 4 缩放，最大和为 4,161,600，可以精确表示。

新增可选接口 alh_interp_motion_luma。输入两张完整 I420，保持每张中间帧的 I420 容量和步幅，只写亮度，禁止消费未写入的色度区。高质量运动模糊的轨迹和保护检查使用这些亮度值，成片三个平面仍从原始 I420 取样。小尺寸逐像素积分及普通补帧仍调用完整接口。旧库缺少扩展符号时继续使用完整 v2 接口。

在 ALH-Frame 仓库的独立副本中检出上述基线提交，保持 LF 换行。将 $patch 设为本目录 mobile-flow.patch 的绝对路径，在该副本的 native 目录下依次执行

    git -c core.autocrlf=false apply --check $patch
    git -c core.autocrlf=false apply $patch
    ./build.ps1 -Ndk $env:NDK_HOME -NoWin

按架构核对 dist/android 下的库与下表。tests/alh_quality.cpp 核对完整输出、亮度专用输出、色度区未写入和下一帧的历史状态。

## 当前二进制校验

| ABI | 字节 | SHA-256 |
|---|---|---|
| arm64-v8a | 3038096 | 675F5DB012A94353FE202AA113D80FFA9F7A7648CF6B61F35A0A148D4C11EF42 |
| armeabi-v7a | 2353268 | FA4014860D706DD290CD848A7F3B851D853F76516CD57ADD29535F6AA5D5C47C |
| x86_64 | 2912832 | 2803A4E16B5837C28B368564114BC03BC49E964F79003475A0A23FBAE1BA9022 |

## 校验方法

将 `$env:NDK_HOME` 指向本机 Android NDK r29 目录后执行：

```powershell
$bin = Join-Path $env:NDK_HOME 'toolchains\llvm\prebuilt\windows-x86_64\bin'
& "$bin\llvm-nm.exe" -D --defined-only ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-readelf.exe" -d ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-strings.exe" -a ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so | Select-String 'alhift-5.1'
```

判定口径：三 ABI 均导出齐全 14 个 `alh_*` 符号（含 `alh_set_flags` 和新增的 `alh_interp_motion_luma`）；`NEEDED` 仅 `libm.so / liblog.so /
libdl.so / libc.so`，不含 `libc++_shared.so` 或 `libatomic`（纯 C++ 静态链接）；字符串含
构建标签 `alhift-5.1+g38c6908e+abi2`，且不含已废弃的 `ALH_OB3 / ALH_OBW / ALH_PM / ALH_TPRED`。
