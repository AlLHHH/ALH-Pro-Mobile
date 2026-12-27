# Android 客户端开发指南

[返回项目首页](../README.md)

发布包采用 Flutter 界面。Android 入口为 `com.alhhh.alhpro.FlutterHome`，复用 Android 工程中的模型推理、媒体编解码、任务服务和相册保存。Flutter 构建使用 .NET 9 和 SkiaSharp 3，以支持 16 KB 内存页。根目录的 `publish.ps1` 用于原生 MAUI 界面，仍使用 .NET 8。构建 Flutter 安装包请使用本目录的 `build.ps1`。

## 准备环境

在 Windows 上使用 PowerShell 7。可用 `dotnet --version` 和 `dotnet workload list` 检查当前 SDK 和工作负载。多个 SDK 并存时，将所用 SDK 的目录放在本次构建进程的 PATH 首位。

| 工具 | 版本与配置 |
| --- | --- |
| Flutter | 3.35.7，Dart 3.9.2。将 `FLUTTER_ROOT` 指向 Flutter SDK 根目录，并将其 `bin` 加到 PATH。 |
| .NET | .NET 9 SDK 与 `maui-android` 工作负载，验证版本为 SDK 9.0.321。 |
| Android | SDK Platform 35、Build Tools 35、Platform Tools，设置 `ANDROID_HOME`。 |
| Java | JDK 17，设置 `JAVA_HOME`。 |
| 可选原生工具 | 重编 HEVC 库使用 NDK 29.0.14206865 和 CMake 3.22.1。 |

推理模型和三种架构的应用原生库均在仓库中。首次打包需要下载 Flutter Android 引擎、Dart 和 NuGet 依赖。脚本会从 Maven Central 和 Google Maven 获取 ReLinker、Kyant Backdrop 及 ARM64 所需的 ONNX Runtime、QNN 和 LiteRT 运行库，验证 SHA-256 后解包。使用 `-NoQnnRuntime` 可跳过全部 ARM64 附加推理运行库。

重编像素和推理桥接库可在项目根目录运行 `tools/build_pixfast.ps1` 和 `tools/build_npu.ps1`，用 `-NdkRoot` 指定 Android NDK 29.0.14206865 所在目录。

## 打包

从仓库根目录执行。多个架构共用中间目录，请串行运行。

```powershell
dotnet workload restore .\ALHProMobile\ALHProMobile.csproj
flutter precache --android
.\flutter_ui\build.ps1 -Arch universal
```

默认输出文件为 `flutter_ui/build/ALHPro-Flutter-universal.apk`。只需要一个架构时可将 `universal` 换成 `arm64`、`arm` 或 `x64`。脚本会复制图标、群二维码、赞赏码、开源许可证与第三方声明，合并启动入口，打包 Flutter AOT 与 Android 主机，并检查 APK 内的模型依赖库、Flutter 入口和架构。已安装依赖且锁文件未变时可以使用 `-SkipPub`。

应用包名为 `com.alhhh.alhpro`，最低 Android API 24。打包脚本默认使用本机 Android 签名配置。官方发布包另行使用 Android Build Tools 的 [apksigner](https://developer.android.com/tools/apksigner) 轮换签名，最低轮换版本为 API 28，旧版系统通过 v2 签名兼容。仓库不含签名私钥。自行签名的包通常无法直接覆盖仓库发布包。

## Android 液态玻璃底栏

Android 13 及以上的常规动效模式使用 [Kyant Backdrop](https://github.com/Kyant0/AndroidLiquidGlass) 的 Android 渲染运行时。构建脚本从 Maven Central 下载并校验 `io.github.kyant0:backdrop-android:2.0.2`，从 AAR 保留未改写的运行时、着色器缓存与 AGSL 程序。版本升级时须复核 `ShadersKt` 中的程序和参数，以及 `AndroidRuntimeShader` 的调用依赖。

`lib/kyant_dock.dart` 从页面图层读取底栏后方的局部内容，另传图标和文字透明蒙版。手势、切页和无障碍语义由 Flutter 保留。`android/KyantDock.java` 使用原库的折射、色散与高光，在 Android 硬件画布上合成纹理。这里没有嵌套 Compose 界面。兼容模式沿用 Flutter 路径，关闭玻璃或高对比度时使用纯色，减少动画时保留静态玻璃。

可在 Android 13 以上设备查看 `adb logcat -s ALHKyant`，成功提交首帧后会打印实际的 Backdrop 渲染类。检查滚动、拖动、应用退到后台后恢复及玻璃开关。静止时不应有持续的截图或轮询。

## 本地验证

在仓库根目录用 PowerShell 7 执行 `pwsh -File tests/run.ps1 -Coverage`，可连续运行静态分析、后端回归和 Flutter 测试。首次使用先按上文准备 Flutter 资源。[测试说明](../tests/README.md)包含乱序复测、通用 APK 检查、独立模拟器、原生补帧与相册导出验证。

先完成上面的资源准备与打包，再运行以下命令。

```powershell
dotnet run --project .\tests\InferenceLifecycle\InferenceLifecycle.csproj -c Release
Push-Location flutter_ui
try {
    dart analyze lib test
    flutter test --no-pub
} finally {
    Pop-Location
}
```

修改视频逻辑后，建议使用含音频、重复帧、局部运动和连续运动的短片，检查帧数、时间戳、分块接缝及中途取消后的文件清理。模拟器可覆盖 CPU 路径。Vulkan、厂商硬件编解码器、温控和后台回收需要在对应设备上验证。

## 代码导航

| 入口 | 作用 |
| --- | --- |
| [lib/main.dart](lib/main.dart) 和 [lib/engine.dart](lib/engine.dart) | 页面、参数恢复、批量任务、进度和取消。 |
| [lib/updates.dart](lib/updates.dart) 和 [lib/update_dialog.dart](lib/update_dialog.dart) | 查询 [GitHub 最新正式版](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)，请求失败时读取同一仓库的官方发布页跳转。用数字比较三段版本号，忽略预发布版本。 |
| [lib/dock_lens.dart](lib/dock_lens.dart) | 底栏拖动时只变换选中位置的矢量图标。页面选择直接生效，不依赖滚动动画。 |
| [android/FlutterHome.java](android/FlutterHome.java) | 通过 `alh/mobile` 通道接收请求，调用系统文件选择器、通知设置和分享面板。 |
| [FlutterEndpoint.cs](../ALHProMobile/Platforms/Android/FlutterEndpoint.cs) | 应用内 Android Provider，连接 Flutter 与 .NET 服务。 |
| [VideoService.cs](../ALHProMobile/Services/VideoService.cs) 和 [MediaFrameIO.cs](../ALHProMobile/Services/MediaFrameIO.cs) | 解码、推理、编码、音轨和时间戳。 |
| [InferenceMemoryPolicy.cs](../ALHProMobile/Services/InferenceMemoryPolicy.cs) 和 [VideoTileReuse.cs](../ALHProMobile/Services/VideoTileReuse.cs) | 内存预算、分块、相邻画面的精确区域比较和缓存回收。 |
| [Native](../ALHProMobile/Native) | ALH Frame 版本记录、RIFE Warp 与软件 HEVC 的重编脚本。 |

四种工具各自维护输入、参数和最近一次运行状态。原生服务一次只接受一个任务。任务运行时，其他工具可以准备输入，进度、控制和本次日志只显示在发起页。会重置模型会话的设置推迟到任务结束后应用。

四种工具均免费。全部文件保存成功才计一批，累计每三批有一次 50% 的赞助提醒机会。只有用户在处理结果中点「知道了」才可能显示，打开或分享结果时跳过。提醒出现后至少间隔 24 小时，点「下次再说」从点击时起计 24 小时。成功跳转到爱发电、成功保存赞赏码或连续在前台查看赞赏码大图满 5 秒，均会暂停提醒 7 天。计数与提醒时间只保存在本机。

[通用模型的视频 2× 参数](../ALHProMobile/Assets/models/upx/realesr_general_x4v3_video_x2.ncnn.param) 复用 4× 权重和完整输入，在原输出末尾增加双三次缩放与限幅。传回应用的像素数减少 75%，主干卷积计算量不变。自动模式会先验证 GPU 输出，再根据测速选择设备。

「运动模糊」在视频超分和设置之间。快速模式通过局部块匹配估算移动方向，高质量 (ALH) 模式使用双向光流生成曝光期间的多个时间采样。两种模式都按原时间轴每帧输出一张画面，遇到切镜、长时间停顿或片尾会结清当前曝光，默认保留音轨。当前需要偶数宽高。

- 模糊率控制拖影长度，默认 50%。融合效果控制模糊画面的占比，默认 80%。任一项为 0% 时仍会重新编码，但跳过模糊计算。
- 向前沿运动方向延伸，向后在物体身后留下拖影。前后模式在 50% 时保留自然短拖影，在 100% 时最多向两侧各延伸一帧。建议先试短片，快速移动、遮挡或细线可能导致局部重影。

若系统编码器无法处理目标尺寸，视频超分会在内存与编码规格允许时尝试内置 HEVC。仍需调整输出尺寸时，服务先把拟用尺寸交给界面确认。性能模式只调整任务节奏，所有档位保留内存保护。

## 后续更新

更新应用版本时，同步修改项目和 Flutter 清单的用户可见版本与 Android 内部版本号。发布正式版使用如 `v1.0.1` 的三段式标签，并将通用 APK 命名为 `ALH-Pro-Mobile.apk`。在同一标签下替换附件不会触发版本升级提示。旧包用户须通过原发布页手动下载首个带有检查更新功能的安装包。
