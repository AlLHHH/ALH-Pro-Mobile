import 'dart:math' as math;
import 'dart:typed_data';
import 'dart:ui' as ui;

import 'package:flutter/foundation.dart' show ValueListenable;
import 'package:flutter/material.dart';
import 'updates.dart';
import 'widgets.dart';

class VersionBadge extends StatelessWidget {
  const VersionBadge(this.version, {super.key});
  final String version;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Semantics(
      label: '当前版本 $version',
      excludeSemantics: true,
      child: DecoratedBox(
        decoration: BoxDecoration(
          color: colors.surfaceContainerHighest,
          borderRadius: BorderRadius.circular(20),
        ),
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 4),
          child: Text(
            version,
            style: TextStyle(
              fontSize: 12.5,
              letterSpacing: .3,
              color: colors.onSurfaceVariant,
              fontWeight: FontWeight.w600,
            ),
          ),
        ),
      ),
    );
  }
}

class UpdateControls extends StatelessWidget {
  const UpdateControls({
    super.key,
    required this.check,
    required this.muted,
    required this.onMute,
    required this.checking,
    this.hasUpdate = false,
  });
  final bool muted, checking, hasUpdate;
  final VoidCallback check;
  final ValueChanged<bool> onMute;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final animate =
        hasUpdate &&
        !checking &&
        !MediaQuery.disableAnimationsOf(context) &&
        !MediaQuery.highContrastOf(context);
    final button = FilledButton.icon(
      onPressed: checking ? null : check,
      style:
          FilledButton.styleFrom(
            padding: const EdgeInsets.symmetric(horizontal: 15),
            minimumSize: const Size(112, 40),
            disabledBackgroundColor: colors.primary.withValues(alpha: .82),
            disabledForegroundColor: colors.onPrimary,
            shape: const StadiumBorder(),
            textStyle: const TextStyle(
              fontSize: 14,
              fontWeight: FontWeight.w600,
            ),
          ).copyWith(
            backgroundBuilder: animate
                ? (context, states, child) => Stack(
                    alignment: Alignment.center,
                    children: [
                      const Positioned.fill(
                        child: IgnorePointer(child: _UpdateGlow()),
                      ),
                      ?child,
                    ],
                  )
                : null,
          ),
      icon: checking && !MediaQuery.disableAnimationsOf(context)
          ? SizedBox.square(
              dimension: 16,
              child: CircularProgressIndicator(
                strokeWidth: 1.8,
                color: colors.onPrimary,
              ),
            )
          : Icon(
              hasUpdate ? Icons.download_rounded : Icons.refresh_rounded,
              size: 19,
            ),
      label: Text(
        checking
            ? '正在检查'
            : hasUpdate
            ? '有新版本'
            : '检查更新',
      ),
    );
    final toggle = MergeSemantics(
      child: InkWell(
        borderRadius: BorderRadius.circular(24),
        onTap: () => onMute(!muted),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Flexible(
              child: Text(
                '不再提示更新',
                style: TextStyle(
                  fontSize: 13.5,
                  color: colors.onSurfaceVariant,
                  fontWeight: FontWeight.w500,
                ),
              ),
            ),
            const SizedBox(width: 6),
            Transform.scale(
              scale: .86,
              alignment: Alignment.centerRight,
              child: Switch(value: muted, onChanged: onMute),
            ),
          ],
        ),
      ),
    );
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: LayoutBuilder(
        builder: (context, bounds) {
          final stacked =
              bounds.maxWidth <
              126 + MediaQuery.textScalerOf(context).scale(139);
          if (stacked) {
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                button,
                Align(alignment: Alignment.centerRight, child: toggle),
              ],
            );
          }
          return Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              button,
              const SizedBox(width: 12),
              Flexible(child: toggle),
            ],
          );
        },
      ),
    );
  }
}

class UpdateDialog extends StatelessWidget {
  const UpdateDialog({
    super.key,
    required this.current,
    required this.release,
    this.onDetails,
  });
  final VoidCallback? onDetails;
  final String current;
  final AppRelease? release;

  @override
  Widget build(BuildContext context) {
    final latest = release;
    if (latest == null) {
      return AlertDialog(
        scrollable: true,
        title: const Text('暂时无法检查更新'),
        content: const Text('请稍后重试，或前往 GitHub 发布页查看最新版本。'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('关闭'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, releasesUrl),
            child: const Text('查看发布页'),
          ),
        ],
      );
    }
    return AlertDialog(
      scrollable: true,
      title: Text('发现新版本 ${latest.version}'),
      content: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (latest.notes.isNotEmpty)
            AnnouncementPreview(latest.notes, onDetails: onDetails),
          if (latest.apk == null)
            Text('当前版本 $current。安装包暂未就绪，请稍后到发布页查看。')
          else ...[
            Text(
              latest.bytes <= 0
                  ? '当前版本 $current'
                  : '当前版本 $current　${(latest.bytes / 1048576).toStringAsFixed(1)} MB',
            ),
            const SizedBox(height: 16),
            FilledButton.icon(
              onPressed: () => Navigator.pop(context, latest.apk),
              icon: const Icon(Icons.download_rounded, size: 20),
              label: const Text('GitHub 直连'),
            ),
            const SizedBox(height: 6),
            OutlinedButton(
              onPressed: () => Navigator.pop(context, latest.mirror),
              child: const Text('镜像下载'),
            ),
          ],
        ],
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.pop(context, latest.page),
          child: const Text('查看发布页'),
        ),
        TextButton(
          onPressed: () => Navigator.pop(context),
          child: const Text('稍后再说'),
        ),
      ],
    );
  }
}

class _UpdateGlow extends StatefulWidget {
  const _UpdateGlow();
  @override
  State<_UpdateGlow> createState() => _UpdateGlowState();
}

class _UpdateGlowState extends State<_UpdateGlow>
    with SingleTickerProviderStateMixin {
  late final AnimationController light = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 10800),
  )..forward();

  @override
  void dispose() {
    light.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => RepaintBoundary(
    child: CustomPaint(
      key: const ValueKey('update-sheen'),
      painter: _Sheen(light, Theme.of(context).colorScheme.onPrimary),
    ),
  );
}

class _Sheen extends CustomPainter {
  _Sheen(this.progress, this.color) : super(repaint: progress);
  final Animation<double> progress;
  final Color color;

  // A soft trailing fold and a narrower crest. Deform each row of this
  // profile continuously, then interpolate between rows in one draw call.
  static const _profile = [
    0.0,
    .04,
    .18,
    .36,
    .39,
    .31,
    .35,
    .56,
    .86,
    1.0,
    .84,
    .51,
    .24,
    .07,
    0.0,
  ];
  static const _rows = 18;
  static final _indices = Uint16List.fromList([
    for (var y = 0; y < _rows; y++)
      for (
        var i = y * _profile.length;
        i < (y + 1) * _profile.length - 1;
        i++
      ) ...[
        i,
        i + 1,
        i + _profile.length,
        i + 1,
        i + _profile.length + 1,
        i + _profile.length,
      ],
  ]);
  final _points = Float32List((_rows + 1) * _profile.length * 2);
  final _colors = Int32List((_rows + 1) * _profile.length);
  final _paint = Paint();

  @override
  void paint(Canvas canvas, Size size) {
    final time = 3 * progress.value;
    final t = time % 1;
    if (t == 0 || size.isEmpty) return;
    // Only the travel wraps. The wave phase continues across all three
    // passes so the same fold never repeats, even after a dropped frame.
    final phase = 4.4 * time;
    final center = 1.98 * t - .49 + .042 * math.sin(2 * math.pi * t);
    final strength =
        (color.computeLuminance() > .5 ? .32 : .23) *
        math.min(1.0, 7 * math.min(t, 1 - t));
    final rgb = color.toARGB32() & 0xffffff;
    var index = 0;
    for (var row = 0; row <= _rows; row++) {
      final y = row / _rows;
      final bend = math.sin(4.9 * y + phase);
      final swell = math.cos(3.6 * y - 1.24 * phase);
      final x = center + .22 * (.5 - y) + .095 * bend + .045 * swell;
      final step = .050 + .014 * swell - .006 * bend;
      final alpha = 255 * strength * (.82 + .18 * math.sin(3.8 * y - phase));
      for (var i = 0; i < _profile.length; i++) {
        _points[2 * index] = size.width * (x + (i - 9) * step);
        _points[2 * index + 1] = size.height * y;
        _colors[index++] = rgb | ((alpha * _profile[i]).round() << 24);
      }
    }
    final mesh = ui.Vertices.raw(
      ui.VertexMode.triangles,
      _points,
      colors: _colors,
      indices: _indices,
    );
    canvas.drawVertices(mesh, BlendMode.dst, _paint);
    mesh.dispose();
  }

  @override
  bool shouldRepaint(_Sheen old) =>
      color != old.color || progress != old.progress;
}

// The installed version always has a local changelog, even on first launch
// without network access or when startup checks are turned off.
String installedNotes(String version) => switch (version) {
  '1.0.1' =>
    '''• 修复部分设备切换页面卡住和导入闪退的问题。
• 修复部分视频导出无声的问题。
• 新增版本更新提示。''',
  '1.2.6' =>
    '''### 麒麟设备兼容性
• 识别到麒麟芯片后，所有 Android 版本都会跳过 NPU 检测，改用 GPU 或 CPU，降低图片放大和视频超分时的闪退风险。手选 NPU 时同样生效。
• 手选 NPU 不可用时，回退会避开近期推理失败的 GPU。运行日志会标明 CPU 和 GPU 的校验进度。

### 视频与声音
• 修复部分长视频使用逐帧抓取时，片尾可能停在同一画面的问题。
• 多声道音频缺少声道布局时，转成立体声会保留第 4 声道的声音。

### 后台与暂停
• 从系统电池设置返回后，处理页会刷新后台用电提示。
• 暂停时会提醒你保持应用运行。进程结束后，未完成的任务需重新处理，已保存的成品会保留。''',
  '1.2.5' =>
    '''### 批量保存与视频声音
• 每完成一项就保存到相册。中途停止时，已保存的图片和视频会保留。
• 修复部分 MOV 视频导出后声音失真或出现杂音的问题，改进多声道音频转立体声的效果。

### 设备兼容与素材读取
• 降低部分天玑手机使用 NPU 时的闪退风险，改进内存判断。
• 改进批量选择素材时的读取授权。权限失效时会提示重新选择。''',
  '1.2.4' =>
    '''### 视频导出与分享
• 补帧、超分和运动模糊手选 H.264 后，只会导出 H.264 视频。本机无法编码时会提示调整。「自动」仍可改用 H.265。
• 保存后检查系统相册是否已收录视频。若索引信息不完整，会尝试重新扫描。
• 在抖音或剪辑软件中选不到成片时，可在处理结果中点「分享」。遇到格式不支持时，可手选 H.264 重新导出。''',
  '1.2.3' =>
    '''### 运动模糊
• 优化 ALH 光流与中间帧计算，保留原有采样精度。处理页跟随已完成的帧数刷新。
• 高质量模式优化了 CPU 轨迹采样。手动选择 GPU 后，可尝试用 GPU 采样，光流仍由 CPU 计算。

### 视频导出与界面设置
• 视频补帧、视频超分和运动模糊统一提供「高」「极高」「自定义」三种选择。旧版的低、中档自动改为高，自定义码率保留。
• 视频超分的「锐化」更名为「自适应锐化」，移除滑块下方的说明。
• 「处理时削弱界面动效」默认关闭，已保存的选择继续生效。
• 修复部分旧设置恢复后无法重新保存补帧档位的问题。部分设备在首屏显示前崩溃后，下次启动会尝试兼容渲染。''',
  '1.2.2' =>
    '''### ALH Frame 补帧算法升级
• 改进连续运动和快速摇镜时的跟踪，减少字幕撕裂、人物边缘重影和细线闪烁。
• 「高质量 (ALH)」运动模糊同步升级，减少拖影边缘的扭曲。

### 视频超分 · 双尺度自适应锐化
• 逐帧强化发丝、字幕和动漫线稿，让细线更分明，笔触更利落。遇到高反差边缘自动减弱锐化，减少白边和锯齿感。
• 导出画质保留「高」「极高」和「自定义」，旧设置中的「低」「中」自动调整为「高」。

### 界面与处理响应
• 调淡液态玻璃底栏的白色亮边，缩小图标和文字，让各个选项之间更宽松。
• 缩短部分手机等待硬件检测的时间，改善读取视频信息时的卡顿，支持在等待时取消。''',
  '1.2.1' =>
    '''### 设置页兼容性
• 打开设置时只读取已有的硬件信息，避免加载推理驱动引发闪退。
• GPU 和 NPU 尚未使用时显示「未检测」，实际处理时按需检测。重置测速缓存后也会等到下次处理再检测。''',
  '1.2.0' =>
    '''### 新增运动模糊
• 在底栏打开「运动模糊」，选择「快速」或「高质量 (ALH)」，可调节模糊率、融合效果和拖影方向。
• 保留原片分辨率与帧率，尽量让静止区域保持清晰，减少转场时的重影。

### 图片与视频导出
• JPG 保存质量可调，改善长图放大时的内存占用。
• 加强视频尺寸、画面和尾帧校验，减少部分设备导出时出现条纹或丢帧的问题。

### 支持开发者
• 所有功能继续免费。处理成功后偶尔会出现赞助邀请，可点「下次再说」继续使用。''',
  '1.1.4' =>
    '''### 启动与稳定性
• 精简启动流程，后台读取诊断记录，缩短等待首屏的时间。读取设置较慢时，可继续等待或点「重试」。
• 检测到上次启动异常时，本次会暂时关闭液态玻璃，可在「主题和样式」中恢复。

### 操作体验
• 扩大液态玻璃的折射范围，拖动更跟手，松手后平滑归位。
• 图片和视频超分的「高清」模型更名为「降噪修复」，模型和已保存的选择保持不变。
• 减少模糊图检测时的临时内存占用，改善小屏和大字体下的操作体验。''',
  '1.1.3' =>
    '''### 新增功能
• 接入 NPU 硬件推理（适配高通骁龙 HTP 与联发科天玑 APU），支持自动测速校验与异常自动回退，并提供 NPU 与 GPU 异构协同。
• 视频补帧与视频超分新增导出编码设置：支持自动 / H.264 / H.265 / AV1 编码格式，提供 VBR / CBR / CQ 码控模式与 1–10 秒关键帧间隔调节。
• 合并「视频码率 / 画质」为统一入口（低 / 中 / 高 / 极高），新增自定义码率弹窗，支持 0.5–250 Mbps 快捷档位与任意数值输入。

### 性能优化与体验改进
• 重构底部悬浮栏液态玻璃 V2 折射、色散与双向高光效果，明暗主题均更通透清晰。
• 优化自定义码率面板交互，为新增动态选项补齐弹簧展开过渡动画。
• 深度优化视频编解码色彩、裁剪、旋转、帧缓冲池与 NEON 像素管线，完善四级流水线取消恢复与稳定性。

### 问题修复
• 修复超分任务切后台或暂停期间被系统短暂冻结时，误判 GPU 超时并触发分块连续收缩变慢的问题。
• 修复保活心跳日志中 sleepMs 因时钟边界差偶发显示为 -1 的统计偏差。''',
  '1.1.2' =>
    '''### 新增功能
• 新增「写实」超分模型（NomosUni SPAN，内置原生 2×/4× 权重），适合写实照片、游戏画面与真实纹理放大。
• 新增「实拍」超分模型（2xNomosUni Compact，仅限 2×），速度更快，适合日常实拍人像与手机直出照片。
• 视频超分新增「高清」模型（Real-CUGAN denoise3x），并提供原生 2×/3× 权重；3× 模型支持原生图内缩放，减少来回搬运像素。
• 处理进度卡片新增当前运行设备标记（GPU / CPU）和预计剩余时间，方便随时判断处理速度和还要等多久。
• 导出完成后新增「打开查看」和「分享」快捷入口，结果弹窗和页面底部结果卡都能一键用相册或播放器打开，多图支持一键批量分享。
• 「模糊图智能修复」和「分块大小」新增问号说明弹窗，「主题和样式」新增「隐藏问号提示」开关，熟悉后可一键隐藏界面问号。
• 新增超重任务预警和慢帧耗时提示：遇到长视频高倍率或每帧耗时明显偏高时，会及时给出换用轻量模型或 2× 倍率的建议。
• 新增后台保活提醒：未开启电池优化豁免时，视频处理卡片会提示切后台可能被冻结，并提供「去开启」直达按钮。
• 启动检查更新改为有新版必弹提醒；老版本跨多个版本升级时，会汇总展示期间各版本的更新内容。

### 性能优化与体验改进
• 新增原生 C/NEON 像素加速库，加速 YUV 与 BGRA 转换、双线性缩放和张量转换，大幅降低 2K/4K 视频读写开销。
• 放宽多核手机线程上限，优化全大核旗舰机型的大核识别，提升主流新款骁龙/天玑设备的 CPU 吞吐。
• RIFE 纯补帧延迟放大移至编码线程并行处理，减少主推理线程等待，长视频补帧更顺滑。
• 优化 GPU 测速对齐与预热机制，完善视频超分 GPU 偏好与 CPU 线程优选缓存，减少重复探测。
• 优化 Adreno 830 / 840 / 850 及新一代骁龙（SM8850 等）GPU 分块档位识别策略。
• 超分模型菜单统一按权重从小到大排序，动漫轻量排在动漫上方；仅支持 2× 的模型自动打标「仅限2×」并禁用 3×/4× 选项。
• 优化动漫视频线条亮度保护，减少高对比轮廓发虚和边缘过软。
• 智能去重策略统一按「保守 / 均衡 / 激进」顺序排列，默认「均衡」居中，逻辑更直观。
• 预计剩余时间自动扣除暂停时长，暂停期间停止倒数，减少开头预热抖动。

### 问题修复
• 修复原生像素库 NEON 双线性缩放右下角像素可能越界读取 4 字节的安全隐患。
• 修复部分天玑机型（如 MT6993）视频解码裁剪对齐微差导致超分连续失败的问题，支持 ±16 px 内平滑适配且绝不超出确认尺寸。
• 修复部分天玑机型切换音轨后未归零、导致导出视频无声的问题；遇负时间戳偏移造成 0 样本时会自动回退重试。
• 修复 CPU 线程优选对残差模型校验方式不够严格的问题，补齐对齐检查，避免异常输出。
• 修复大内存手机超分运行过程中分块尺寸连续缩小、导致重复建网雪崩变慢的问题。
• 修复运行中卡片「暂停」和「停止」按钮高度不一致的问题，同时统一更新详情页次级按钮紧凑尺寸。
• 修复降级保存到应用私有目录时无法直接查看/分享的问题，统一走只读安全共享通道，兼容 Android 7 至最新版本。''',
  '1.1.1' =>
    '''• 超分新增「动漫轻量」模型（ArtCNN C4F32_DS），2× 直接使用原生 2× 模型，3× 和 4× 按档位继续放大。
• 图片放大和视频超分都支持「动漫轻量」，视频超分还可选「细节」；旧版本保存的模型会自动匹配可用选项。
• 优化动漫视频的线条与色度处理，减少细线发虚和颜色偏移。
• 优化推理设备的自动选择：GPU 和 CPU 交替多轮实测，只有多次稳定更快且画面校验通过才切换，并记住结果减少重复探测。
• 优化 CPU 线程选择：只有输出逐像素一致且实测明显更快才采用；大内存手机优先使用更大分块，减少中途换分块和重复加载模型。
• 视频超分导出在高画质档位参考原片码率，改善高分辨率、高细节成片的清晰度。
• 硬件编码器无法处理当前尺寸或帧率时，会自动改用内置 HEVC 软件编码完成导出，不再直接失败；软件编码速度会慢于硬件编码。
• 优化 Adreno 830 / 840 设备的 GPU 分块与 CPU 回退，GPU 数值校验或运行异常时会自动改用 CPU。
• 修复 ALH Frame 在部分画面上的暗斑与纯色过渡问题。
• 改进运行日志：记录每帧耗时、推理选择和后台休眠状态；分享或导出的日志文件名及内容会显示软件版本。
• 旧版本保存的画质档位和自定义码率设置会安全回落到当前可用档位。''',
  '1.1.0' =>
    '''• 视频超分支持自动或手动分块，默认保留音频。
• 图片放大新增「超高清」模型，菜单显示模型原名。
• ALH Frame 升级到 5.1，去重补帧保留原片时间戳。
• 优化骁龙设备超分、批量导入和后台处理。
• 调整底栏与页面动效，支持处理时削弱动效。
• 完善运行日志和通知，显示输出帧率与分块进度。
• 自动检查更新在启动时和前台每两小时进行，处理时不弹窗。''',
  '1.0.2' =>
    '''• 图片放大新增「超高清」，菜单显示模型原名。视频超分移除原片混合。
• ALH Frame 升级到 5.1，去重补帧保留原片时间戳。
• 优化底栏折射和滑动手感，调整桌面图标。
• 「主题和样式」支持左右滑动切页和处理时削弱动效。
• 视频超分支持选择分块大小，默认自动分块并保留音频。
• 优化骁龙超分、素材导入和暂停处理。
• 新增更新详情。自动检查在启动时和前台每两小时进行，处理时不弹窗。''',
  _ => '暂无本地记录，可刷新公告查看最新发布内容。',
};

class ChangesDialog extends StatelessWidget {
  const ChangesDialog({
    super.key,
    required this.version,
    this.notes,
    this.onDetails,
  });
  final String version;
  final String? notes;
  final VoidCallback? onDetails;

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: Text('更新详情  $version'),
    content: notes == null
        ? AnnouncementText(installedNotes(version))
        : Text(
            previewText(notes!),
            maxLines: 7,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(height: 1.6),
          ),
    actions: [
      if (onDetails != null)
        TextButton(onPressed: onDetails, child: const Text('查看详情')),
      FilledButton(
        onPressed: () => Navigator.of(context).pop(),
        child: const Text('知道了'),
      ),
    ],
  );
}

String _announcementLine(String text) =>
    text.replaceFirst(RegExp(r'^[•·]\s*'), '').replaceAll(' · ', '  ');

String previewText(String notes) => notes
    .split('\n')
    .map((l) => _announcementLine(l).replaceFirst(RegExp(r'^#{1,6}\s+'), ''))
    .take(4)
    .join('\n');

class AnnouncementPreview extends StatelessWidget {
  const AnnouncementPreview(this.notes, {super.key, this.onDetails});
  final String notes;
  final VoidCallback? onDetails;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final summary = previewText(notes).split('\n').take(3).toList();
    return Padding(
      padding: const EdgeInsets.only(bottom: 14),
      child: Material(
        color: scheme.surface.withValues(alpha: .78),
        borderRadius: BorderRadius.circular(16),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onDetails,
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Expanded(
                      child: Text(
                        '更新公告',
                        style: TextStyle(fontWeight: FontWeight.w700),
                      ),
                    ),
                    if (onDetails != null) ...[
                      Text(
                        '查看全文',
                        style: TextStyle(
                          fontSize: 12.5,
                          color: scheme.onSurfaceVariant,
                        ),
                      ),
                      const Icon(Icons.chevron_right_rounded, size: 16),
                    ],
                  ],
                ),
                const SizedBox(height: 6),
                for (final line in summary)
                  Text(
                    line,
                    maxLines: summary.length == 1 ? 3 : 1,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(fontSize: 13.5, height: 1.5),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class AnnouncementText extends StatelessWidget {
  const AnnouncementText(this.notes, {super.key});
  final String notes;
  @override
  Widget build(BuildContext context) {
    final lines = notes.split('\n');
    final heading = RegExp(r'^#{1,6}\s+');
    return Text.rich(
      TextSpan(
        children: [
          for (final (i, line) in lines.indexed) ...[
            if (i > 0)
              const TextSpan(text: '\n', style: TextStyle(height: 1.85)),
            TextSpan(
              text: _announcementLine(line).replaceFirst(heading, ''),
              style: heading.hasMatch(line)
                  ? const TextStyle(
                      fontWeight: FontWeight.w700,
                      fontSize: 16,
                      height: 2.15,
                    )
                  : null,
            ),
          ],
        ],
      ),
      style: const TextStyle(height: 1.65, fontSize: 14.5),
    );
  }
}

typedef ReleaseStatus = ({
  AppRelease? release,
  bool loading,
  bool offline,
  bool cached,
});

class UpdateDetails extends StatelessWidget {
  const UpdateDetails({
    super.key,
    required this.current,
    required this.status,
    required this.refresh,
    required this.openPage,
  });
  final String current;
  final ValueListenable<ReleaseStatus> status;
  final VoidCallback refresh;
  final ValueChanged<String> openPage;

  @override
  Widget build(BuildContext context) => ValueListenableBuilder<ReleaseStatus>(
    valueListenable: status,
    builder: (context, state, _) {
      final release = state.release;
      final same = release?.version == current;
      final newest = release?.newerThan(current) ?? false;
      final local = Panel(
        title: '当前版本',
        trailing: VersionBadge(current),
        children: [AnnouncementText(installedNotes(current))],
      );
      final showLocal = !same || release!.notes.isEmpty;
      return Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 640),
          child: ListView(
            padding: const EdgeInsets.fromLTRB(16, 4, 16, 28),
            children: [
              Row(
                children: [
                  Expanded(
                    child: Hint(
                      state.loading
                          ? '正在获取公告…'
                          : state.offline
                          ? '暂时无法联网，已显示本机记录'
                          : state.cached
                          ? '上次保存的公告'
                          : release == null
                          ? '本机更新记录'
                          : '来自 GitHub 发布页',
                    ),
                  ),
                  TextButton.icon(
                    onPressed: state.loading ? null : refresh,
                    icon: const Icon(Icons.refresh_rounded, size: 18),
                    label: const Text('刷新公告'),
                  ),
                ],
              ),
              const SizedBox(height: 4),
              if (!newest && showLocal) local,
              if (release != null && (release.notes.isNotEmpty || !same))
                Panel(
                  title: same
                      ? '当前版本'
                      : newest
                      ? '新版本公告'
                      : '最近发布',
                  trailing: VersionBadge(release.version),
                  children: [
                    if (release.notes.isEmpty)
                      const Hint('暂无公告正文，可前往发布页查看。')
                    else
                      SelectionArea(child: AnnouncementText(release.notes)),
                    const SizedBox(height: 8),
                    Align(
                      alignment: Alignment.centerLeft,
                      child: OutlinedButton.icon(
                        onPressed: () => openPage(release.page),
                        style: OutlinedButton.styleFrom(
                          minimumSize: const Size(0, 40),
                          padding: const EdgeInsets.symmetric(horizontal: 14),
                          textStyle: const TextStyle(
                            fontSize: 14,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                        icon: const Icon(Icons.open_in_new_rounded, size: 16),
                        label: const Text('查看发布页'),
                      ),
                    ),
                  ],
                ),
              if (newest) local,
            ],
          ),
        ),
      );
    },
  );
}
