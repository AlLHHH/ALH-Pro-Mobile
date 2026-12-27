import 'dart:ui' show ImageFilter;
import 'package:flutter/material.dart';
import 'support_panel.dart';

/// Returns true only for an explicit request to postpone the next invitation.
class SupportDialog extends StatefulWidget {
  const SupportDialog({
    super.key,
    required this.onSponsor,
    required this.onSave,
    required this.onQrViewed,
    this.safeGraphics = false,
  });

  final VoidCallback onSponsor, onSave, onQrViewed;
  final bool safeGraphics;

  @override
  State<SupportDialog> createState() => _SupportDialogState();
}

class _SupportDialogState extends State<SupportDialog> {
  bool details = false;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final dark = colors.brightness == Brightness.dark;
    final narrow = MediaQuery.sizeOf(context).width < 360;
    final button = FilledButton.styleFrom(
      minimumSize: const Size(0, 49),
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 12),
      textStyle: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(17)),
    );
    final dialog = Dialog(
      insetPadding: EdgeInsets.symmetric(
        horizontal: narrow ? 16 : 24,
        vertical: 16,
      ),
      constraints: const BoxConstraints(maxWidth: 356),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(30)),
      clipBehavior: Clip.antiAlias,
      backgroundColor: colors.surface,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      child: SingleChildScrollView(
        child: details
            ? SupportPanel(
                onSponsor: widget.onSponsor,
                onSave: widget.onSave,
                onQrViewed: widget.onQrViewed,
                onClose: () => Navigator.pop(context),
              )
            : Container(
                padding: EdgeInsets.fromLTRB(
                  narrow ? 14 : 22,
                  24,
                  narrow ? 14 : 22,
                  22,
                ),
                decoration: BoxDecoration(
                  gradient: RadialGradient(
                    center: const Alignment(0, -.92),
                    radius: .75,
                    colors: [
                      dark ? const Color(0xff44272f) : const Color(0xffffe9ec),
                      colors.surface,
                    ],
                  ),
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const CustomPaint(size: Size(116, 82), painter: _Heart()),
                    const SizedBox(height: 12),
                    Text(
                      '喜欢 ALH Pro 吗？',
                      textAlign: TextAlign.center,
                      style: TextStyle(
                        fontSize: 22,
                        fontWeight: FontWeight.w700,
                        color: colors.onSurface,
                      ),
                    ),
                    const SizedBox(height: 10),
                    Text(
                      '如果它帮到了你，欢迎请我喝杯奶茶。\n无论是否赞助，所有功能都免费。',
                      textAlign: TextAlign.center,
                      style: TextStyle(
                        fontSize: 14,
                        height: 1.65,
                        color: colors.onSurfaceVariant,
                      ),
                    ),
                    const SizedBox(height: 24),
                    Row(
                      children: [
                        Expanded(
                          flex: 9,
                          child: FilledButton(
                            style: button.copyWith(
                              backgroundColor: WidgetStatePropertyAll(
                                colors.surfaceContainerHighest,
                              ),
                              foregroundColor: WidgetStatePropertyAll(
                                colors.onSurface,
                              ),
                            ),
                            onPressed: () => Navigator.pop(context, true),
                            child: const Text(
                              '下次再说',
                              textAlign: TextAlign.center,
                            ),
                          ),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          flex: 11,
                          child: FilledButton(
                            style: button,
                            onPressed: () => setState(() => details = true),
                            child: const Text(
                              '支持开发者',
                              textAlign: TextAlign.center,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
      ),
    );
    if (widget.safeGraphics) return dialog;
    return BackdropFilter(
      filter: ImageFilter.blur(sigmaX: 5, sigmaY: 5),
      child: dialog,
    );
  }
}

class _Heart extends CustomPainter {
  const _Heart();

  @override
  void paint(Canvas canvas, Size size) {
    final paint = Paint();
    final heart = Path()
      ..moveTo(58, 23)
      ..cubicTo(39, -1, 11, 22, 28, 45)
      ..cubicTo(34, 54, 46, 62, 54, 68)
      ..quadraticBezierTo(58, 71, 62, 68)
      ..cubicTo(70, 62, 82, 54, 88, 45)
      ..cubicTo(105, 22, 77, -1, 58, 23)
      ..close();
    canvas.save();
    canvas.translate(58, 41);
    canvas.rotate(-.13);
    canvas.translate(-58, -41);
    canvas.drawPath(
      heart.shift(const Offset(0, 6)),
      Paint()
        ..color = const Color(0x55ed355f)
        ..maskFilter = const MaskFilter.blur(BlurStyle.normal, 7),
    );
    paint.shader = const LinearGradient(
      begin: Alignment.topLeft,
      end: Alignment.bottomRight,
      colors: [
        Color(0xffffb3a5),
        Color(0xffff626f),
        Color(0xffec255d),
        Color(0xffff8188),
      ],
      stops: [0, .37, .78, 1],
    ).createShader(heart.getBounds());
    canvas.drawPath(heart, paint);
    canvas.clipPath(heart);
    paint.shader = const RadialGradient(
      colors: [Color(0x99ffffff), Color(0x00ffffff)],
    ).createShader(const Rect.fromLTWH(51, -4, 47, 42));
    canvas.drawPath(heart, paint);
    canvas.drawPath(
      Path()
        ..moveTo(31, 31)
        ..quadraticBezierTo(33, 22, 43, 22),
      Paint()
        ..color = const Color(0xbbffffff)
        ..style = PaintingStyle.stroke
        ..strokeCap = StrokeCap.round
        ..strokeWidth = 4.5,
    );
    canvas.restore();
    void glint(double x, double y, double r, Color color) {
      canvas.drawPath(
        Path()
          ..moveTo(x, y - r)
          ..quadraticBezierTo(x + 1, y - 1, x + r * .8, y)
          ..quadraticBezierTo(x + 1, y + 1, x, y + r)
          ..quadraticBezierTo(x - 1, y + 1, x - r * .8, y)
          ..quadraticBezierTo(x - 1, y - 1, x, y - r),
        Paint()..color = color,
      );
    }

    glint(12, 39, 7, const Color(0xffff9c7e));
    glint(99, 11, 10, const Color(0xffff869d));
    glint(92, 61, 5, const Color(0xffffb889));
  }

  @override
  bool shouldRepaint(_Heart oldDelegate) => false;
}
