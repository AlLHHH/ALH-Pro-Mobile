# ALH Frame 原生内核溯源（手机版）

本目录只做**溯源与版本核对**，不参与构建（`.csproj` 未改动）。运行时实际加载的是
`ALHProMobile/Platforms/Android/libs/<abi>/libalhift.so`，由上游 ALH-Frame 原生内核源码构建而来。

## 上游来源

| 项 | 值 |
|---|---|
| 上游组件 | ALH-Frame Native Core（Apache-2.0） |
| 工具链 | Android NDK r29（`29.0.14206865`） |
| 目标目录 | `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so` |
| 构建标签 | `alhift-5.0+g41cbb9a2+abi2` |
| ABI / 档位表版本 | ABI v2（保留 v1 的 5 个旧符号并新增 `alh_set_flags`）；`ALH_TIER_TABLE_VERSION 19` |
| 构建时间 | 2026-12-21 12:26:18（见 `BUILD.txt`） |

Lite、标准、Pro 的档位指纹分别为 90646FDA、1919AA6D、CD674033。三档均使用双向光流，由手机端统一控制转场与去重。v2 配置与 v1 兼容路径均关闭内核重复判定，避免开关失效。

## 当前二进制校验

| ABI | 字节 | SHA-256 |
|---|---|---|
| arm64-v8a | 2977912 | A86002780E10C54BD6B660071E00B25E91E20DFEA50B170C9A82688CC8C1C7A0 |
| armeabi-v7a | 2289952 | CDF70EF540F62D6FD12D6BE8AFC8620F0021BD6DD58A101373FEE67A6A370463 |
| x86_64 | 2841872 | E9B4DF6F95FBE47BF27207260DCB956E7760DFA3DE88C57B4181514C48DBA40C |

## 校验方法

将 `$NDK_HOME` 指向本机 Android NDK r29 目录后执行：

```powershell
$bin = Join-Path $env:NDK_HOME 'toolchains\llvm\prebuilt\windows-x86_64\bin'
& "$bin\llvm-nm.exe" -D --defined-only ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-readelf.exe" -d ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-strings.exe" -a ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so | Select-String 'alhift-5.0'
```

判定口径：三 ABI 均导出齐全 13 个 `alh_*` 符号（含 `alh_set_flags`）；`NEEDED` 仅 `libm.so / liblog.so /
libdl.so / libc.so`，不含 `libc++_shared.so` 或 `libatomic`（纯 C++ 静态链接）；字符串含
构建标签 `alhift-5.0+g41cbb9a2+abi2`，且不含已废弃的 `ALH_OB3 / ALH_OBW / ALH_PM / ALH_TPRED`。
