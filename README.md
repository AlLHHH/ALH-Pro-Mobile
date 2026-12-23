<div align="center">
  <img src="ALHProMobile/Resources/Images/logo.png" width="80" alt="ALH Pro 图标">
  <h1>ALH Pro 手机版</h1>
  <p>在 Android 手机上放大图片、补帧和提升视频分辨率。模型随包提供，离线可用。</p>
  <p><strong><a href="https://github.com/AlLHHH/ALH-Pro-Mobile/releases/download/v1.0.1/ALH-Pro-Mobile.apk">下载 Android 安装包</a></strong>　·　<a href="https://github.com/AlLHHH/ALH-Pro-Mobile/releases/tag/v1.0.1">1.0.1 发布说明</a>　·　<a href="https://alhpro.cn">官方网站</a>　·　<a href="https://github.com/AlLHHH/ALH-Pro">电脑版</a></p>
  <p>Android 7.0 及以上　│　一个 APK 支持 ARM64、ARMv7 和 x86_64</p>
</div>

<p align="center">
  <picture><source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/photo-dark.png"><img width="24%" src="docs/screenshots/photo.png" alt="图片放大与模糊图智能修复"></picture>
  <picture><source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/interpolation-dark.png"><img width="24%" src="docs/screenshots/interpolation.png" alt="视频补帧与算法选择"></picture>
  <picture><source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/video-dark.png"><img width="24%" src="docs/screenshots/video.png" alt="视频超分与导出质量"></picture>
  <picture><source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/preferences-dark.png"><img width="24%" src="docs/screenshots/preferences.png" alt="后台运行与主题设置"></picture>
</p>

## 从一张图片或一段短视频开始

下载安装 `ALH-Pro-Mobile.apk`，选择要处理的素材，调好参数后点击「开始处理」。成品会保存到系统相册。建议先选几秒钟的代表性片段，看清人物边缘、字幕和快速运动的效果，再处理长视频。

| 想做什么 | 从哪里开始 | 可以调整什么 |
| --- | --- | --- |
| 放大照片或插画 | **图片放大**，先试 2× | 通用、动漫、细节、高清四种模型。模糊图智能修复可自动判断，也可固定预缩比例。支持批量导出 PNG 或 JPG。 |
| 让运动更连贯 | **视频补帧**，先试 2× 和标准质量 | RIFE 或 ALH Frame。动画素材可按需开启去重复帧、转场判定。质量控制补帧算法，导出质量控制成片压缩。 |
| 提高视频分辨率 | **视频超分**，选择通用或动漫 | 2×、3×、4× 逐帧放大。原片混合默认 0%，提高比例可以保留更多原始纹理。视频导出质量默认「高」。 |

## 操作与更新

- 点击底栏标签切换工具，也可以按住选中胶囊左右拖动。页面内横滑不会切换工具。「设置 → 主题和样式」可分别关闭界面动画和液态玻璃。
- 同一时间只运行一项处理任务。切换工具后，可以先导入素材、调整参数。点击顶部提示即可回到运行页查看进度、日志，或暂停和停止。当前任务结束后，其他工具的「开始处理」自动恢复。
- 处理期间可更改主题、性能模式等设置。性能模式立即生效，推理设备从下次任务生效。清理缓存和重置设置要等任务结束。
- 首次阅读使用协议时，可单独关闭启动检查。开启时，应用会在同意协议后向 GitHub 查询正式版本。发现新版本时显示下载选项，不会自动下载或安装。图片和视频处理可以离线使用。
- 首次进入新版时会显示本次更新详情。检测到新版本后，设置页的「检查更新」会变成「有新版本」，点击可重新打开下载选项。
- 在「设置 → 关于 ALH Pro」打开「不再提示更新」后，启动时不再查询。仍可点「检查更新」手动查看。下载可选 GitHub 直连或第三方镜像 `gh-proxy.com`，由浏览器下载，安装由你确认。使用镜像时建议对照官方发布页核对文件摘要。

## 动画去重与时间轴

素材节奏已知时，按原片帧率和每张画面保持的帧数选择档位。以 24 fps 原片为例，一拍二、三、四分别对应 12、8、6 fps 的内容。手动「内容帧率」填写素材的节奏，与导出帧率分开。开启 2× 补帧后，24 fps 的原片仍输出约 48 fps。

「一拍二与一拍三」按平均 2.5 帧一步取样，「半拍二」按 1.6 帧一步取样。两档都不能逐镜头识别拍数。首尾会额外保留，短片的平均保留帧率可能略高于内容帧率。

「智能检测」先分析开头一段。若推测出固定拍数，后面遇到拍点以外的明显变化，会保留新画面并改为逐帧比较。混拍素材建议先试「智能检测」或「帧差 + SSIM」，再对照原片检查口型、眨眼等细微动作。

补帧按保留画面的原始时间间隔填入中间画面。转场判定命中的切点、相同画面和明显的时间戳停顿会保留停格。补帧会让动作更连续，若要保留原作的停顿感，建议关闭去重并先试短片。

## 导出与性能

- **怎样缩短超分时间？** 可先试一小段 2× 视频。「通用」会保留完整输入，在模型内部将输出缩至 2×，减少数据传输。推理设备选「自动」会比较画质和速度，部分手机用 CPU 反而更快。
- **4× 需要多少算力？** 宽和高各放大 4 倍，输出像素数会增加到 16 倍。系统编码器无法接收目标尺寸时，应用会在资源允许时尝试 HEVC 软件编码。软件编码较慢，部分设备也可能无法流畅播放超大尺寸视频。需要调整尺寸时，应用会先请你确认。
- **后台应用很多怎么办？** 保留「均衡」和「自动」即可。处理时会参考实际可用内存调整分块和缓存。静止区域可复用计算结果，内存紧张时会收回缓存、减少并行工作。系统仍可能因发热或内存不足中断任务。
- **导出视频会保留声音吗？** 默认保留一条音轨，优先选择原片的默认音轨。兼容的 AAC 直接复制，设备可解码的 MP3、Opus、Vorbis 等音轨转为 AAC。多声道转码时混合为立体声。若已识别的音轨无法保留，任务会报错。音频解码支持因设备而异。
- **补帧后文件为什么可能变小？** 成片大小还受时长、编码方式和码率影响。「高」和「极高」会参考原视频码率和补帧倍率。若画面偏软，先对比补帧质量与导出质量，再看文件大小。
- **切到后台还能继续吗？** 在「设置」顶部查看电池优化、后台锁定和通知权限提示。处理进度可在通知栏查看。全速模式仍受 Android 的温度和电源管理约束。

设置中可以查看近期日志。分享或导出时会自动过滤可识别的文件名、路径、链接和账号等敏感信息，直接打开系统选择器。原先保存到其他位置的副本不会被改写。

## 安装与反馈

包名为 `com.alhhh.alhpro`。已安装官方 1.0.0 的用户可直接下载 1.0.1 覆盖安装。安装前请先结束正在处理的任务。若系统提示签名冲突，请先确认原安装包来源并备份需要保留的内容。

<details>
<summary>核对 1.0.1 安装包</summary>

文件名为 `ALH-Pro-Mobile.apk`，大小为 122,447,057 字节。1.0.1 启用专用发布证书。Android 9 及以上使用 APK v3 签名轮换，Android 7 和 8 的 APK v2 签名沿用 1.0.0 证书以支持覆盖安装。

| 核对项 | SHA-256 |
| --- | --- |
| APK 文件 | `0e6b84141f361e3787b180391764ce238b4304200b088e536e6ba10f22aa55a3` |
| 发布证书（Android 9 及以上） | `4d6d5ec410b7cd3a4dc26d830c4e8bcfe7520b960f1de18714faa58c9c9ce292` |
| 兼容证书（Android 7 和 8） | `6986031cd7da14299b62ca0eef51f49de392333b904c25bea807a9904351a67f` |

在 Windows 的下载目录中运行以下命令即可查看文件摘要。

```powershell
Get-FileHash -Algorithm SHA256 .\ALH-Pro-Mobile.apk
```

</details>

**官方Q群 767832870**　可在「设置 → 关于 ALH Pro → 官方Q群」复制群号或查看二维码。反馈时请说明机型、Android 版本、素材分辨率、所选参数和复现步骤。

重要素材请先备份，异常发热时请停止处理。使用协议、免责声明和开源许可可在「设置 → 关于 ALH Pro」随时查阅。

## 开发与许可

[Flutter 客户端与打包指南](flutter_ui/README.md)　·　[本地处理服务](ALHProMobile/Services)　·　[原生组件](ALHProMobile/Native)　·　[回归测试](tests/InferenceLifecycle)

应用源码采用 [GNU GPL v3](LICENSE)。品牌使用和商业授权见[商标与商业授权说明](TRADEMARK_AND_COMMERCIAL.md)。模型、运行时及其他依赖见[第三方组件与许可](THIRD_PARTY_NOTICES.md)。
