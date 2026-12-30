import 'package:flutter/material.dart';
import 'widgets.dart';

class HardwareSummary extends StatelessWidget {
  const HardwareSummary(this.hardware, {super.key});

  final Map hardware;

  String _status(String key) {
    if (hardware['${key}TimedOut'] == true) return '检测超时';
    if (hardware['${key}Pending'] == true) return '检测中';
    if (hardware['${key}Tested'] == false) return '未检测';
    return switch (hardware['${key}Ready']) {
      true => '可用',
      false => '不可用',
      _ => hardware.containsKey('${key}Ready') ? '检测失败' : '未知',
    };
  }

  @override
  Widget build(BuildContext context) {
    final cores = hardware['cpuCores'];
    final cpu = cores is int && cores > 0 ? '$cores 核' : '未知';
    Widget item(String text, Object? detail) =>
        detail is String && detail.isNotEmpty
        ? Tooltip(message: detail, child: Hint(text))
        : Hint(text);
    return Wrap(
      spacing: 16,
      runSpacing: 4,
      children: [
        item('NPU: ${_status('npu')}', hardware['npuLabel']),
        item('GPU: ${_status('gpu')}', hardware['gpu']),
        item('CPU: $cpu', hardware['cpu']),
      ],
    );
  }
}

const backendHelp = (
  title: '推理设备',
  intro:
      '控制超分与补帧使用的计算单元；自动模式会结合 NPU / GPU / CPU 实测耗时与数值校验择优并缓存结果，所有模式均保留异常自动回退。',
  entries: [
    (
      '自动（推荐）',
      '超分在支持的高通骁龙（QNN HTP V68–V85）、联发科天玑（LiteRT NeuroPilot）、Google Tensor（G3–G6）及带硬件 NNAPI 加速器的设备上优先探测 NPU：显著快于 CPU 时直接采用，接近时再与 Vulkan GPU 公平对比择优并缓存；补帧自动在 GPU / CPU 中实测择快。',
    ),
    ('GPU', '超分和 RIFE 补帧优先使用 Vulkan。高质量运动模糊可尝试用 GPU 沿轨迹取样，光流仍由 CPU 计算。设备不支持或校验失败时回退 CPU。'),
    ('CPU', '固定使用 CPU 多核推理，跳过 NPU 与 Vulkan 探测。'),
    (
      'NPU',
      '仅用于超分，覆盖全部 8 款内置超分模型（支持高通骁龙 HTP V68–V85、联发科天玑 8400–9500 LiteRT、Google Tensor G3–G6 及 NNAPI 硬件 NPU，首轮端侧编译并缓存）。非支持机型、算子不兼容或补帧任务会自动回退 GPU/CPU。',
    ),
    ('硬件状态', '打开设置只显示本次运行已有的检测结果。「未检测」表示尚未用到该设备，处理时会按需检测。'),
    ('重置推理测速缓存', '清除历史测速记录。下次处理时会按需检测硬件并重新测速。'),
  ],
);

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
    (
      '动漫',
      'realesr-animevideov3，优先重建线稿和色块。支持 2×/3×/4×，发丝、睫毛等细线较多或片源有压缩痕迹时建议先试这档。',
    ),
    (
      '通用',
      'realesr-general-x4v3，适合实拍、人像和大多数视频，支持 2×/3×/4×（2×/3× 自动在图内缩放减少传输）。',
    ),
    ('细节', '4xLSDIRCompactR3，适合原片清晰、纹理丰富的画面，支持 2×/3×/4×。低码率或噪点多的素材可能出现闪烁或锯齿。'),
    (
      '降噪修复',
      'Real-CUGAN denoise3x，2× 与 3× 采用原生独立降噪权重，适合有噪点或压缩痕迹的动漫。降噪较强，细小纹理可能变淡。4× 会根据可用内存限制尺寸。',
    ),
  ],
);

const blurRepairHelp = (
  title: '模糊图智能修复',
  intro:
      '面向低清、失焦或二次压缩发虚的图片，在超分前先适度缩小收紧发虚边缘，再由 4× 模型重建清晰轮廓。纯 2× 模型（如实拍）不适用该预缩修复，会自动跳过并直接 2× 超分。',
  entries: [
    ('自动', '先检测图片边缘模糊宽度，画面清晰时直接超分，检测到明显模糊时才按严重度自动预缩修复。'),
    (
      '固定缩放',
      '跳过模糊检测，始终按所选预缩比例（25% / 50% / 75%）先缩小再超分重建；比例越小去糊越强，但细小文字和纹理可能损失。',
    ),
    ('关', '关闭模糊预缩，直接按原图分辨率执行超分，最适合本身清晰的原图、像素画或小字截图。'),
  ],
);

const videoEncodingHelp = (
  title: '视频码率 / 画质与编码',
  intro: '补帧、视频超分和运动模糊各自记住导出设置。日常使用推荐「高」，实际编码参数可在任务日志查看。',
  entries: [
    (
      '视频码率 / 画质',
      '可选「高」「极高」或「自定义」。前两档根据分辨率、帧率和编码格式估算码率，并参考原片码率。自定义支持 0.5 ~ 250 Mbps。',
    ),
    (
      '编码格式',
      '自动优先使用硬件编码。发到抖音或导入剪辑软件遇到格式问题时，可选 H.264。手选 H.264 只输出该格式，本机不支持时会提示调整。H.265 通常能节省空间。AV1 需要 Android 14 或更新版本及可用的编码器，无法导出时依次尝试 H.265、H.264。',
    ),
    (
      '码率模式',
      '自动优先动态 VBR，按画面复杂度分配码率。恒定 CBR 适合需要稳定码率的场景。画质优先 CQ 按画质等级编码（此时自定义固定码率不生效），文件大小会随画面复杂度变化。不支持的模式会自动回退。',
    ),
    ('关键帧间隔', '默认 2 秒。间隔短更方便拖动定位，间隔长通常更省空间。'),
    (
      '内置 H.265 软件编码',
      '大尺寸视频可能改用软件编码。此时按画质档位对应的固定 QP 编码，关键帧间隔固定为 2 秒，手动码率和模式不生效。',
    ),
  ],
);

const videoTileHelp = (
  title: '分块大小',
  intro: '视频超分会将每帧切成多个重叠小块逐块推理再无缝拼接。分块大小设置单块输入边长的上限，实际分块还会结合模型和当前可用内存自动调整。',
  entries: [
    ('自动（推荐）', '按当前机型内存、芯片与模型自动选择合适分块，兼顾速度与稳定性，日常使用保持自动即可。'),
    (
      '较大分块（384 / 512 px）',
      '每帧切块更少、重叠重复计算更少，通常更快，但单次推理占用内存更高，大分辨率或重模型更容易触发内存保护。',
    ),
    ('较小分块（128 / 256 px）', '显著降低单次推理峰值内存与卡顿风险，适合内存紧张、旧机型或 4× 重模型，但切块增多会变慢。'),
  ],
);

const rifeHelp = (
  title: '补帧质量',
  intro: '质量决定如何估算运动和生成中间帧。导出质量另行控制视频压缩程度。',
  entries: [
    ('标准', '小画面按原尺寸推理。大画面优先缩小运动估计，保留更清晰的原图合成中间帧。分辨率过高或内存不足时会缩小处理尺寸。'),
    ('快速', '用较小画面估算运动，内存允许时用更清晰的画面合成。大尺寸视频或内存不足时，中间帧的细节可能变软。'),
    ('半分辨率光流', '仅在较低分辨率下估计运动，保留原尺寸画面用于合成。适用于均衡模型。'),
  ],
);
const motionBlurHelp = (
  title: '运动模糊',
  intro: '沿运动轨迹添加拖影，保留原片分辨率与帧率，自动保护静止区域和转场。',
  entries: [
    ('快速', '用局部画面匹配估计移动距离，适合日常处理和试调参数。'),
    ('高质量 (ALH)', '使用 ALH Frame 估计移动方向，沿轨迹从原画面取色，减少脸部和发丝边缘的重影。需要更多时间和内存。'),
    ('GPU 加速（试验）', '在设置的「推理设备」中选择 GPU，可尝试加速高质量模式的轨迹采样。需要 OpenGL ES 3.1，实际速度取决于设备。其他选项和快速模式使用 CPU。'),
    ('模糊率', '数值越大，拖影越长。前后模式下，50% 适合自然运动，100% 最远可向前、向后各延伸一帧。'),
    ('融合效果', '调整拖影浓淡。设为 60% 时，运动区域约为 60% 模糊画面与 40% 原画。想保留拖影长度又看清主体，可以只调低融合效果。0% 不添加模糊。'),
    ('方向', '向前沿运动方向延伸，向后在物体身后留下拖影。前后会将拖影分到两侧，适合自然运动。'),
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
