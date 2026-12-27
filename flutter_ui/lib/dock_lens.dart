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

  static final _shapes = [
    Path()
      ..addRRect(
        RRect.fromRectAndRadius(
          const Rect.fromLTRB(3, 3, 21, 21),
          const Radius.circular(3),
        ),
      )
      ..moveTo(3.6, 17)
      ..lineTo(8.4, 11.8)
      ..lineTo(11.8, 15.3)
      ..lineTo(15.6, 11.4)
      ..lineTo(20.5, 16.4)
      ..addOval(Rect.fromCircle(center: const Offset(9, 8), radius: 1.25)),
    Path()
      ..addArc(
        const Rect.fromLTWH(2.5, 2.5, 19, 19),
        -math.pi * .45,
        math.pi * .90,
      )
      ..addArc(
        const Rect.fromLTWH(2.5, 2.5, 19, 19),
        math.pi * .57,
        math.pi * .21,
      )
      ..addArc(
        const Rect.fromLTWH(2.5, 2.5, 19, 19),
        math.pi * .90,
        math.pi * .20,
      )
      ..addArc(
        const Rect.fromLTWH(2.5, 2.5, 19, 19),
        math.pi * 1.22,
        math.pi * .21,
      )
      ..moveTo(10, 8.3)
      ..lineTo(15.5, 12)
      ..lineTo(10, 15.7)
      ..close(),
    Path()
      ..addRRect(
        RRect.fromRectAndRadius(
          const Rect.fromLTRB(2, 4.5, 22, 19.5),
          const Radius.circular(2.6),
        ),
      )
      ..moveTo(7, 9)
      ..lineTo(11, 12)
      ..lineTo(7, 15)
      ..close()
      ..moveTo(15.4, 8)
      ..lineTo(18.5, 8)
      ..lineTo(18.5, 11.1)
      ..moveTo(17.8, 8.7)
      ..lineTo(14.1, 12.4),
    Path()
      ..moveTo(3.5, 7)
      ..lineTo(7, 7)
      ..moveTo(1.5, 12)
      ..lineTo(5.5, 12)
      ..moveTo(3.5, 17)
      ..lineTo(7, 17)
      ..addOval(Rect.fromCircle(center: const Offset(15.2, 12), radius: 6.7)),
    Path()
      ..moveTo(3, 5)
      ..lineTo(7, 5)
      ..moveTo(11, 5)
      ..lineTo(21, 5)
      ..moveTo(3, 12)
      ..lineTo(13, 12)
      ..moveTo(17, 12)
      ..lineTo(21, 12)
      ..moveTo(3, 19)
      ..lineTo(7, 19)
      ..moveTo(11, 19)
      ..lineTo(21, 19)
      ..addOval(Rect.fromCircle(center: const Offset(9, 5), radius: 2))
      ..addOval(Rect.fromCircle(center: const Offset(15, 12), radius: 2))
      ..addOval(Rect.fromCircle(center: const Offset(9, 19), radius: 2)),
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
      ..strokeWidth = 1.9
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
