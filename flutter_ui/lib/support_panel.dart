import 'dart:async';
import 'package:flutter/material.dart';
import 'widgets.dart';

/// 设置页中的「支持开发者」卡片。
///
/// 只展示赞赏码预览与两个操作入口，打开爱发电和保存原图由外部回调处理。
class SupportPanel extends StatelessWidget {
  const SupportPanel({
    super.key,
    required this.onSponsor,
    required this.onSave,
    this.onClose,
    this.onQrViewed,
  });

  final VoidCallback onSponsor, onSave;
  final VoidCallback? onClose, onQrViewed;

  Future<void> _showQr(BuildContext context) => showDialog<void>(
    animationStyle: motionStyle(context),
    context: context,
    builder: (context) =>
        _SponsorQrDialog(onSave: onSave, onViewed: onQrViewed),
  );

  @override
  Widget build(BuildContext context) {
    final scaled = MediaQuery.textScalerOf(context).scale(14);
    return Panel(
      title: '支持开发者',
      trailing: onClose == null
          ? null
          : IconButton(
              tooltip: '关闭',
              onPressed: onClose,
              icon: const Icon(Icons.close_rounded, size: 20),
            ),
      children: [
        LayoutBuilder(
          builder: (context, box) {
            final stacked = scaled > 18 || box.maxWidth < 248;
            final preview = _QrPreview(
              size: stacked ? 92 : 84,
              onTap: () => _showQr(context),
            );
            final sponsor = _SupportAction(
              filled: true,
              icon: Icons.favorite_border_rounded,
              label: '前往爱发电',
              onPressed: onSponsor,
            );
            final save = _SupportAction(
              icon: Icons.download_rounded,
              label: '保存赞赏码',
              onPressed: onSave,
            );
            if (stacked)
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Center(child: preview),
                  const SizedBox(height: 12),
                  sponsor,
                  const SizedBox(height: 10),
                  save,
                ],
              );
            return Row(
              children: [
                preview,
                const SizedBox(width: 14),
                Expanded(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [sponsor, const SizedBox(height: 8), save],
                  ),
                ),
              ],
            );
          },
        ),
      ],
    );
  }
}

class _QrPreview extends StatelessWidget {
  const _QrPreview({required this.size, required this.onTap});

  final double size;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Semantics(
    button: true,
    label: '查看完整赞赏码',
    onTap: onTap,
    excludeSemantics: true,
    child: Material(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(16),
        side: BorderSide(color: Colors.black.withValues(alpha: .08)),
      ),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: SizedBox(
          width: size,
          height: size,
          child: Padding(
            padding: const EdgeInsets.all(6),
            child: Image.asset(
              'assets/zanshang.jpg',
              fit: BoxFit.contain,
              filterQuality: FilterQuality.medium,
            ),
          ),
        ),
      ),
    ),
  );
}

class _SupportAction extends StatelessWidget {
  const _SupportAction({
    required this.icon,
    required this.label,
    required this.onPressed,
    this.filled = false,
  });

  final IconData icon;
  final String label;
  final VoidCallback onPressed;
  final bool filled;

  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    const compact = ButtonStyle(
      minimumSize: WidgetStatePropertyAll(Size(0, 44)),
      padding: WidgetStatePropertyAll(EdgeInsets.symmetric(horizontal: 14)),
      textStyle: WidgetStatePropertyAll(
        TextStyle(fontSize: 14, fontWeight: FontWeight.w600),
      ),
      tapTargetSize: MaterialTapTargetSize.shrinkWrap,
    );
    final text = Text(label, textAlign: TextAlign.center);
    if (filled)
      return FilledButton.icon(
        onPressed: onPressed,
        style: compact,
        icon: Icon(icon, size: 18),
        label: text,
      );
    return OutlinedButton.icon(
      onPressed: onPressed,
      style: compact.copyWith(
        side: WidgetStatePropertyAll(
          BorderSide(color: s.onSurface.withValues(alpha: .16)),
        ),
      ),
      icon: Icon(icon, size: 18),
      label: text,
    );
  }
}

class _SponsorQrDialog extends StatefulWidget {
  const _SponsorQrDialog({required this.onSave, this.onViewed});

  final VoidCallback onSave;
  final VoidCallback? onViewed;

  @override
  State<_SponsorQrDialog> createState() => _SponsorQrDialogState();
}

class _SponsorQrDialogState extends State<_SponsorQrDialog>
    with WidgetsBindingObserver {
  Timer? _viewTimer;
  bool _loaded = false, _viewed = false, _current = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _current = ModalRoute.isCurrentOf(context) == true;
    _trackVisibility();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) =>
      _trackVisibility();

  // Count five continuous seconds with the full image actually on screen.
  // A thumbnail, failed decode, covered route or background time never counts.
  void _trackVisibility() {
    if (!_loaded || _viewed || widget.onViewed == null) return;
    if (!_current ||
        WidgetsBinding.instance.lifecycleState != AppLifecycleState.resumed) {
      _viewTimer?.cancel();
      _viewTimer = null;
      return;
    }
    _viewTimer ??= Timer(const Duration(seconds: 5), () {
      if (!mounted || ModalRoute.of(context)?.isCurrent != true) return;
      _viewed = true;
      widget.onViewed?.call();
    });
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _viewTimer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    return Dialog(
      backgroundColor: s.surface,
      surfaceTintColor: Colors.transparent,
      insetPadding: const EdgeInsets.symmetric(horizontal: 24, vertical: 24),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(26)),
      clipBehavior: Clip.antiAlias,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 360),
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(18, 8, 10, 18),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  const Expanded(child: Heading('赞赏码')),
                  IconButton(
                    tooltip: '关闭',
                    onPressed: () => Navigator.of(context).pop(),
                    color: s.onSurfaceVariant,
                    icon: const Icon(Icons.close_rounded, size: 22),
                  ),
                ],
              ),
              Padding(
                padding: const EdgeInsets.only(right: 8),
                child: Center(
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 300),
                    child: AspectRatio(
                      aspectRatio: 1,
                      child: DecoratedBox(
                        decoration: BoxDecoration(
                          color: Colors.white,
                          borderRadius: BorderRadius.circular(20),
                          border: Border.all(
                            color: Colors.black.withValues(alpha: .08),
                          ),
                        ),
                        child: Padding(
                          padding: const EdgeInsets.all(10),
                          child: Image.asset(
                            'assets/zanshang.jpg',
                            fit: BoxFit.contain,
                            semanticLabel: '赞赏码',
                            frameBuilder: (_, child, frame, _) {
                              if (frame != null && !_loaded) {
                                _loaded = true;
                                WidgetsBinding.instance.addPostFrameCallback((
                                  _,
                                ) {
                                  if (mounted) _trackVisibility();
                                });
                              }
                              return child;
                            },
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
              const SizedBox(height: 16),
              Padding(
                padding: const EdgeInsets.only(right: 8),
                child: _SupportAction(
                  filled: true,
                  icon: Icons.download_rounded,
                  label: '保存赞赏码',
                  onPressed: () {
                    Navigator.of(context).pop();
                    widget.onSave();
                  },
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
