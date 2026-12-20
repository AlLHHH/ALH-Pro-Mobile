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
  - `ALHProMobile/Assets/models/upx/realesr_general_x4v3.ncnn.{param,bin}`
- **开源许可**：BSD 3-Clause License（Real-ESRGAN 算法与权重）/ MIT License（realesrgan-ncnn-vulkan 封装与转换）
- **版权归属**：Xintao Wang 等 / nihui

## 3. 4xLSDIRCompactR3（轻量级实景超分模型）

- **算法来源**：LSDIR（Large Scale Dataset for Image Restoration）紧凑型超分架构（Compact / SRVGGNetCompact）
- **随包模型**：`ALHProMobile/Assets/models/upx/lsdir_compact_r3_x4.ncnn.{param,bin}`
- **开源许可**：遵循上游模型发布条款与兼容开源许可（OpenModelDB / 社区开源权重）

## 4. RIFE 与 rife-ncnn-vulkan（神经网络视频补帧模型）

- **项目地址**：
  - https://github.com/hzwer/arXiv2020-RIFE（Practical-RIFE）
  - https://github.com/nihui/rife-ncnn-vulkan
- **随包模型与库**：
  - `ALHProMobile/Assets/models/video/rife413_flownet.{param,bin}`（RIFE v4.13）
  - `ALHProMobile/Assets/models/video/rife46.{param,bin}`（RIFE v4.6）
  - `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/librifewarp.so`（光流重采样辅助算子）
- **开源许可**：MIT License（RIFE 算法与 rife-ncnn-vulkan 封装）
- **版权归属**：Zhewei Huang 等（Megvii Inc.）/ nihui

## 5. ALH-Frame（`libalhift.so`，纯 CPU 光流补帧原生内核）

- **项目说明**：ALH-Frame 移动端原生光流补帧与帧级去重内核（标签 `alhift-3.0+ge2bea289+abi2`）
- **随包文件**：
  - `ALHProMobile/Platforms/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}/libalhift.so`
  - `ALHProMobile/Native/alhift/{alh_api.h,alh_tiers.h,BUILD.txt,NEW-SHA256.json,README.md}`
- **开源许可**：Apache License 2.0
- **版权归属**：ALH-Frame 作者（AlLHHH）

## 6. SkiaSharp（2D 图像处理与像素管线）

- **项目地址**：https://github.com/mono/SkiaSharp
- **依赖方式**：NuGet（`SkiaSharp`、`SkiaSharp.Views.Maui.Controls` v2.88.8）
- **开源许可**：MIT License（SkiaSharp）/ BSD 3-Clause License（Google Skia 底层引擎）
- **版权归属**：Microsoft Corporation / Xamarin / Google Inc.

## 7. .NET 8 与 .NET MAUI（应用运行时与跨平台框架）

- **项目地址**：
  - https://github.com/dotnet/runtime
  - https://github.com/dotnet/maui
- **开源许可**：MIT License
- **版权归属**：.NET Foundation and Contributors / Microsoft Corporation

---

如对本声明中任何第三方组件的版权归属、许可证文本或源码获取方式有疑问，请通过官网 https://alhpro.cn 或本仓库 Issues 联系维护者。
