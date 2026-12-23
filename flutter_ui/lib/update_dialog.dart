import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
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
    final baseButton = FilledButton.icon(
      onPressed: checking ? null : check,
      style: FilledButton.styleFrom(
        padding: const EdgeInsets.symmetric(horizontal: 15),
        minimumSize: const Size(112, 40),
        disabledBackgroundColor: colors.primary.withValues(alpha: .82),
        disabledForegroundColor: colors.onPrimary,
        shape: const StadiumBorder(),
        textStyle: const TextStyle(fontSize: 14, fontWeight: FontWeight.w600),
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
    final button = hasUpdate && !MediaQuery.disableAnimationsOf(context)
        ? _UpdateGlow(child: baseButton)
        : baseButton;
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
  const UpdateDialog({super.key, required this.current, required this.release});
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
    final hash = latest.sha256;
    return AlertDialog(
      scrollable: true,
      title: Text('发现新版本 ${latest.version}'),
      content: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (latest.apk == null)
            Text('当前版本 $current。安装包暂未就绪，请稍后到发布页查看。')
          else ...[
            Text(
              latest.bytes <= 0
                  ? '当前版本 $current'
                  : '当前版本 $current　·　${(latest.bytes / 1048576).toStringAsFixed(1)} MB',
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
            const SizedBox(height: 8),
            const Hint(
              '由浏览器下载。使用第三方镜像 $mirrorHost 时，请对照 GitHub 发布页核验文件。校验不一致时请勿安装。',
            ),
            if (hash != null)
              Align(
                alignment: Alignment.centerLeft,
                child: TextButton.icon(
                  onPressed: () async {
                    await Clipboard.setData(ClipboardData(text: hash));
                    if (context.mounted) {
                      ScaffoldMessenger.of(context).showSnackBar(
                        const SnackBar(content: Text('已复制安装包 SHA-256')),
                      );
                    }
                  },
                  icon: const Icon(Icons.copy_rounded, size: 15),
                  label: const Text('复制 SHA-256'),
                ),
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
  const _UpdateGlow({required this.child});
  final Widget child;
  @override
  State<_UpdateGlow> createState() => _UpdateGlowState();
}

class _UpdateGlowState extends State<_UpdateGlow>
    with SingleTickerProviderStateMixin {
  late final AnimationController light = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 2650),
  )..repeat(count: 3);
  @override
  void dispose() {
    light.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => RepaintBoundary(
    child: ClipRRect(
      borderRadius: BorderRadius.circular(100),
      child: CustomPaint(
        foregroundPainter: _Sheen(
          light,
          Theme.of(context).colorScheme.onPrimary,
        ),
        child: widget.child,
      ),
    ),
  );
}

class _Sheen extends CustomPainter {
  _Sheen(this.progress, this.color) : super(repaint: progress);
  final Animation<double> progress;
  final Color color;
  @override
  void paint(Canvas canvas, Size size) {
    final x = size.width * (progress.value * 2.3 - .45);
    if (x > size.width * 1.5) return;
    final stripe = Rect.fromCenter(
      center: Offset(x, size.height / 2),
      width: size.width * .8,
      height: size.height,
    );
    canvas.drawRect(
      Offset.zero & size,
      Paint()
        ..shader = LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [
            color.withValues(alpha: 0),
            color.withValues(alpha: .23),
            color.withValues(alpha: 0),
          ],
          stops: const [.23, .5, .77],
        ).createShader(stripe),
    );
  }

  @override
  bool shouldRepaint(_Sheen old) =>
      color != old.color || progress != old.progress;
}

class ChangesDialog extends StatelessWidget {
  const ChangesDialog({super.key, required this.version});
  final String version;

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: Text('更新详情  $version'),
    content: const Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text('修复部分设备切换页面时卡住、底栏显示异常和闪退的问题。'),
        SizedBox(height: 12),
        Text('优化批量导入和缩略图加载，减少滑动卡顿。'),
        SizedBox(height: 12),
        Text('修复部分视频导出后没有声音的问题，兼容更多音频格式。'),
        SizedBox(height: 12),
        Text('发现新版本后，设置页会保留更新入口。'),
      ],
    ),
    actions: [
      FilledButton(
        onPressed: () => Navigator.of(context).pop(),
        child: const Text('知道了'),
      ),
    ],
  );
}
