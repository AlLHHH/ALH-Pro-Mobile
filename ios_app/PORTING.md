# ALH-Pro-Mobile → iOS 移植清单

上游：AlLHHH/ALH-Pro-Mobile @ 87ffb29（v1.1.0，GPL-3.0）
原则：功能与界面保持原样，只做 iOS 适配。Dart 界面逐字保留，后端按同一
`alh/mobile` 通道在 iOS 上重新实现。

## 规模（实测）

| 部分 | 行数 | iOS 处理 |
| --- | --- | --- |
| Flutter Dart 界面 `flutter_ui/lib` | 9,276 | 原样复制，不改 |
| .NET 8 Android 后端 `ALHProMobile`（C#） | 46,655 | 按通道契约用 Swift/ObjC++ 重写 |
| Java 宿主 `FlutterHome.java` 等 | 1,020 | Swift 系统接口等价实现 |
| 模型（ncnn param/bin） | 57 MB | 原样随包（`models/`） |
| 原生库 | ncnn / rifewarp / alhift / alhhevc（.so） | 见下 |

## 通道契约（alh/mobile）

原生方法（Java 宿主）：screen、backgroundStatus、openBattery、
openNotifications、shareLog、sponsor、openUpdate、github、website、
thumbnail、saveSponsor、pick、permissions、export。

JSON 引擎方法（FlutterEndpoint.cs）：init、cacheAnnouncement、
changesSeen、accept、status、logs、cache、clean、cancel、answer、
pause、settings、reset、start。

## 步骤

- [x] 第 1 步：iOS 工程骨架 + Dart 界面原样接入 + 通道非处理部分
      （设置持久化、文件选择、缩略图、通知/相册权限、分享/导出日志、
      链接、常亮、缓存清理）+ GitHub Actions macOS 未签名 IPA 流水线。
      `start` 目前明确报错，不假装能处理。
- [x] 第 2 步：图片放大。ncnn 20261020 apple-vulkan xcframework
      （`tools/fetch_native_deps.sh` 拉取并 SHA 核对，裁剪 iOS 切片）+
      MoltenVK 1.4.2；C++ 核心 `ios/Runner/Native/alh_ncnn.cpp`
      （5 模型含 CUGAN 残差/prepad、分块羽化、x2 param、alpha 合成）
      + `alh_image.cpp`（模糊预缩、7 项后处理）；批量存相册。
      Linux 真实模型推理实测 21/21 PASS（`native_tests/`）。
- [x] 第 3 步：视频超分。AVFoundation 解码 → ncnn 逐帧 →
      AVAssetWriter/VideoToolbox（HEVC 优先、H.264 回退），VFR 源
      时间戳、AAC 音轨直通/重编码、分块上限、导出质量码率对齐
      上游、超限尺寸 approval 确认、成品存相册。
- [x] 第 4 步：RIFE 补帧（4.13-lite / 4.6，半分辨率光流 param、
      时间步平面、自定义 rife.Warp CPU 层复刻上游语义 + Vulkan
      shader）+ 去重/转场（`alh_dedup.cpp`，流式简化见下）。
- [x] 第 5 步：ALH Frame。**上游无源码**，按 `alh_api.h` ABI 从零
      重写 CPU 双向光流内核（`alh_frame.cpp`，三档位真实区分，
      指纹与上游档位表一致，build_tag 为
      `alhift-ios-rewrite-1.0 (ABI2)` 不冒充原版）；合成运动帧
      质心测试三档全过。效果不保证与原版逐像素一致，性能明显
      慢于原版宣称（无 NEON 优化）。
- [ ] 第 6 步：iOS 编译与真机验证（Swift/AVFoundation 代码尚未经
      Xcode 编译；GPU/MoltenVK 路径、编码器上限、发热/内存/后台
      行为待真机）与签名分发。用户指示先做全功能、暂不建仓库，
      故 CI 构建未跑。

## 已知差异（相对上游）

- 后处理 Blur 用可分离高斯替代 Skia 缩放模糊，强度接近非逐像素；
  模糊预缩 auto 因子量化为 1/0.5/0.25（上游连续因子）；图片
  模糊修复单步，未复刻两步 plan 与亮度恢复。
- 去重为无状态逐对判定 + Swift 流式时间轴，简化了上游状态序列
  引擎（内容帧率网格/相位对齐/窗口修正）；protect_small_motion
  与 mpdecimate 为近似判定。
- 无 GPU 探针/测速选后端：GPU 可用即用、失败整作业回退 CPU；
  tile 默认上限 512（上游按设备档位动态）。
- 视频超分审批用固定编码器天花板（4096 边/8.29M 像素）+ 内存
  预算，未做软件 HEVC 探测；批准缩小为超分后 resize。
- 性能档位只映射推理线程，未复刻帧间让速/温控节流。
- ALH Frame 为重写内核（见第 5 步）。

## iOS 等价适配（不能字面原样）

- 后台长时间处理：iOS 无 Android 前台服务；处理中保持前台+常亮，
  切后台靠系统宽限，进度通知照常发。
- 检查更新：保留 GitHub 版本检查与公告；下载 APK 安装改为打开
  发布页（iOS 不能侧载安装更新包，TestFlight/App Store 另走）。
- 电池优化/后台锁定设置项：iOS 无对应开关，入口改为打开系统设置，
  状态以低电量模式/通知权限反映。
- 软件 HEVC（Kvazaar）：优先 VideoToolbox 硬件 HEVC；超大尺寸
  兜底策略在第 3 步评估是否仍需移植 Kvazaar。

## 许可与商标

- 本体 GPL-3.0，第三方声明见 THIRD_PARTY_NOTICES.md，分发时须
  提供对应源码。
- 公开分发第三方修改版须按 TRADEMARK_AND_COMMERCIAL.md 改名、
  改包名、换图标、移除官方赞赏码；当前包名
  `io.github.yydxin.alhProIos` 已与官方不同，名称/图标/赞赏码
  在决定公开分发时处理。
