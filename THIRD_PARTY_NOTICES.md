# 第三方开源组件与模型许可声明（Third-Party Notices）

ALH Pro 手机版（`ALH-Pro-Mobile`）本体依据 **GNU General Public License v3.0（GPL-3.0）** 发布（全文见 [LICENSE](LICENSE)）。本软件内置或依赖以下第三方开源引擎、模型与开发库；所有第三方组件的著作权归其各自作者所有，并依其各自原开源许可条款使用与分发，不受本软件 GPL-3.0 协议的反向限制。

分发本软件源码或二进制包时，请保留本声明文件与 [LICENSE](LICENSE)。

---

## 1. ncnn（移动端神经网络推理框架）

- **项目地址**：https://github.com/Tencent/ncnn
- **随包文件**：`ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libncnn.so`
- **开源许可**：BSD 3-Clause License
- **版权归属**：Copyright (C) Tencent

## 2. Real-ESRGAN 与 Real-ESRGAN-ncnn-vulkan（图像/视频超分模型）

- **项目地址**：
  - https://github.com/xinntao/Real-ESRGAN
  - https://github.com/nihui/realesrgan-ncnn-vulkan
- **随包模型**：
  - `ALHProMobile/Assets/models/upx/realesr_animevideov3_x4.ncnn.{param,bin}`
  - `ALHProMobile/Assets/models/upx/realesr_animevideov3_x2.ncnn.param`
  - `ALHProMobile/Assets/models/upx/realesr_animevideov3_x3.ncnn.param`（复用 `x4.ncnn.bin`，末尾图内缩放到 3×）
  - `ALHProMobile/Assets/models/upx/realesrgan-x4plus.{param,bin}` 用于图片放大，沿用原始 ncnn 模型参数和权重。
  - `ALHProMobile/Assets/models/upx/realesr_general_x4v3.ncnn.{param,bin}`
  - `ALHProMobile/Assets/models/upx/realesr_general_x4v3_video_x2.ncnn.param` 在通用模型输出后增加双三次缩放和限幅，沿用原始权重。
  - `ALHProMobile/Assets/models/upx/realesr_general_x4v3_video_x3.ncnn.param` 在通用模型输出后增加 0.75× 双三次缩放和限幅，沿用原始权重。
- **开源许可**：BSD 3-Clause License（Real-ESRGAN 算法与权重）/ MIT License（realesrgan-ncnn-vulkan 封装与转换）
- **版权归属**：Xintao Wang 等 / nihui

### MIT License（realesrgan-ncnn-vulkan，2021 nihui）

```text
The MIT License (MIT)

Copyright (c) 2021 nihui

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

Source: https://github.com/nihui/realesrgan-ncnn-vulkan (MIT)
```

## 3. 4xLSDIRCompactR3 与 NomosUni 系列（轻量级写实/通用超分模型）

- **作者与版权**：Copyright (c) Philip Hofmann（Phhofm）
- **上游项目与模型发布页**：
  - https://github.com/Phhofm/models
  - https://github.com/Phhofm/models/releases/tag/4xLSDIRCompact3
  - https://github.com/Phhofm/models/releases/tag/2xNomosUni_span_multijpg
  - https://github.com/Phhofm/models/releases/tag/4xNomosUni_span_multijpg
  - https://github.com/Phhofm/models/releases/tag/2xNomosUni_compact_multijpg
- **随包模型**：
  - `ALHProMobile/Assets/models/upx/lsdir_compact_r3_x4.ncnn.{param,bin}`（及视频 2×/3× 缩放图 `lsdir_compact_r3_video_x2.ncnn.param`、`lsdir_compact_r3_video_x3.ncnn.param`）
  - `ALHProMobile/Assets/models/upx/nomosuni_span_x2.ncnn.{param,bin}`（2× SPAN）
  - `ALHProMobile/Assets/models/upx/nomosuni_span_x4.ncnn.{param,bin}`（4× SPAN）
  - `ALHProMobile/Assets/models/upx/nomosuni_compact_x2.ncnn.{param,bin}`（2× SRVGGNetCompact）
- **开源许可**：**Creative Commons Attribution 4.0 International（CC-BY-4.0）**
  - 许可证链接：https://creativecommons.org/licenses/by/4.0/
  - 法律文本：https://creativecommons.org/licenses/by/4.0/legalcode
  - 随附全文：`LICENSES/CC-BY-4.0.txt`
  - SPAN 网络架构参考实现（MIT License）：https://github.com/hongyuanyu/SPAN
- **修改说明**：随包模型由上游 `4xLSDIRCompactR3`（SRVGGNetCompact，64nf 16nc）、`2xNomosUni_span_multijpg` / `4xNomosUni_span_multijpg`（SPAN，经 `pnnx` 转 FP16 ncnn）及 `2xNomosUni_compact_multijpg`（官方 FP16 ncnn 权重，末尾补齐 `[0, 1]` Clip）封装以在 Android 端推理；未修改算法与训练权重本身。本声明同时作为 CC-BY-4.0 要求的修改说明。
- **版权归属与免责**：模型作者为 Philip Hofmann；本应用对模型的使用不代表作者对本应用的认可或背书；模型按“原样”提供，不附带任何明示或暗示担保。
- **上游模型说明**：`4xLSDIRCompactR3` 基于 LSDIR 合成退化训练（噪声图可试同族 CR3，本应用随包为 R3 变体）；`NomosUni` 系列基于 NomosUni 数据集配合多缩放/多 JPEG 压缩退化训练，适合通用写实、实拍及多场景画质增强。

## 4. Real-CUGAN 与 realcugan-ncnn-vulkan（超分模型）

- **项目地址**：
  - https://github.com/bilibili/ailab/tree/main/Real-CUGAN （Real-CUGAN 算法、权重与模型卡，bilibili/ailab）
  - https://github.com/nihui/realcugan-ncnn-vulkan （ncnn/Vulkan 推理封装与模型转换）
- **随包模型**：
  - `ALHProMobile/Assets/models/upx/realesr_cugan_up2x_denoise3x.ncnn.{param,bin}`（原生 2× 直接输出，`prepad=18`，`align=2`）
  - `ALHProMobile/Assets/models/upx/realesr_cugan_up3x_denoise3x.ncnn.{param,bin}`（原生 3× 直接输出，`prepad=14`，`align=4`）
  - `ALHProMobile/Assets/models/upx/realesr_cugan_up4x_denoise3x.ncnn.param`
  - `ALHProMobile/Assets/models/upx/realesr_cugan_up4x_denoise3x.ncnn.bin`
  - 对应上游 `models-se/up{2x,3x,4x}-denoise3x.{param,bin}`（权重来源与 SHA-256 校验见 `stage2_prep/assets/realcugan_up4x_denoise3x/CHECKSUMS.json` / 发布记录）
- **开源许可**：**MIT License**（Real-CUGAN 算法与权重：Copyright (c) 2022 bilibili；realcugan-ncnn-vulkan 封装与转换：Copyright (c) 2019 nihui）
- **版权归属**：bilibili/ailab 与 nihui
- **修改说明**：随包模型沿用上游 realcugan-ncnn-vulkan 的 ncnn 参数与权重，仅按本应用资产命名规则重命名；本应用实现了 reflect 预填充与对齐（`up2x`: 18/2，`up3x`: 14/4，`up4x`: 19/2）、`up4x` 残差叠加与量化输出等推理接入代码，未修改上游模型权重。
- **说明**：Real-CUGAN 用于图像/视频超分；本应用随包 `up2x/up3x/up4x-denoise3x`（去噪等级 3）变体，保留原模型 MIT 许可与版权声明。

### MIT License（Real-CUGAN，2022 bilibili）

```
MIT License

Copyright (c) 2022 bilibili

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### MIT License（realcugan-ncnn-vulkan，2019 nihui）

```
The MIT License (MIT)

Copyright (c) 2019 nihui

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 5. RIFE 与 rife-ncnn-vulkan（神经网络视频补帧模型）

- **项目地址**：
  - https://github.com/TNTwise/rife-ncnn-vulkan（Vulkan 版 RIFE 与 Lite 模型，MIT）
  - https://github.com/hzwer/Practical-RIFE（Practical-RIFE，MIT）
  - https://github.com/nihui/rife-ncnn-vulkan（算法与 `rife.Warp` 着色器，MIT）
- **随包模型与库**：
  - `ALHProMobile/Assets/models/video/rife413_flownet.{param,bin}`（**rife-v4.13-lite**，来自 TNTwise/rife-ncnn-vulkan `models/rife-v4.13-lite/`；bin 5,319,056 B，SHA-256 `0fcd7cb1c4fa3807c638d820056f1d1054000f3bb4efcd2fde837adfebee836b`）
  - `ALHProMobile/Assets/models/video/rife413_halfresflow.param`（由同一 `rife-v4.13-lite` 权重派生的半分辨率光流 + 全分辨率原图 Warp 图；不新增权重文件）
  - `ALHProMobile/Assets/models/video/rife46.{param,bin}`（RIFE v4.6）
  - `ALHProMobile/Assets/models/video/rife46_halfresflow.param` 复用 RIFE v4.6 权重，在半分辨率估计光流，按原尺寸重采样合成。两份 4.13 计算图把标量时间步广播改为显式时间平面。
  - `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/librifewarp.so`（光流重采样辅助算子，含 CPU 回退与移植自 TNTwise/nihui 的 Vulkan `rife.Warp` 着色器实现）
  - `ALHProMobile/Native/rife_warp/`（`rife.Warp` 原生源码、`warp.comp`、构建脚本与 `ncnn_include/` 头文件；ncnn 头文件来自 Tencent/ncnn tag `20260526`，BSD-3-Clause）
- **开源许可**：MIT License（RIFE 算法、实用模型与 rife-ncnn-vulkan 封装/着色器）
- **版权归属**：Zhewei Huang 等（Megvii Inc.）/ hzwer / nihui / TNTwise

### MIT License（TNTwise/rife-ncnn-vulkan 与 nihui/rife-ncnn-vulkan，2020 nihui）

```
The MIT License (MIT)

Copyright (c) 2020 nihui

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### MIT License（Practical-RIFE，2021 hzwer）

```
MIT License

Copyright (c) 2021 hzwer

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 6. ALH-Frame（`libalhift.so`，纯 CPU 光流补帧原生内核）

- **项目说明**：ALH-Frame 移动端原生光流补帧与帧级去重内核，支持跨帧运动估计、静止字幕保护和亚像素对齐（标签 `alhift-5.1+g83c733a7+abi2`）
- **随包文件**：
  - `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so`
  - `ALHProMobile/Native/alhift/{alh_api.h,alh_tiers.h,BUILD.txt,NEW-SHA256.json,README.md}`
- **开源许可**：Apache License 2.0
- **版权归属**：ALH-Frame 作者（AlLHHH）

## 7. SkiaSharp（2D 图像处理与像素管线）

- **项目地址**：https://github.com/mono/SkiaSharp
- Flutter 安装包通过 NuGet 引用 `SkiaSharp` v3.119.4，原生 MAUI 界面使用 `SkiaSharp` 和 `SkiaSharp.Views.Maui.Controls` v2.88.8。
- **开源许可**：MIT License（SkiaSharp）/ BSD 3-Clause License（Google Skia 底层引擎）
- **版权归属**：Microsoft Corporation / Xamarin / Google Inc.

## 8. .NET 与 .NET MAUI（应用运行时与跨平台框架）

Flutter 安装包采用 .NET 9，原生 MAUI 界面采用 .NET 8。

- **项目地址**：
  - https://github.com/dotnet/runtime
  - https://github.com/dotnet/maui
- **开源许可**：MIT License
- **版权归属**：.NET Foundation and Contributors / Microsoft Corporation

## 9. Flutter 与 Dart

- [Flutter 3.35.7](https://github.com/flutter/flutter/tree/3.35.7) 提供界面框架、Android 嵌入层和渲染引擎。本项目使用 Flutter SDK 随附的 Dart 运行时。
- [Flutter 许可全文](LICENSES/Flutter.txt)。其他随引擎及依赖提供的版权与许可声明保留在 Flutter 资源中。

## 10. ReLinker

- [KeepSafe/ReLinker](https://github.com/KeepSafe/ReLinker) 用于载入 Android 原生库，打包脚本使用 1.4.5 版本。
- [Apache License 2.0 全文](LICENSES/ReLinker.txt)。

## 11. Kvazaar

- [Kvazaar 2.3.2](https://github.com/ultravideo/kvazaar/tree/v2.3.2) 提供 HEVC 软件编码。版权归 Tampere University、ITU/ISO/IEC 及项目贡献者所有。
- [随包许可全文](ALHProMobile/Assets/Kvazaar-LICENSE.txt) 和 [Android 接口及构建脚本](ALHProMobile/Native/softhevc)。
- 三种架构使用 `libalhhevc.so`。构建时校验上游源码包的 SHA-256，并在本地编译副本中为训练文件的关闭操作增加条件判断，避免没有打开训练文件时重复释放互斥锁。

---

如对第三方组件的版权归属、许可文本或源码获取方式有疑问，请通过官方Q群 767832870 联系维护者。

## ArtCNN C4F32_DS

[ArtCNN](https://github.com/Artoriuz/ArtCNN), Copyright (c) 2024 João Chrisóstomo.
Distributed under the [MIT license](LICENSES/ArtCNN.txt). The C4F32_DS luma network is converted to ncnn with full-range BT.709 RGB conversion, bicubic chroma scaling and a second neutral C4F32 luma pass for 4×. See `tools/convert_artcnn.py` for the source digest and conversion.

## 12. ONNX Runtime（`onnxruntime-android` 1.32.0）与 QNN EP 插件（`com.qualcomm.qti:onnxruntime-android-qnn` 2.9.0）

- **项目地址**：
  - https://github.com/microsoft/onnxruntime
  - https://github.com/onnxruntime/onnxruntime-qnn
- **随包文件**：`lib/arm64-v8a/libonnxruntime.so` 与 `lib/arm64-v8a/libonnxruntime_providers_qnn.so`（打包时由 Maven Central 校验提取，C API 头文件置于 `ALHProMobile/Native/npu/include/`），用于高通 QNN Plugin EP（V2 API）及 Android NNAPI 硬件加速器路径
- **开源许可**：MIT License
- [ONNX Runtime 许可](LICENSES/ONNXRuntime.txt) 和 [第三方声明](LICENSES/ONNXRuntime-ThirdParty.txt) 来自上游 v1.32.0。[QNN EP 许可](LICENSES/ONNXRuntime-QNN.txt) 和 [第三方声明](LICENSES/ONNXRuntime-QNN-ThirdParty.txt) 来自上游 v2.9.0。

## 13. Qualcomm QNN Runtime（`qnn-runtime` 2.53.0，仅 arm64-v8a）

- **来源**：Maven Central `com.qualcomm.qti:qnn-runtime:2.53.0`
- 随包提供 Hexagon HTP 运行时及 V68、V69、V73、V75、V79、V81、V85 的 Stub 与 Skel 库。能否启用由设备和模型探测结果决定。
- Qualcomm Technologies, Inc. 的 AI Stack License 和第三方声明随 AAR 提供，APK 内原文位于 `assets/flutter_assets/assets/legal/QNN-LICENSE.pdf` 与 `QNN-NOTICE.txt`。

## 14. Google LiteRT（2.5.0）与 MediaTek / Google Tensor NPU Runtime（仅 arm64-v8a）

- **项目地址**：https://github.com/google-ai-edge/LiteRT
- **来源**：Google Maven（`com.google.ai.edge.litert:litert:2.5.0`、`litert-npu-runtime-mediatek:2.5.0`、`litert-npu-runtime-google-tensor:2.5.0`）
- **随包文件**：`lib/arm64-v8a/libLiteRt.so`、`libLiteRtCompilerPlugin_MediaTek.so`、`libLiteRtDispatch_MediaTek.so`、`libLiteRtCompilerPlugin_google_tensor.so`、`libLiteRtDispatch_GoogleTensor.so`（自包含最小 C ABI 声明头置于 `ALHProMobile/Native/npu/litert_include/litert_c_abi.h`）
- **开源许可**：Apache License 2.0
- **版权归属**：Copyright (c) Google LLC
- APK 内 `assets/flutter_assets/assets/legal/` 目录下以 LiteRT、MediaTek、GoogleTensor 开头的 LICENSE 和 NOTICE 文件来自各自的 AAR。

## 15. Kyant Backdrop 2.0.2（AndroidLiquidGlass）

- [项目主页](https://github.com/Kyant0/AndroidLiquidGlass) · Copyright 2025 Kyant
- [Apache License 2.0](LICENSES/Kyant-Backdrop.txt)
- Android 13 及以上的 Flutter 底栏使用 Maven Central 发布的 `io.github.kyant0:backdrop-android:2.0.2`。打包保留原始 Android 着色器运行时、缓存及着色器程序，移除未使用的 Compose 界面类。应用自行实现 Flutter 纹理桥接、手势、布局和图层合成。

## 16. rife.cpp（0.2，仅 arm64-v8a）

- **项目地址**：https://github.com/playeriv65/rife.cpp
- **随包文件**：`ALHProMobile/Platforms/Android/libs/arm64-v8a/librife.so`，模型 `ALHProMobile/Assets/models/video/rife-4.25.lite-exits.gguf`
- **开源许可**：Apache License 2.0（[全文](LICENSES/rife.cpp.txt)，[声明](LICENSES/rife.cpp-NOTICE.txt)）。模型权重由 Practical-RIFE 4.25.lite 微调，MIT License，Copyright (c) 2021 hzwer
