# ALH Pro 手机版（Android）

**ALH Pro 手机版**是一款运行在 Android 设备上的**纯本地离线**图片与视频画质增强工具。所有推理与媒体编解码均在手机本地完成——**不上传文件、不收集数据、无需登录、断网可用**。

- **官方网站**：https://alhpro.cn
- **手机版开源仓库**：https://github.com/AlLHHH/ALH-Pro-Mobile
- **电脑版开源仓库**：https://github.com/AlLHHH/ALH-Pro
- **开源协议**：GNU GPLv3 + 品牌商标保留 + 商业双授权

---

## 核心功能

### 1. 图片超分放大
- 内置 **Real-ESRGAN**（动漫 `animevideov3`、通用 `general_x4v3`）与 **4xLSDIRCompactR3** 超分模型，支持 2x / 3x / 4x 放大与智能分块推理；
- 支持去雾、锐化、细节保留等本地后处理增强与批量导出至系统相册；
- 自动适配移动设备内存与 Vulkan GPU / CPU 推理回退。

### 2. 视频超分
- 基于 Android `MediaExtractor` / `MediaCodec` / `MediaMuxer` 硬件编解码管线，配合 ncnn 模型逐帧放大 2 / 3 / 4 倍，按设备编码能力和内存校验目标尺寸，并保留原始音轨与准确时间基（PTS）；
- 支持多档性能/温控节流策略与前台服务保活通知，长时间处理更稳健。

### 3. 视频补帧与动画去重
- **AI 补帧**：内置 **RIFE v4.13** 与 **RIFE v4.6** 模型，支持 2x / 3x / 4x 流畅插帧与转场识别；
- **ALH-Frame 轻量补帧**：内置 `libalhift.so`（`alhift-4.3+gdf9cd622+abi2`）纯 CPU 光流补帧引擎，提供 Lite / 标准 / Pro 三档预设；
- **动画帧级去重**：针对动画「一拍二 / 一拍三」重复保持帧进行内容帧率还原后再补帧，减少重影与抖动（纯画质处理，与平台查重无关）。

### 4. 纯本地离线与运行保障
- **隐私安全**：全程离线运行，不申请多余权限，不回传任何素材与使用记录；
- **开箱即用**：所有推理模型权重（`.bin/.param`）与原生运行库（`.so`）均随安装包内置，无需首次联网下载；
- **前台服务与温控**：任务期间自动保持屏幕常亮（可配置）、显示实时进度通知，并在过热/高负载时自动调节并发。

---

## 仓库目录结构

本仓库已包含全部预编译原生库（`.so`）与模型权重（`.bin/.param`），**克隆后即可直接构建完整 APK**，无需额外配置 Git LFS 或手动下载模型包：

```text
ALH-Pro-Mobile/
├── ALHProMobile/                      # .NET 8 MAUI Android 主工程
│   ├── ALHProMobile.csproj            # 项目配置、Resizetizer 图标校准与 Assets 映射
│   ├── Assets/models/                 # 内置 ncnn 超分模型（upx/）与 RIFE 模型（video/）
│   ├── Controls/                      # 自定义 UI 控件（品牌顶栏等）
│   ├── Native/alhift/                 # ALH-Frame C ABI 头文件与内核校验摘要
│   ├── Platforms/Android/             # Android Manifest、资源、原生库 libs/{abi}/*.so
│   ├── Resources/                     # 应用图标（SVG + 像素对齐 legacy PNG）、Splash、标签图标
│   ├── Services/                      # 超分/补帧/编解码/去重/温控/通知/设置等核心服务
│   └── Views/                         # 图片超分、视频超分、视频补帧、设置、使用协议页面
├── publish.ps1                        # Release APK 一键打包与 ABI 断言脚本
├── LICENSE                            # GNU GPLv3 官方完整许可原文
├── TRADEMARK_AND_COMMERCIAL.md        # 品牌商标保留与商业/闭源双授权声明
├── THIRD_PARTY_NOTICES.md             # 随包第三方开源组件与模型许可声明
└── README.md                          # 本说明文档
```

---

## 本地构建指南

### 环境要求

- **.NET 8 SDK**（安装 `maui-android` 工作负载）：
  ```powershell
  dotnet workload install maui-android
  ```
- **JDK 17**（如 Microsoft OpenJDK 17），并配置环境变量 `JAVA_HOME`；
- **Android SDK**（Android API 34 / Build-Tools 34+），并配置环境变量 `ANDROID_HOME`（或 `ANDROID_SDK_ROOT`）。

### 命令行构建

```powershell
# Debug 构建（含 arm64-v8a / armeabi-v7a / x86_64）
dotnet build ALHProMobile/ALHProMobile.csproj -c Debug -f net8.0-android

# Release 单架构构建（推荐 arm64 真机）
dotnet publish ALHProMobile/ALHProMobile.csproj -c Release -f net8.0-android -p:AndroidPackageFormats=apk -p:RuntimeIdentifiers=android-arm64
```

### 使用 `publish.ps1` 打包与校验 ABI

```powershell
# 仅构建 64 位 arm64 APK（推荐，体积最小）
.\publish.ps1 -Only arm64

# 一次性构建 universal / arm64 / arm32 三个安装包并自动断言内含 ABI
.\publish.ps1

# 如在受限/沙箱环境下 MSBuild 并行节点通信受阻，可加 -SingleNode
.\publish.ps1 -Only arm64 -SingleNode

# 也可显式传入 SDK 与 JDK 路径
.\publish.ps1 -Only arm64 -AndroidHome "C:\Android\Sdk" -JavaHome "C:\Program Files\Microsoft\jdk-17"
```

> **签名说明**：默认项目配置不包含任何正式发布私钥（`.keystore`），本地构建将使用 .NET Android 默认调试证书签名。如需上架或正式签名发布，请通过 MSBuild 参数或本机环境变量注入您自己的 keystore（切勿将密钥文件提交至仓库）。

---

## 开源许可、商标保留与商业双授权

1. **开源许可（GNU GPLv3）**：本项目源代码采用 **GNU General Public License v3.0** 许可开源，全文见 [LICENSE](LICENSE)。允许原样免费分享、传播安装包（不得捆绑恶意程序或篡改）；任何基于本源码的修改与再分发均须严格遵守 GPLv3 完整公开修改后的源代码并继续沿用 GPLv3。
2. **品牌与商标保留**：`ALH Pro` 软件名称与 `AP` 品牌图标/标识仅限官方原版使用，不随代码授权给任何第三方修改版或派生软件，禁止冒充官方。详见 [TRADEMARK_AND_COMMERCIAL.md](TRADEMARK_AND_COMMERCIAL.md)。
3. **商业/闭源双授权**：如需闭源二改、豁免 GPLv3 开源义务或进行商业集成，请通过官网 **https://alhpro.cn** 联系作者获取书面商业授权。

---

## 第三方开源致谢

本软件依赖或集成了 **ncnn**、**Real-ESRGAN**、**4xLSDIRCompactR3**、**RIFE**、**ALH-Frame**、**SkiaSharp**、**.NET MAUI** 等优秀开源项目与模型，各组件均按其原开源许可使用，完整归属与许可详情见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
