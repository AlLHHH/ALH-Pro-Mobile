# ALH Pro 移动端回归测试

`--media` 只在核实身份的只读模拟器临时实例中重置本应用的测试数据，防止旧版 JPG 偏好干扰默认 PNG 测试。原 AVD 数据不变。只测启动时保留原应用数据，可以检查升级兼容性。

首次处理前会连续进入设置三次，覆盖切回前台和重置推理测速缓存。测试核对应用进程号、硬件状态与原生库加载日志。进入设置不应启动 ncnn、Vulkan 或 NPU 探测。自动模式处理双图后，还会核对 x86_64 模拟器的 NPU 状态由「未检测」变为「不可用」，清除缓存后回到「未检测」。麒麟 9000 等设备的驱动兼容性仍需实机复核。

运动模糊的端到端测试覆盖快速和高质量 (ALH) 两种算法，分别校验向前、向后和前后的拖影方向、静止条纹与切镜保护。赞助提醒的命中和未命中、按批次计数、延后一天和七天由本机回归测试覆盖。模拟器中若自然触发提醒，会打开赞赏码大图并检查后续批次不再弹出。将环境变量 `ALH_TEST_SCREENSHOTS` 指向已有目录可以保留这些界面截图。

在 Windows 上使用 PowerShell 7、Flutter、.NET 8 SDK 和 .NET 8 运行时。首次检出后按 [Flutter 构建说明](../flutter_ui/README.md) 准备图标、许可证与模型资源。命令示例从仓库根目录执行。脚本以错误退出码报告失败，按阶段统计耗时。需要定位单条失败时，保留控制台输出中的测试名、运行轮次和错误堆栈。

## 日常回归

```powershell
pwsh -File tests/run.ps1 -Coverage
pwsh -File tests/run.ps1 -Offline -Repeat 3 -Coverage
```

- 常规运行会先拉取 Flutter 依赖，再运行 Flutter 静态分析、后端 Release 测试和 Flutter 测试。使用 `-Offline` 时应已有 Flutter 和后端的依赖缓存及还原结果。
- `-Repeat 3` 会将后端和前端各跑三轮，Flutter 用 1、2、3 作为随机顺序种子。可在 `flutter_ui` 中用 `flutter test --no-pub --test-randomize-ordering-seed=2` 单独复现第二轮。
- `-Coverage` 读取最后一轮生成的 `flutter_ui/build/regression/lcov.info`，统计其中 `lib/` 源文件的可执行行。此值不涵盖原生、C#、着色器分支或硬件兼容性。
- 更新检查使用内存中的 HTTP 响应，覆盖网络失败、限流、格式错误、超时、备用源和重定向。分享、外部查看器、赞赏码保存使用回调替身。

| 位置 | 主要检查 |
| --- | --- |
| `flutter_ui/test/options_matrix_test.dart` | 配置损坏、旧码率迁移、模型限制、编码组合、参数冻结、通道序列化 |
| `flutter_ui/test/interaction_recovery_test.dart` | 启动重试、迟到的异步结果、暂停恢复、任务重复提交、刷新率与双指折返 |
| `flutter_ui/test/screen_matrix_test.dart` | 小屏与大字、平板、横屏、安全区、读屏语义、多输出分享与查看 |
| `flutter_ui/test/update_transport_test.dart` | 真实更新逻辑在模拟 HTTP 故障下的行为 |
| `InferenceLifecycle/RegressionMatrix.cs` | 生产时间轴、分数帧率、VFR、编码截止时间、YUV 平面、音轨、插帧像素保护 |
| `InferenceLifecycle/RecoveryMatrix.cs` | 图片检测、并发缓存、日志隐私、进度与 ETA、重复启动、暂停和读写故障 |
| `alh_quality.cpp` | 包内 ALH 三档补帧、非均匀相位、重复输入、容量拒绝、RGB 与张量转换 |

以下四个 .NET 8 工程也会随每轮回归执行，任一失败都会使脚本以非零状态退出。首次运行需要还原 NuGet 依赖。单独排查时可以在仓库根目录运行下表中的命令。

| 单独运行 | 主要检查 |
| --- | --- |
| `dotnet run --project _timebase_service_tests -c Release -- .` | 时间戳、丢帧时长、软硬编码尾帧与音轨裁剪 |
| `dotnet run --project _dedup_service_tests -c Release -- .` | 三种架构的原生库、变换相位、连续运动后停顿、回摆与微动 |
| `dotnet run --project _service_perf_tests -c Release -- .` | 转换一致性、故障注入、会话回收、缓存、两轮后端测速 |
| `dotnet run --project _rife_phase2_tests -c Release -- .` | 模型权重与网络结构、内存预算、设置迁移、测速缓存读写 |

后端直接引用应用服务，部分平台方法由 Roslyn 从源码提取并执行。Android 前台服务、唤醒锁和相册等边界使用测试替身。性能测试使用可控的计时器检查空闲释放时机，主机上的执行时间不能代表手机的推理速度。

## 检查通用 APK

需安装 Python 3、Android SDK Build Tools 和 JDK，配置 `ANDROID_HOME` 或 `ANDROID_SDK_ROOT`，将 Java 放在 PATH。脚本检查传入的 APK，修改生产代码后先重新构建。

```powershell
$apk = 'flutter_ui/build/ALHPro-Flutter-universal.apk'
pwsh -File tests/run.ps1 -Offline -Apk $apk
```

检查 APK 签名、包名、版本、最低系统、入口、三个架构、CPU 原生库的 16 KiB 页对齐、模型与资源。调试签名会明确显示。可用 `-SignerSha256` 指定期望的签名证书 SHA-256 指纹。该选项严格比较当前证书。签名轮换兼容性需要另做旧版本覆盖安装验证。

## 独立模拟器与实际导出

需有 Android SDK Emulator、Platform Tools、NDK 和一个专用 x86_64 AVD。媒体测试还需 PATH 中的 FFmpeg（带 libx264）和 ffprobe。推荐 API 34、1080×2340 竖屏、默认系统文件选择器和初始应用设置，AVD 不应存放个人资料。示例中的 `alh_p3` 换成实际的测试 AVD 名。

```powershell
pwsh -File tests/run.ps1 -Offline -Apk $apk -Avd alh_p3 -Starts 5 -Media
python -B tests/android_checks.py $apk --avd alh_p3 --starts 5 --media
```

设备检查新建无窗口、只读、无快照的实例，默认使用 5588 端口。端口被占用就退出，可通过 `-Port` 指定其他空闲偶数端口。脚本会核对进程、启动参数和 AVD 名，只操作本次启动的实例，退出时关闭它。仅指定 `-Avd` 会编译原生检查程序、运行从 APK 取出的 x86_64 库、安装 APK 并执行两轮冷启动和前后台切换。

冷启动次数可设为 1 到 20。每轮清空专用实例的日志后强制停止应用并冷启动，记录进程绑定、应用初始化、诊断读取、Activity 创建、显示首帧和设置返回的时间。各时间相对于 Android 启动请求，设备日志缺失的阶段会省略。首帧后还会检查实际 Flutter 页面和切回前台的进程号。系统报告超时时会额外收集 5 秒日志，即使稍后显示首帧仍算失败。常规回归按顺序执行，避免 Flutter 测试进程与模拟器争抢资源。

`-Media` 会在临时配置中操作首次启动页、关闭自动更新选项、授予通知权限，生成 2111×63 的全景图、63×2111 的竖向长图和 192×128、1 秒 12 fps 的 H.264/AAC 视频，通过文件选择器分别跑 2× 图片放大、补帧和视频超分。每项检查相册新增文件数、完整解码、尺寸和帧数，并将缩小后的 RGB 与源素材逐帧比较。补帧只比对保留的原始帧。竖向长图须命中分条 PNG 写入，视频须完成成片前两帧的回读对照，另核对每帧时间戳以及视频和音频时长。JPG 在默认 92、最低 1 和最高 100 三档额外检查相册文件的亮度量化表、尺寸和解码结果，最高档以横竖双图批量导出。另从 APK 提取 x86_64 版软件编码库，分别按 5120×2880@120、2160×2160@240 和 386×722@30 编码三帧色彩图案，独立解码后核对尺寸、帧数、亮度与色度。帧率为编码参数，测试不衡量实时吞吐。厂商硬件编解码器、GPU/NPU 调度、真实高刷新率、温控和长时间后台回收仍需对应真机验证。
