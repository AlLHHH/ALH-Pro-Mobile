# ALH Frame 原生内核溯源（手机版）

本目录保存原生库的版本信息和移动端修补文件。运行时实际加载的是
`ALHProMobile/Platforms/Android/libs/<abi>/libalhift.so`，由上游 ALH-Frame 原生内核源码构建而来。

## 上游来源

| 项 | 值 |
|---|---|
| 上游组件 | ALH-Frame Native Core（Apache-2.0） |
| 工具链 | Android NDK r29（`29.0.14206865`） |
| 目标目录 | `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so` |
| 构建标签 | `alhift-5.1+gc826cc87+abi2` |
| ABI / 档位表版本 | ABI v2（保留 v1 的 5 个旧符号并新增 `alh_set_flags`）；`ALH_TIER_TABLE_VERSION 21` |
| 构建时间 | 2026-12-23 21:58:15（见 `BUILD.txt`） |

Lite、标准、Pro 的档位指纹分别为 5E8D2BBC、6EE8B03F、49173343。三档均使用双向光流，由手机端统一控制转场与去重。v2 配置与 v1 兼容路径均关闭内核重复判定，避免开关失效。

## 移动端画质修正与复现

以 [ALH-Frame 的原始代码](https://github.com/AlLHHH/ALH-Frame/tree/f5aba559762a1a269010421ba57a2c2bc9b405f2/native) 为基准，保留 LF 换行。原始构建标识为 gcca8b3c2。在独立副本的 native 目录执行以下命令，脚本使用 NDK r29。交付文件保持原 ABI 和档位。

    git -c core.autocrlf=false apply --check /path/to/mobile-quality.patch
    git -c core.autocrlf=false apply /path/to/mobile-quality.patch
    ./build.ps1 -Ndk $env:NDK_HOME -NoWin

移动端补丁修正合成权重下溢导致的暗斑。转场由应用负责时，纯色过渡会按请求时间插值。粗层匹配误差较大的块才扩大搜索，并且只接受误差显著下降的候选。

## 当前二进制校验

| ABI | 字节 | SHA-256 |
|---|---|---|
| arm64-v8a | 2988288 | 019BE373D65FF50125ADD0FE6FE8533B46F0A5D3C400F2C36F2CEE07C9C5267F |
| armeabi-v7a | 2298296 | 2184BB14976A26A321ADA7E44386E1183DCD7952F13E72D17F2FD61C5C16F913 |
| x86_64 | 2852976 | D68EE1C6C98B7214BC708610F85A869177907D4B3194496956321E8F523063B4 |

## 校验方法

将 `$NDK_HOME` 指向本机 Android NDK r29 目录后执行：

```powershell
$bin = Join-Path $env:NDK_HOME 'toolchains\llvm\prebuilt\windows-x86_64\bin'
& "$bin\llvm-nm.exe" -D --defined-only ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-readelf.exe" -d ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-strings.exe" -a ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so | Select-String 'alhift-5.1'
```

判定口径：三 ABI 均导出齐全 13 个 `alh_*` 符号（含 `alh_set_flags`）；`NEEDED` 仅 `libm.so / liblog.so /
libdl.so / libc.so`，不含 `libc++_shared.so` 或 `libatomic`（纯 C++ 静态链接）；字符串含
构建标签 `alhift-5.1+gc826cc87+abi2`，且不含已废弃的 `ALH_OB3 / ALH_OBW / ALH_PM / ALH_TPRED`。
