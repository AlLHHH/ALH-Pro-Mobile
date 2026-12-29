import 'dart:math' as math;
import 'package:flutter/material.dart';
import 'dock_metrics.dart';
import 'dock_glass.dart'
    show dockRefractionBand, dockGlassIor, dockGlassThickness;

/// Optical coordinates are in dock pixels. Only the overlapping part of a
/// vector glyph is displaced. Text stays in its own layer at native resolution.
class DockLens extends StatelessWidget {
  const DockLens({
    super.key,
    required this.count,
    required this.position,
    required this.step,
    required this.inset,
    required this.size,
    required this.depth,
    required this.bend,
    required this.refractVectors,
    required this.secondary,
    required this.accent,
    required this.glass,
  });
  final int count;
  final bool refractVectors, glass;
  final Color secondary, accent;
  final double position, step, inset, depth, bend;
  final Size size;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: EdgeInsets.symmetric(horizontal: inset),
      child: Row(
        children: List.generate(count, (i) {
          final distance = i - position;
          final focus = (1 - distance.abs()).clamp(0.0, 1.0);
          final dx = distance * step;
          final scale =
              DockMetrics.iconSize /
              24 *
              (1 + (glass ? DockMetrics.symbolLift * focus * depth : 0));
          return Expanded(
            child: Center(
              child: Transform.translate(
                offset: const Offset(0, DockMetrics.iconY),
                child: Transform.scale(
                  scale: scale,
                  child: CustomPaint(
                    size: const Size.square(24),
                    painter: DockGlyph(
                      i,
                      Color.lerp(secondary, accent, focus)!,
                      size / scale,
                      Offset(dx, DockMetrics.iconY) / scale,
                      refractVectors && dx.abs() < size.width / 2 + 12 * scale
                          ? depth
                          : 0,
                      bend,
                    ),
                  ),
                ),
              ),
            ),
          );
        }),
      ),
    );
  }
}

// 低版本引擎使用与着色器相同的曲面，逆向求出笔画的投影位置。
Offset refractDockPoint(Offset p, Size size, double depth, double bend) {
  if (depth <= 0 || size.isEmpty) return p;
  final r = size.shortestSide * .5;
  final room = size.width * .5 - r;
  final rx = r - p.dx.sign * (bend * r * .24).clamp(-room, room);
  final x = math.max(0.0, p.dx.abs() - (size.width * .5 - rx)) / rx * p.dx.sign;
  final y = math.max(0.0, p.dy.abs() - (size.height * .5 - r)) / r * p.dy.sign;
  final rho = math.sqrt(x * x + y * y);
  if (rho > 1 || rho == 0) return p;
  final gx = x * r / rx;
  final length = math.sqrt(gx * gx + y * y);
  final nx = gx / length, ny = y / length;
  final inside = (1 - rho) * r * rho / length;
  final band = r * dockRefractionBand;
  if (inside >= band) return p;
  final amplitude = depth * r * dockGlassThickness * (dockGlassIor - 1) * .5;
  double shift = 0;
  for (int i = 0; i < 3; i++) {
    final t = (inside - shift) / band;
    final curve = 4 * t * (1 - t);
    shift = amplitude * curve * curve;
  }
  return Offset(p.dx + nx * shift, p.dy + ny * shift);
}

// Backends without runtime filters keep text at native resolution. Avoid
// splitting a glyph across rescaled slices or repainting the entire row
// for each slice; the vector icons still refract at the capsule boundary.

/// Sample the small line icons just once. Straight lines also need
/// intermediate points so that they can curve as they cross the rim.
class DockGlyph extends CustomPainter {
  const DockGlyph(
    this.index,
    this.color,
    this.size,
    this.center,
    this.depth,
    this.bend,
  );
  final int index;
  final Color color;
  final Size size;
  final Offset center;
  final double depth, bend;

  // One shared 24-unit grid for the native mask and Flutter vector paths.
  static final _shapes = [
    // Photo. Keep a clear gap between the sun and the ridge.
    Path()
      ..addRRect(
        RRect.fromRectAndRadius(
          const Rect.fromLTRB(2.5, 3, 21.5, 21),
          const Radius.circular(4.5),
        ),
      )
      ..addOval(Rect.fromCircle(center: const Offset(8.1, 8.3), radius: 1.35))
      ..moveTo(3, 17.3)
      ..lineTo(7.1, 13.4)
      ..quadraticBezierTo(8.1, 12.4, 9.1, 13.4)
      ..lineTo(11.1, 15.3)
      ..lineTo(15.2, 11.1)
      ..quadraticBezierTo(16.5, 9.8, 17.7, 11.1)
      ..lineTo(21.3, 14.8),
    // Playback with a segmented time ring.
    Path()
      ..addArc(
        const Rect.fromLTWH(2.4, 2.4, 19.2, 19.2),
        -math.pi * .48,
        math.pi * .96,
      )
      ..addArc(
        const Rect.fromLTWH(2.4, 2.4, 19.2, 19.2),
        math.pi * .60,
        math.pi * .22,
      )
      ..addArc(
        const Rect.fromLTWH(2.4, 2.4, 19.2, 19.2),
        math.pi * .94,
        math.pi * .12,
      )
      ..addArc(
        const Rect.fromLTWH(2.4, 2.4, 19.2, 19.2),
        math.pi * 1.18,
        math.pi * .22,
      )
      ..moveTo(10, 8.5)
      ..lineTo(15.7, 12)
      ..lineTo(10, 15.5)
      ..close(),
    // Open the top right corner so the enlarge arrow has its own space.
    Path()
      ..moveTo(12, 5)
      ..lineTo(6, 5)
      ..quadraticBezierTo(2.5, 5, 2.5, 8.5)
      ..lineTo(2.5, 16.3)
      ..quadraticBezierTo(2.5, 19.8, 6, 19.8)
      ..lineTo(17.5, 19.8)
      ..quadraticBezierTo(21, 19.8, 21, 16.3)
      ..lineTo(21, 12.5)
      ..moveTo(8.5, 9.4)
      ..lineTo(13.3, 12.5)
      ..lineTo(8.5, 15.6)
      ..close()
      ..moveTo(16.8, 3.7)
      ..lineTo(21.5, 3.7)
      ..lineTo(21.5, 8.4)
      ..moveTo(21.2, 4)
      ..lineTo(15.9, 9.3),
    Path()
      ..moveTo(4, 7)
      ..lineTo(7.5, 7)
      ..moveTo(1.7, 12)
      ..lineTo(5.7, 12)
      ..moveTo(4, 17)
      ..lineTo(7.5, 17)
      ..addOval(Rect.fromCircle(center: const Offset(15.6, 12), radius: 6.4)),
    // Staggered controls with open centres.
    Path()
      ..moveTo(3, 5)
      ..lineTo(6.8, 5)
      ..moveTo(11.2, 5)
      ..lineTo(21, 5)
      ..moveTo(3, 12)
      ..lineTo(12.8, 12)
      ..moveTo(17.2, 12)
      ..lineTo(21, 12)
      ..moveTo(3, 19)
      ..lineTo(6.8, 19)
      ..moveTo(11.2, 19)
      ..lineTo(21, 19)
      ..addOval(Rect.fromCircle(center: const Offset(9, 5), radius: 2.2))
      ..addOval(Rect.fromCircle(center: const Offset(15, 12), radius: 2.2))
      ..addOval(Rect.fromCircle(center: const Offset(9, 19), radius: 2.2)),
  ];
  static final _contours = [
    for (final path in _shapes)
      [
        for (final metric in path.computeMetrics())
          (
            closed: metric.isClosed,
            points: [
              for (int i = 0; i <= metric.length.ceil(); i++)
                metric
                    .getTangentForOffset(
                      metric.length * i / metric.length.ceil(),
                    )!
                    .position,
            ],
          ),
      ],
  ];

  @override
  void paint(Canvas canvas, Size box) {
    final brush = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1.8
      ..strokeJoin = StrokeJoin.round
      ..strokeCap = StrokeCap.round
      ..color = color;
    if (depth <= 0 || center.dx.abs() >= size.width * .5 + 12) {
      canvas.drawPath(_shapes[index], brush);
      return;
    }
    final delta = center - const Offset(12, 12);
    final projected = Path();
    for (final contour in _contours[index]) {
      bool first = true;
      for (final point in contour.points) {
        final p = refractDockPoint(point + delta, size, depth, bend) - delta;
        if (first) {
          projected.moveTo(p.dx, p.dy);
          first = false;
        } else {
          projected.lineTo(p.dx, p.dy);
        }
      }
      if (contour.closed) projected.close();
    }
    // 轮廓处位移为零，整条笔画一次绘制即可，避免交界处的剪裁缝。
    canvas.drawPath(projected, brush);
  }

  @override
  bool shouldRepaint(DockGlyph old) =>
      old.index != index ||
      old.color != color ||
      old.depth != depth ||
      (depth > 0 &&
          (old.size != size || old.bend != bend || old.center != center));
}
