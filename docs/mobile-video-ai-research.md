# 手机视频超分与补帧：同类软件调研

调研日期：2026-12-24。以下只记录能从官方文档、源码仓库或开发者技术文章核实的做法与数据；厂商宣传和开发者自测数据单独标明，不当作独立评测。

## 一、先看结论

同类产品大致分成三条路：

1. 本机 GPU / NPU 批处理或实时播放：Video2X Android、OnDevice Video Enhancer、LilacAnime、Anime4K（mpv 着色器）、rife-ncnn-android。
2. 系统级功能：三星 Instant Slow-mo 在本机相册生成中间帧；Google Pixel Video Boost 采用本机预处理加云端重算。
3. 云端 / 在线工具：美图 Wink（wink.cn 与 wink-cli 都是上传后云处理）、Topaz Mobile 视频（与云视频额度绑定），以及剪映、CapCut 的手机端付费 AI 画质功能。

速度上的共同点很一致：补帧和轻量超分跑 GPU（Vulkan / OpenGL ES），重模型再考虑 NPU 或云端；几乎没有人用 2 线程 CPU 跑重模型。效果上的共同点也很一致：重模型（Real-ESRGAN、CUGAN、GPT 类修复）画质好但极慢，必须靠 GPU/NPU 或云端；轻量模型和着色器能做到实时或接近实时，但只适合干净、分辨率已经够高的片源。

## 二、同类软件逐项拆解

### 1. Video2X for Android（开源，本机，最接近我们的导出型产品）

来源：[peanutandwine/video2x-android](https://github.com/peanutandwine/video2x-android)

调用方式：

- 把桌面版 video2x 的 `libvideo2x` 核心直接编成 `arm64-v8a`，JNI 桥接，Jetpack Compose UI，前台服务跑任务。
- 依赖链：FFmpeg（解复用、滤镜子进程、封装）＋ ncnn（超分、补帧）＋ libplacebo / glslang（Anime4K GLSL 着色器）＋ x264（软件编码兜底）。
- 硬件编解码用 MediaCodec（H.264/H.265），自动协商像素格式和分辨率上限，不行就退回 libx264 / MPEG-4。
- 模型全部内置：Real-ESRGAN 4 组、Real-CUGAN 18 个组合、Anime4K 7 个着色器、RIFE v4 系列 5 个模型；APK 约 178 MB，其中约 154 MB 是模型。
- 强依赖 Vulkan 1.1，无 Vulkan 不能运行。

实测速度（作者在一加 Ace 5，骁龙 8 Gen 3，16 GB 上测得，来源为 App 自身日志）：

| 算法 | 参数 | 输出分辨率 | 实测 |
|---|---|---|---|
| RIFE | 补帧 | 1440×2560（同输入） | 1838 帧 / 34.9 秒，约 53 fps |
| Anime4K | 超分 2× | 2880×3840 | 1272 帧 / 156.7 秒，约 8.1 fps；热节流后从 9.5 fps 掉到 6.1 fps |
| Real-ESRGAN | 超分 2× | 2880×3840 | 约 5.5 秒/帧，约 0.18 fps |
| Real-ESRGAN（图片） | 超分 2× | 2072×2712 | 4.5 秒/张（含首次加载和 PNG 编码），纯推理 2.75 秒 |

作者也写了已知限制：只在单台设备验证过，不同 SoC 的 Vulkan 驱动和 MediaCodec 行为差异很大；Real-ESRGAN / Real-CUGAN 的慢是模型本身的成本；长时间满载一定会热节流。

### 2. OnDevice - Video Enhancer（闭源商业 Android 应用，100% 本机）

来源：[开发者技术文章](https://dev.to/nabil_aman_/running-real-esrgan-and-nafnet-on-android-engineering-a-100-on-device-ai-video-upscaler-5c1o)、[Google Play](https://play.google.com/store/apps/details?id=com.nabil.ondevice.videoenhancer)

调用方式：

- 解码：MediaCodec；推理：ONNX Runtime，模型跑在手机 GPU / NPU 上；编码：MediaCodec H.264 ＋ MediaMuxer，保留音频。
- 模型是“瘦身版”组合：Real-ESRGAN Compact 4×（4.8 MB，FP16）、NAFNet Unblur 1×（87.5 MB）、MobileSR 2×（7.6 MB）、AnimeSharp 2×（线稿修复）、MobileClear 1×（拉普拉斯锐化 DSP，不走神经网络）。
- 内存控制：逐帧背压流水线，一帧解码后直接拷进 ONNX 输入张量，推完直接送硬件编码器输入面再释放，峰值内存不随视频时长增长。
- 任务控制：前台服务 ＋ WakeLock ＋ Android Game Mode（`android.game_mode_config`）。

开发者给出的平均单帧耗时（属于自报数据，测试分辨率、模型细节未完整公开，不能和 Video2X 的完整 Real-ESRGAN 直接横比）：

| 芯片 | 档位 | 模型 | 单帧耗时 | 10 秒 30 fps 片段耗时 |
|---|---|---|---|---|
| 骁龙 8 Gen 3 | 旗舰 | Real-ESRGAN Compact 4× | 约 85 ms | 约 25.5 秒 |
| 骁龙 8 Gen 2 | 旗舰 | MobileSR 2× | 约 32 ms | 约 9.6 秒 |
| 天玑 9200+ | 旗舰 | NAFNet Unblur 1× | 约 140 ms | 约 42 秒 |
| 骁龙 778G | 中端 | MobileSR 2× | 约 65 ms | 约 19.5 秒 |
| Helio G99 | 入门 | MobileClear 1×（DSP） | 约 8 ms | 约 2.4 秒 |

这张表最值得注意的是骁龙 778G 那一行：轻量 2× 模型约 65 ms/帧，也就是约 15 fps，10 秒 30 fps 片段半分钟就能完成。对比第一位用户日志里 778G 上用通用模型跑 4K 超分约 70 秒/帧，差距主要来自模型大小、输出尺寸和推理后端，不是单纯“手机太慢”。

### 3. LilacAnime for Android（开源，本机实时播放型）

来源：[wsun1023/LilacAnime-android](https://github.com/wsun1023/LilacAnime-android)

调用方式：

- Media3 ExoPlayer 零拷贝（`SurfaceTexture`）＋ 自写 C++ 原生 GPU 渲染器，不经过 CPU 整帧回传。
- 补帧：RIFE 4.6 UHD，ncnn Vulkan FP16。模型只推光流和遮挡掩码，然后用 5-tap Catmull-Rom 在 1080p 原像素上直接 warp，避免先把整帧缩小再放大。
- 推理分辨率可选 320p（内部 512×288）或 360p（576×320）。
- 传统光流回退：Vulkan 异步 Compute（`AHardwareBuffer` 零拷贝，约 1.5 ms）以及 GLES 3.2 Compute 回退。
- 超分：Qualcomm SGSR 1 着色器，走硬件 `textureGather`，可选关闭 / GSR 放大 / GSR 更锐。
- 安全阈值：AI 推理平均耗时持续超过 50 ms、且掉帧持续 4 秒以上，自动关闭 AI 补帧改用基础光流补帧并提示。

实测数据（README 标注为 Adreno 830 上 24 fps 片源）：

| 档位 | 内部推理尺寸 | 实测耗时 | 结果 |
|---|---|---|---|
| 320p（推荐） | 512×288 | 24～28 ms/帧 | drop=0，100% AI，可输出 60/90/120 fps |
| 360p | 576×320 | 33～36 ms/帧 | 偶发小幅掉帧，适合顶级旗舰 |

这个方案适合“实时播放/预览时给 24 fps 动画补到 60/120 fps”，不是导出型方案，但它的思路可以直接借用：低分辨率光流 ＋ 原分辨率 warp ＋ GPU 零拷贝 ＋ 慢就自动降级。

### 4. Anime4K 与 rife-ncnn-android

- Anime4K：[Tama47/Anime4K](https://github.com/Tama47/Anime4K) 是一套 GLSL 着色器，面向原生 1080p 动画实时放大到 4K，作者明确说它不是 SRGAN 的替代，低分辨率极差片源效果差，传统 SRGAN/waifu2x 更强但达不到实时。Android 上通过 mpv 等播放器加载着色器使用。
- rife-ncnn-android：[zyhector/rife-ncnn-android](https://github.com/zyhector/rife-ncnn-android) 把 nihui 的 `rife-ncnn-vulkan` 编到 Android，通过 adb 在终端里跑；说明补帧这条线在 Android 上用 Vulkan 已经是成熟做法。
- MediaDroid（开源 Android 视频编辑器）也在做 [ncnn + Vulkan 的 RIFE 插帧](https://github.com/Hawkynt/MediaDroid/issues/223)，并让播放器根据自测选择 480p/576p/720p/1080p 的推理尺寸。

### 5. 三星 Instant Slow-mo（系统本机方案）

来源：[Samsung 官方支持页](https://www.samsung.com/ru/support/mobile-devices/how-to-generate-slow-motion-video-from-a-clip-on-samsung-galaxy-s24/)

- 官方说明：在相册里对设备内的任意视频长按，选择编辑 → 速度 → 1/4，AI 自动分析视频并生成额外帧，让慢放平滑清晰；可保存原片或副本。
- 支持范围：分辨率 1280×720 至 3860×2160，帧率 24～60 fps。
- 官方页面没有提到上传云端，描述为在设备内存中的片段上直接处理；具体模型、推理后端和速度未公开。
- 体验上的优势是入口极简、与相册/系统播放器打通、结果即时可见；效果定位是“把普通视频平滑慢放”，而不是通用超分工具。

### 6. Google Pixel Video Boost（系统混合方案：本机＋云端）

来源：[Google 官方博客](https://blog.google/products-and-platforms/devices/pixel/how-to-use-video-boost-pixel-8-pro/)、[Pixel 支持页](https://support.google.com/pixelcamera/answer/14257322?hl=en-NZ)

- 官方明确说这是混合方案：拍摄和实时处理（Live HDR+、防抖等）在本机 Tensor 芯片完成；随后把一份临时视频传到 Google Photos 云端做重处理，完成后通知用户。
- 原始视频可以立刻分享，“Boosted”版本需要等云端处理完成；开 Wi-Fi 和 Google Photos 自动备份能加快等待；输出可选 4K 或 Full HD、10-bit HDR。
- 官方原话是“流程从设备开始，然后转到云端，云端能做一些设备上做不到的优化”。
- 意义：连 Google 都把最重的视频计算放云端，换来画质和功耗；这对我们的“手机上跑 4K 重模型”预期是一个很实际的参照。

### 7. Wink / Topaz / CapCut（商业工具）

- 美图 Wink：官网 [视频补帧](https://wink.cn/video-frame-interpolation)、[视频超分辨率](https://wink.cn/video-upscaler) 都是上传视频后在线处理；官方 GitHub [meitu/wink-cli](https://github.com/meitu/wink-cli) 写明它是“图片和视频云处理的命令行工具”，流程是上传、任务投递、轮询、结果链接导出；`video_frame` 是视频补帧，`video_repair` 是全能修复（图片/视频，Pro 单帧）。云处理的好处是模型可以很大，坏处是上传、网络、额度和隐私。
- Topaz：[Topaz for Mobile - Video](https://www.topazlabs.com/mobile/video) 官方定价页把移动端视频放在含每月云端视频额度的套餐里（Topaz for Web - Video 29 美元/月含 200 个云视频额度；Studio 499 美元/年含 300 个云视频额度）；桌面端 Topaz Video 才是无限本地渲染。公开页没有说明移动端视频能否完全本地离线跑。
- CapCut / 剪映：[CapCut 官方教程](https://www.capcut.com/resource/how-to-choose-a-video-upscaler-setting-and-check-real-detail-in-capcut) 中，Enhance quality 在桌面端（Windows/macOS）运行，提供 HD / UHD / 4K，4K 最高 60 fps，需要足够的 GPU/CPU；手机端在 Adjust > Video quality，2K/4K 只在设备、原始素材、地区和版本都支持时才出现，AI 功能需要订阅。官方也提醒：放大后要看发丝边缘、人脸、文字帧间是否闪烁、文字/数字是否被 AI 改写、暗部是否新增噪点；低分辨率或重压缩素材提升有限，过度锐化会“塑料感”。这些检查标准和我们该做的验收项完全一致。

### 8. NPU 与论文侧的参考

- [Qualcomm AI Hub Real-ESRGAN-x4plus](https://aihub.qualcomm.com/models/real_esrgan_x4plus)：官方模型卡显示浮点权重 63.9 MB，INT8 权重（w8a8）16.7 MB，输入 128×128；说明 NPU 路线的直接收益是模型体积和算力效率，但要处理量化和算子支持。
- [NAWQ-SR（IEEE TMC / arXiv 2212.09501）](https://ar5iv.labs.arxiv.org/html/2212.09501)：针对手机 NPU 的超分框架，用混合精度（INT8 / A16W8）＋运行时动态范围估计；论文摘要给出相对 MobiSR（异构 CPU/GPU/NPU）平均 7.9×、相对 SplitSR（CPU）3×、相对 XLSR（NPU）1.91× 的加速；相对统一 INT8 NPU 设计平均快 3.2× 且 PSNR 高 0.39 dB。论文特别指出的坑是：直接把超分模型压到 INT8，即使 PSNR 只掉 0.1 dB，纹理和颜色也可能出现明显不自然的伪影。也就是说 NPU 不是简单换个后端，必须做混合精度和逐层验证。

## 三、横向对比：调用、速度、处理、效果

| 方案 | 处理位置/接口 | 主要后端 | 速度量级 | 画质/效果定位 | 主要代价 |
|---|---|---|---|---|---|
| Video2X Android | 本机导出，JNI 调 libvideo2x + FFmpeg + MediaCodec | ncnn Vulkan、libplacebo GLSL、x264 兜底 | RIFE 约 53 fps；Anime4K 2× 约 8 fps；Real-ESRGAN 2× 约 5.5 秒/帧（SD 8 Gen 3） | Anime4K 快而锐；Real-ESRGAN 细节最强但慢 | 仅测一机；Vulkan/MediaCodec 兼容性；热节流 |
| OnDevice Video Enhancer | 本机导出，ONNX Runtime + MediaCodec | GPU/NPU（ONNX） | 轻量 MobileSR 2× 约 32～65 ms/帧；Compact Real-ESRGAN 4× 约 85 ms/帧（开发者自报） | 多种模型按场景选：纹理、去模糊、线稿、纯 DSP | 闭源；数据为开发者在不同机型上的自报值 |
| LilacAnime | 本机实时播放，ExoPlayer + 原生渲染 | ncnn Vulkan FP16、Vulkan/GLES Compute、SGSR 着色器 | RIFE 320p 内部推理 24～28 ms/帧（Adreno 830）；传统光流约 1.5 ms | 实时 1080p 直接 warp，60/90/120 fps；画质不是重模型修复 | 播放器场景；重模型不适用 |
| 三星 Instant Slow-mo | 系统相册本机 | 未公开（Galaxy AI 本机） | 官方未公布；交互上接近即时 | 720p～4K、24～60 fps 输入，1/4 慢放生成中间帧 | 仅限部分机型/格式；不可控模型 |
| Pixel Video Boost | 本机预处理 + 云端 | Tensor G3 + Google 云端 | 需上传和排队，非即时 | 夜景降噪、防抖、细节、4K/10-bit HDR 强 | 上传、隐私、等待、依赖 Google Photos |
| Wink / Topaz 云端 | 上传云端/API | 云端 GPU | 受上传和排队限制 | 重模型修复、超分、补帧，效果好 | 付费额度、网络、隐私 |
| CapCut 桌面/手机 | 桌面本机 GPU/CPU；手机端功能按机型和订阅开放 | 未在教程中公开 | 桌面 4K 60 fps；手机未公开 | 面向剪辑的 AI 增强，官方强调逐帧检查伪影 | 会员；手机能力受设备和地区限制 |

## 四、对我们的直接启发

结合 1.1.1 的现状和最近两份用户日志，可以按优先级考虑：

1. **重模型不要默认跑在 2 线程 CPU 上。**
   Video2X 强制 Vulkan，Lilac 用 Vulkan FP16 把 RIFE 跑到 24～28 ms/帧，OnDevice 把 ONNX 跑在 GPU/NPU 上。我们 1.1.1 刚补了 2→4→6 线程探测和 8 核判定，方向对，但只能算过渡方案。下一步应在“真实 tile 尺寸”（如 384×384 / 512×512）而不是 128×128 或 257×257 小探针上比较 GPU 与 CPU，并把 Adreno 830/840 的 GPU 门槛从固定 1.20× 重新评估。第二位用户的 SM8850 日志里，GPU 在 257×257 探针上已经快 14%，却因为不到 20% 被筛掉；对手在更老的骁龙 8 Gen 3 上都能靠 Vulkan 跑完整 Real-ESRGAN。

2. **把解码、色彩转换、分块、推理、编码尽量留在 GPU 上。**
   Lilac 的 `SurfaceTexture` 零拷贝和 `AHardwareBuffer`，OnDevice 的“一帧解码→直接写张量→直接送编码器输入面→释放”都是围绕零拷贝和恒定内存做的。我们目前大量在 BGRA `SKBitmap`、`float[]`、I420 字节数组之间来回拷贝，CPU 线程和内存带宽都被吃掉不少。可以先挑一条最小链路做原型：MediaCodec 解码到 Surface → Vulkan/GLES 做 YUV↔RGB 与分块 → ncnn Vulkan 或 GPU 着色器处理 → MediaCodec 输入 Surface。

3. **模型要分档，轻量档是走量的关键。**
   对手普遍同时提供“实时/轻量”和“高质量/重模型”两档：Anime4K、SGSR、MobileSR 2×、ArtCNN 属于轻量；Real-ESRGAN、CUGAN、NAFNet 属于重模型。第一位 778G 用户的 4K 超分选择“通用”导致约 70 秒/帧，如果提供并默认推荐“动漫轻量 2×”或“快速 2×”，再在 4K 重模型前提示耗时/建议降到 1440p 或拆短片，体验会好很多。可以在导出前用已测得的每帧耗时给出真实参考（不要百分比，不要假预计时间）。

4. **实时预览可以借鉴“低分辨率光流＋原分辨率 warp”。**
   我们的 RIFE 已经做半分辨率光流，但 Lilac 把推理降到 320p/360p 再在 1080p 上 warp，能稳定 24～28 ms/帧。如果后续做“预览/实时补帧”模式，这条路比整帧超分轻得多；同时保留自动降级（超过阈值切回普通光流/原帧并明确提示），避免低端机卡死。

5. **NPU 值得做，但先做轻量模型和混合精度。**
   NAWQ-SR 说明 NPU 能带来数倍加速，但直接 INT8 会出纹理/颜色伪影；Qualcomm AI Hub 已有 NPU 版 Real-ESRGAN 模型可参考。现实路线是：先把 ArtCNN / 轻量 2× / RIFE 中的一个模型用 QNN 或 ONNX Runtime NNAPI 跑通，做 FP16/混合精度对拍（像我们现在做 GPU 校验一样逐像素/PSNR 比较），再决定是否推广到重模型。

6. **编码兼容性要继续兜底，并给用户降档选择。**
   Video2X 也承认 MediaCodec 在 SoC 间差异大，并保留 libx264 软件兜底；OnDevice 用硬件 H.264 但靠一帧背压降内存。我们已经加了内置 HEVC 软件编码回退，接下来可以在 4K + 高倍补帧发现硬件编码器不支持时，明确提示“输出会改为软件编码，速度会明显变慢，是否继续/改为 1080p”，而不是默默跑很久或直接失败。

7. **效果验收口径可以抄 CapCut 的检查清单。**
   同一段 10 秒素材做原片、普通导出、增强导出三版；定格看发丝/人脸边缘有没有塑料感、帧间有没有闪烁、暗部是否新增噪点、画面里的文字和数字有没有被改；动起来看有没有果冻/重影。这比只看 PSNR 更接近用户真实感受。

## 五、建议的下一步实验（拿到真机后）

1. 在 SM8850（第二位用户机型）上用同一段 1440×1080 60 fps 21 秒视频，对比：CPU 2 线程 / 4 线程 / 6 线程 / 强制 GPU Vulkan，记录每帧耗时、tile 尺寸、内存和温度；据此改自动后端门槛。
2. 用 SNPE/QNN 或 ONNX Runtime NNAPI 跑通一个最轻的 2× 模型（先做离线对拍），确认画质和量化误差可接受。
3. 做一个解码→GPU→编码的零拷贝原型（哪怕只支持固定尺寸和单一模型），先测出拷贝开销到底占多少。
4. 给 4K 或高倍补帧重任务加“耗时提示/降档建议”（基于前几帧实测速度，不显示百分比，不伪造 ETA），降低用户挂一夜的预期落差。
