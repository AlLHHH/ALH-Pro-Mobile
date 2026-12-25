import 'package:flutter/material.dart';
import 'widgets.dart';

const performanceHelp = (
  title: '性能模式',
  intro: '性能模式控制前后台的处理节奏与应用温控策略，不改变所选模型、放大倍率、补帧倍率或导出质量。',
  entries: [
    (
      '保守',
      '常温下，前台按计算耗时增加约 4% 的等待，切到后台后增加约 30%，为其他应用留出更多资源。温度升高时会进一步放缓。等待时长有上限，不影响导出视频的播放速度。',
    ),
    ('均衡', '前台和后台在常温下均以全速运行。当系统报告温度升高时，逐步增加等待时间。温度回落后恢复正常速度，适合日常使用。'),
    ('全速', '前台和后台均不额外等待，关闭应用自身的温控调速。长时间运行可能增加耗电与发热，系统仍可限制处理速度或结束任务。'),
    (
      '设备与系统限制',
      '所有模式均保留内存保护。实际速度取决于设备、可用内存和当前负载。温控调速依赖系统提供的温度状态。若设备异常发热，请暂停处理。',
    ),
  ],
);

const videoModelHelp = (
  title: '视频超分模型',
  intro: '菜单按模型体积从小到大排列。建议先用短片试选模型。放大倍率决定输出尺寸，导出质量决定压缩程度。',
  entries: [
    (
      '动漫轻量',
      'ArtCNN C4F32_DS，适合轮廓偏软的动画。2× 和 4× 均内置原生权重，放大前收紧发虚的边缘；3× 由原生 4× 缩至目标尺寸。原画已清晰时可能显得过锐，可对比「动漫」。',
    ),
    (
      '写实',
      'NomosUni SPAN，内置原生 2× 和 4× 权重，基于通用写实数据集训练，适合日常实拍、写实画面与 3D 场景，兼顾速度、景深与细节。',
    ),
    (
      '实拍',
      '2xNomosUni Compact，原生 2× 轻量实拍与写实模型，抗 JPEG 压缩痕迹并保留自然质感；仅支持 2× 导出。如需 3× 或 4× 请选用「写实」或「通用」。',
    ),
    ('动漫', 'realesr-animevideov3，优先重建线稿和色块。支持 2×/3×/4×，发丝、睫毛等细线较多或片源有压缩痕迹时建议先试这档。'),
    ('通用', 'realesr-general-x4v3，适合实拍、人像和大多数视频，支持 2×/3×/4×（2×/3× 自动在图内缩放减少传输）。'),
    ('细节', '4xLSDIRCompactR3，适合原片清晰、纹理丰富的画面，支持 2×/3×/4×。低码率或噪点多的素材可能出现闪烁或锯齿。'),
    (
      '高清',
      'Real-CUGAN denoise3x，2× 与 3× 采用原生独立降噪权重，适合带压缩噪点的动漫与高清片源；4× 激活较大，受内存保护自动限制尺寸。',
    ),
  ],
);

const blurRepairHelp = (
  title: '模糊图智能修复',
  intro: '面向低清、失焦或二次压缩发虚的图片，在超分前先适度缩小收紧发虚边缘，再由 4× 模型重建清晰轮廓。纯 2× 模型（如实拍）不适用该预缩修复，会自动跳过并直接 2× 超分。',
  entries: [
    ('自动', '先检测图片边缘模糊宽度，画面清晰时直接超分，检测到明显模糊时才按严重度自动预缩修复。'),
    ('固定缩放', '跳过模糊检测，始终按所选预缩比例（25% / 50% / 75%）先缩小再超分重建；比例越小去糊越强，但细小文字和纹理可能损失。'),
    ('关', '关闭模糊预缩，直接按原图分辨率执行超分，最适合本身清晰的原图、像素画或小字截图。'),
  ],
);

const videoTileHelp = (
  title: '分块大小',
  intro: '视频超分会将每帧切成多个重叠小块逐块推理再无缝拼接。分块大小设置单块输入边长的上限，实际分块还会结合模型和当前可用内存自动调整。',
  entries: [
    ('自动（推荐）', '按当前机型内存、芯片与模型自动选择合适分块，兼顾速度与稳定性，日常使用保持自动即可。'),
    ('较大分块（384 / 512 px）', '每帧切块更少、重叠重复计算更少，通常更快，但单次推理占用内存更高，大分辨率或重模型更容易触发内存保护。'),
    ('较小分块（128 / 256 px）', '显著降低单次推理峰值内存与卡顿风险，适合内存紧张、旧机型或 4× 重模型，但切块增多会变慢。'),
  ],
);

const rifeHelp = (
  title: '补帧质量',
  intro: '质量决定如何估算运动和生成中间帧。导出质量另行控制视频压缩程度。',
  entries: [
    ('标准', '小画面按原尺寸推理。大画面优先缩小运动估计，保留更清晰的原图合成中间帧。分辨率过高或内存不足时会缩小处理尺寸。'),
    ('快速', '先缩小整帧再进行推理，能减少计算量和内存占用，细小物体和边缘可能变软。'),
    ('半分辨率光流', '仅在较低分辨率下估计运动，保留原尺寸画面用于合成。适用于均衡模型。'),
  ],
);
const alhHelp = (
  title: '补帧质量',
  intro: 'ALH Frame 使用 CPU 估算运动。遇到快速运动、遮挡或细线重影时，建议切换到 RIFE 的标准质量。',
  entries: [
    ('Lite', '以较低计算量估计运动，适合资源有限的设备或快速处理。'),
    ('标准', '兼顾处理速度和运动边缘表现，适合日常使用。'),
    ('Pro', '使用更精细的运动估计，通常需要更多内存和处理时间。'),
  ],
);
typedef Help = ({String title, String intro, List<(String, String)> entries});

Future<void> showHelp(BuildContext context, Help help, {bool half = true}) =>
    showPanelSheet<void>(
      context: context,
      builder: (ctx) => SafeArea(
        top: false,
        child: ConstrainedBox(
          constraints: BoxConstraints(
            maxHeight: MediaQuery.sizeOf(ctx).height * .76,
          ),
          child: ListView(
            shrinkWrap: true,
            padding: const EdgeInsets.fromLTRB(24, 0, 24, 26),
            children: [
              Text(
                help.title,
                style: const TextStyle(
                  fontSize: 22,
                  fontWeight: FontWeight.bold,
                ),
              ),
              const SizedBox(height: 10),
              Text(help.intro, style: const TextStyle(height: 1.6)),
              for (final (heading, body) in help.entries)
                if (half || heading != '半分辨率光流') ...[
                  const SizedBox(height: 19),
                  Heading(heading),
                  const SizedBox(height: 4),
                  Text(
                    body,
                    style: TextStyle(
                      color: Theme.of(ctx).colorScheme.onSurfaceVariant,
                      height: 1.65,
                    ),
                  ),
                ],
              const SizedBox(height: 22),
              FilledButton(
                onPressed: () => Navigator.pop(ctx),
                child: const Text('知道了'),
              ),
            ],
          ),
        ),
      ),
    );

class GuideLine extends StatelessWidget {
  const GuideLine(this.icon, this.title, this.summary, this.onTap, {super.key});
  final IconData icon;
  final String title, summary;
  final VoidCallback onTap;
  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    return InkWell(
      borderRadius: BorderRadius.circular(12),
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 9),
        child: Row(
          children: [
            DecoratedBox(
              decoration: BoxDecoration(
                color: s.surfaceContainerHighest,
                borderRadius: BorderRadius.circular(13),
              ),
              child: Padding(
                padding: const EdgeInsets.all(9),
                child: Icon(icon, size: 21),
              ),
            ),
            const SizedBox(width: 12),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    style: const TextStyle(
                      fontSize: 15,
                      fontWeight: FontWeight.w500,
                    ),
                  ),
                  const SizedBox(height: 2),
                  Hint(summary),
                ],
              ),
            ),
            Icon(
              Icons.chevron_right_rounded,
              size: 21,
              color: s.onSurfaceVariant,
            ),
          ],
        ),
      ),
    );
  }
}
