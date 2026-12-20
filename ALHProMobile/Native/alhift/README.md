# ALH Frame 原生内核溯源（手机版）

本目录只做**溯源与版本核对**，不参与构建（`.csproj` 未改动）。运行时实际加载的是
`ALHProMobile/Platforms/Android/libs/<abi>/libalhift.so`，由上游 ALH-Frame 原生内核源码构建而来。

## 上游来源

| 项 | 值 |
|---|---|
| 上游组件 | ALH-Frame Native Core（Apache-2.0） |
| 工具链 | Android NDK r26d（`26.3.11579264`） |
| 目标目录 | `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so` |
| 构建标签 | `alhift-3.0+ge2bea289+abi2` |
| ABI / 档位表版本 | ABI v2（保留 v1 的 5 个旧符号并新增 `alh_set_flags`）；`ALH_TIER_TABLE_VERSION 3` |
| 构建时间 | 2026-12-20 14:35:47（见 `BUILD.txt`） |

当前内核版本为 `alhift-3.0+ge2bea289+abi2`：

- 档位表为 `ALH_TIER_TABLE_VERSION 3`，三档指纹跨端一致
  （Lite `0x393BCCBA` / Standard `0x622625C3` / Pro `0x03EA8F66`）。
- C ABI 向后兼容：共 13 个 `alh_*` 导出（含 v1 `alh_set_flags`），v1 `alh_interp_pair` 的 `out_cap` 仍为**帧数**，
  v2 `alh_interp_planes` 的 `out_cap` 仍为**字节数**，`AlhConfig` 60 字节布局与 `ALH_F_DEDUP_OFF`（`1<<1`）保持不变。
- 依赖面极简：三 ABI 的 `NEEDED` 仅 `libm.so / liblog.so / libdl.so / libc.so`
  （纯 C++ 静态链接，不额外依赖 `libc++_shared.so` 或 `libatomic`）。
- 内核侧五个门禁（构建、ELF 导出/依赖、三档指纹跨端一致、8 线程压力 15/15 零崩溃）全部通过。

## 三档指纹（`alh_tier_fingerprint()`）

| 档位 | tier | fingerprint |
|---|---|---|
| Lite（最快） | 0 | `0x393BCCBA` |
| 标准（均衡） | 1 | `0x622625C3` |
| Pro（高质量/较慢） | 2 | `0x03EA8F66` |

三档参数只以 `alh_tiers.h` 中的 `ALH_TIERS[3]` 为唯一真源；C# 侧只通过
`alh_set_tier` 选择档位，不复制参数。指纹为 `FNV-1a(ALH_TIER_TABLE_VERSION, AlhTierCfg)`
的 32 位结果，本目录已用 `alh_tier_fingerprint_local()` 公式复算与库内一致。

## 文件

| 文件 | 用途 |
|---|---|
| `alh_api.h` | C ABI 声明；13 个 `alh_*` 导出；含 v1 兼容层 `alh_interp_pair / alh_set_tier / alh_set_threads / alh_set_flags / alh_reset / alh_build_tag` |
| `alh_tiers.h` | 三档预设表与 `alh_tier_fingerprint_local()`（跨端契约测试用） |
| `BUILD.txt` | 上游构建摘要：NDK、构建 ID、每 ABI 的体积/导出/NEEDED |
| `NEW-SHA256.json` | 随仓 `Platforms/Android/libs` 三 ABI `.so` 的体积与 SHA-256 校验记录 |

## 当前 .so（`ge2bea289`）

| ABI | 字节 | SHA-256 | 前 16 位 |
|---|---|---|---|
| arm64-v8a | 936224 | `60509AB9D5A5D34D0A8103570676DAA902A7FC0422A99543C2F5AB48C6DC1E70` | `60509ab9d5a5d34d` |
| armeabi-v7a | 763772 | `6850CE48B57A51BF71DC2542FD2FF6CEB867A0E4EAE1326582CB241C767B5F75` | `6850ce48b57a51bf` |
| x86_64 | 885456 | `658DE09D2E7D22FA9B3EA6360BCC517E69C0940FE26A40A37E46B1B9BF9D0D01` | `658de09d2e7d22fa` |

## 校验方法

将 `$NDK_HOME` 指向本机 Android NDK r26d 目录后执行：

```powershell
$bin = Join-Path $env:NDK_HOME 'toolchains\llvm\prebuilt\windows-x86_64\bin'
& "$bin\llvm-nm.exe" -D --defined-only ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-readelf.exe" -d ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so
& "$bin\llvm-strings.exe" -a ALHProMobile\Platforms\Android\libs\arm64-v8a\libalhift.so | Select-String 'alhift-3.0'
```

判定口径：三 ABI 均导出齐全 13 个 `alh_*` 符号（含 `alh_set_flags`）；`NEEDED` 仅 `libm.so / liblog.so /
libdl.so / libc.so`，不含 `libc++_shared.so` 或 `libatomic`（纯 C++ 静态链接）；字符串含
构建标签 `alhift-3.0+ge2bea289+abi2`，且不含已废弃的 `ALH_OB3 / ALH_OBW / ALH_PM / ALH_TPRED`。
