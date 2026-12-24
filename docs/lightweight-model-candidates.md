# 轻量超分模型与量化候选表

日期：2026-12-24。原则：许可允许随应用分发、优先原生 2×/4×、优先已有 ncnn 或可转换权重；不引入来源或许可不清楚的模型。

## 已有模型（基线）

| 模型 | 来源 / 许可 | 原生倍率 | 权重体积 | 适合场景 | 现状 |
|---|---|---|---|---|---|
| 动漫轻量（ArtCNN C4F32_DS） | Artoriuz/ArtCNN（C4F32_DS），MIT | 原生 2×（约 191 KB）＋4×（约 382 KB） | 小 | 轮廓偏软动画 | 已内置，图片和视频均可选；2× 不跑 4× 再缩小，带边缘收紧。旧 C4F32 轻量因效果差异小已移除 |
| 通用 general-x4v3 | Real-ESRGAN，BSD-3-Clause | 4× 主干，视频 2× 在 ncnn 图内缩小 | 2.4 MB | 实拍、人像、通用 | 已内置；2× 仍有 4× 主干计算 |
| 动漫/视频 animevideov3 | Real-ESRGAN，BSD-3-Clause | 4× 权重，2× 在 ncnn 图内缩小 | 1.25 MB | 动画线稿 | 已内置；上游没有官方 2× 权重 |
| 细节 4xLSDIRCompactR3 | Phillip Hofmann / phhofm，CC-BY-4.0 | 4×，视频 2× 图内缩小 | 2.5 MB | 清晰、纹理丰富的片源 | 已内置 |
| 高清 Real-CUGAN up4x-denoise3x | bilibili Real-CUGAN，MIT（ncnn 移植 nihui） | 4× | 2.8 MB | 动画降噪放大 | 已内置 |
| 超高清 Real-ESRGAN x4plus | Real-ESRGAN，BSD-3-Clause | 4× | 33 MB | 照片高质量修复 | 已内置，照片专用，很慢 |

## 可尝试的新增/派生模型

| 候选 | 来源 / 许可 | 倍率 | 体积 / 参数 | 优点 | 风险 / 备注 | 建议 |
|---|---|---|---|---|---|---|
| QuickSRNet Large / Medium / Small | Qualcomm AI Research，AIMET Model Zoo（BSD-3 系，随仓核对 LICENSE）；官方 AI Hub `qai_hub_models` | 官方示例 4×（128→512）；提供多档大小；2× 需确认已有导出或转换 | 参数量约 425 KB 级，官方 INT8 部署文件约 0.5 MB 级（不同档位不同） | 面向移动实时锐化/放大，体积小，可走 CPU/GPU/NPU | 画质定位是“轻量实时”，细节重建不如 Real-ESRGAN；2×/4× 具体权重需下载核对；INT8 可能损失质感 | 优先进 NPU/轻量档试点 |
| XLSR | Qualcomm AI Research（Mobile AI 2021 挑战赛），BSD-3-Clause；AI Hub `xlsr` | 模型卡为 xlsr_3x（3×）；不是 2×/4× 直出 | 115 KB FP32 / 45.6 KB INT8，28K 参数 | 极轻、实时，适合 NPU 验证 | 倍率与我们 2×/4× 需求不匹配，需要重训或找 2×/4× 变体；画质有限 | 作为 NPU 技术验证，不直接上产品 |
| Real-CUGAN up2x denoise3x | bilibili Real-CUGAN，MIT；nihui/realcugan-ncnn-vulkan 有 ncnn 转换 | 原生 2× | 与现有 up4x 同量级（约 2～3 MB，下载后核对） | 动画原生 2×，比 4× 再缩小省算力 | 需下载并转换/校验权重；偏动画，实拍不适用 | 适合补齐「动漫原生 2×」档 |
| waifu2x cunet / upconv_7 | waifu2x，MIT；ncnn 社区有转换 | 原生 2× | 数 MB 级 | 经典动画降噪放大 | 画质较旧，可能不如 ArtCNN/CUGAN | 优先级低 |
| MobileSR（NTIRE 2022） | sunny2109/MobileSR-NTIRE2022 | 2×/4×（论文） | 研究模型（约 0.176G 参数级） | 轻量 Transformer 思路 | 仓库未声明宽松再分发许可，权重来源需确认，不建议直接打包 | 只作研究参考 |
| Anime4K 着色器 | block97/Anime4K，MIT | 实时任意放大（着色器） | 0 MB | 1080p 动画实时到 4K，速度最快 | 只做线条/锐化，不是神经网络重建，差片源效果有限 | 可做实时预览/快速模式，需原生 GLSL 集成 |
| Qualcomm SGSR 1 着色器 | Qualcomm（随设备/文档），仅作实时放大参考 | 任意放大 | 0 MB | 实时、低功耗，LilacAnime 已采用 | 需要原生 GLES/Vulkan `textureGather` 接入；不是超分重建 | 实时预览档可评估 |

## 量化路线

| 路线 | 现状/收益 | 风险 | 结论 |
|---|---|---|---|
| Vulkan FP16 存储/FP32 计算 | 已有；ncnn GPU 支持半精度存储，已带逐像素对拍 | 个别驱动半精度数值异常，已有回退 | 保持默认 |
| NPU INT8（w8a8） | 体积可缩 4 倍左右（如 Real-ESRGAN x4plus 63.9 MB→16.7 MB；XLSR 115 KB→45.6 KB），QNN/AI Hub 有现成工具 | NAWQ-SR 论文指出统一 INT8 即使 PSNR 只降 0.1 dB，也可能出现纹理和颜色伪影 | 只做试点，必须逐像素/PSNR 对拍 |
| NPU 混合精度（INT8 + A16W8/W8A16） | NAWQ-SR 报告相对统一 INT8 平均 3.2× 提速且 PSNR +0.39 dB；相对 CPU SplitSR 平均 3×、相对 NPU XLSR 1.91× | 需要逐层量化和校准；Android 端 QNN/ONNX NNAPI 适配工作量大 | 中后期重点 |

## 推荐组合（供选择）

1. 先做 QuickSRNet（Large 或 Medium）离线转换和画质/速度对拍，用于“轻量实时档”和 NPU 试点；若 2× 导出不存在，用 4× 导出后在应用内图内缩到 2× 或找 2× 权重。
2. 补 Real-CUGAN up2x 作为原生 2× 动漫档，与 ArtCNN 动漫轻量形成不同风格的轻量选择；替换掉「动漫」用 4× 权重跑 2× 的浪费。
3. 通用/实拍仍保留 general-x4v3 与 x4plus，但在中端机上默认推荐轻量档，4K 重任务先提示速度。
4. XLSR 只作为 NPU 最小可行验证，不作为正式 2×/4× 模型承诺。
