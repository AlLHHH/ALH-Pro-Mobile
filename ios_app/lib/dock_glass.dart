import 'dart:ui' as ui;
import 'package:flutter/material.dart';

/// Inward reach of the rim, shared by the shader and vector fallback.
const dockRefractionBand = .70;
// Fractions of the radius. Keep both below half the band width so the
// quadratic sampling profile stays monotonic all the way to the edge.
const dockRefractionTop = .165;
const dockRefractionSide = .24;

/// Frost just the clipped strip below the glyphs. A single fixed kernel is
/// reused at rest and in motion. Only the tint animates under the finger.
class DockSurface extends StatelessWidget {
  const DockSurface({
    super.key,
    required this.dark,
    required this.depth,
    required this.surface,
  });
  final bool dark;
  final double depth;
  final Color surface;

  // Soften the paper under labels more than under the icons. Even when a
  // black/white button scrolls underneath a tab its label must stay readable.
  static Color labelVeil(bool dark) =>
      dark ? const Color(0xb81a1b20) : const Color(0xbaffffff);

  static Color secondaryInk(bool dark) =>
      dark ? const Color(0xffe0e2e8) : const Color(0xff40424b);

  static final _frost = ui.ImageFilter.blur(sigmaX: 4.5, sigmaY: 4.5);

  @override
  Widget build(BuildContext context) {
    final top = Color.lerp(
      surface.withValues(alpha: dark ? .79 : .76),
      dark ? const Color(0x921a1b20) : const Color(0x8effffff),
      depth,
    )!;
    final bottom = Color.lerp(
      surface.withValues(alpha: .88),
      labelVeil(dark),
      depth,
    )!;
    return BackdropFilter(
      filter: _frost,
      child: DecoratedBox(
        decoration: BoxDecoration(
          gradient: LinearGradient(
            begin: Alignment.topCenter,
            end: Alignment.bottomCenter,
            colors: [top, bottom],
            stops: const [.26, .63],
          ),
        ),
      ),
    );
  }
}

// The trailing cap elongates while the leading cap gathers. Keep the two
// radii inside the capsule, even in split screen. Also used by the shader.
BorderRadius liquidContour(Size size, double flow) {
  final r = size.shortestSide / 2;
  final room = size.width / 2 - r;
  final dx = (flow * r * .24).clamp(-room, room);
  return BorderRadius.horizontal(
    left: Radius.elliptical(r + dx, r),
    right: Radius.elliptical(r - dx, r),
  );
}

class GlassSelection extends StatefulWidget {
  const GlassSelection({
    super.key,
    required this.rect,
    required this.dark,
    required this.depth,
    required this.bend,
    required this.child,
    required this.solid,
    required this.labels,
  });

  final Rect rect;
  final Color solid;
  final Widget labels;
  final bool dark;
  final double depth, bend;
  final Widget Function(bool refractVectors) child;

  @override
  State<GlassSelection> createState() => _GlassSelectionState();
}

class _GlassSelectionState extends State<GlassSelection> {
  static const asset = 'shaders/dock_glass.frag';
  ui.FragmentShader? _shader;

  @override
  void initState() {
    super.initState();
    if (ui.ImageFilter.isShaderFilterSupported) _load();
  }

  Future<void> _load() async {
    try {
      final program = await ui.FragmentProgram.fromAsset(asset);
      if (!mounted) return;
      final shader = program.fragmentShader();
      setState(() => _shader = shader);
    } catch (error) {
      // The vector fallback remains interactive if a driver rejects the shader.
      debugPrint('Dock glass fallback: $error');
    }
  }

  @override
  void dispose() {
    _shader?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final rect = widget.rect;
    final depth = widget.depth;
    final shader = _shader;
    final radius = liquidContour(rect.size, widget.bend);
    final dark = widget.dark;
    final bend = widget.bend;
    final active = depth > .001;
    final tint = (dark ? const Color(0xffc3cfe3) : const Color(0xff63738c))
        .withValues(alpha: dark ? .096 : .061);
    return Stack(
      fit: StackFit.expand,
      children: [
        Positioned.fromRect(
          rect: rect,
          child: DecoratedBox(
            key: const ValueKey('selection-capsule'),
            decoration: BoxDecoration(
              borderRadius: radius,
              color: active
                  ? Color.alphaBlend(
                      widget.solid.withValues(alpha: 1 - depth),
                      tint,
                    )
                  : widget.solid,
              boxShadow: active
                  ? [
                      BoxShadow(
                        color: Colors.black.withValues(
                          alpha: depth * (dark ? .21 : .095),
                        ),
                        blurRadius: 2.5 + depth * 1.5,
                        blurStyle: BlurStyle.outer,
                      ),
                    ]
                  : null,
            ),
          ),
        ),
        if (active && shader != null)
          LayoutBuilder(
            builder: (context, bounds) {
              final extent = bounds.biggest;
              // Send the actual moving capsule in dock coordinates. The source
              // texture can be rounded to whole physical pixels by the backend.
              shader
                ..setFloat(2, rect.width / extent.width)
                ..setFloat(3, rect.height / extent.height)
                ..setFloat(4, depth)
                ..setFloat(5, bend)
                ..setFloat(6, rect.center.dx / extent.width)
                ..setFloat(7, rect.center.dy / extent.height)
                ..setFloat(8, dockRefractionBand)
                ..setFloat(9, dockRefractionTop)
                ..setFloat(10, dockRefractionSide);
              return ImageFiltered(
                imageFilter: ui.ImageFilter.shader(shader),
                // A single local surface gives the shader a stable sampling
                // origin. Its bounds must include the padding around the glyphs.
                child: ColoredBox(
                  color: dark
                      ? const Color(0x01000000)
                      : const Color(0x01ffffff),
                  child: Stack(
                    fit: StackFit.expand,
                    children: [widget.child(false), widget.labels],
                  ),
                ),
              );
            },
          )
        else ...[
          widget.child(true),
          widget.labels,
        ],
        if (active)
          Positioned.fromRect(
            rect: rect,
            child: ClipRRect(
              key: const ValueKey('interaction-lens'),
              borderRadius: radius,
              child: CustomPaint(
                foregroundPainter: _Bevel(dark, depth, bend),
                child: const SizedBox.expand(),
              ),
            ),
          ),
      ],
    );
  }
}

/// A restrained inner edge follows the curved surface. No luminous streak or
/// idle animation. The same contour is used on the non-Impeller path.
class _Bevel extends CustomPainter {
  const _Bevel(this.dark, this.depth, this.bend);
  final bool dark;
  final double depth, bend;

  @override
  void paint(Canvas canvas, Size size) {
    final box = Offset.zero & size;
    final shape = liquidContour(size, bend).toRRect(box);
    final top = Alignment(-.5 + bend * .48, -1);
    final bottom = Alignment(.4 + bend * .32, 1);
    final tint = dark ? const Color(0xffdce6fa) : const Color(0xff7e91ae);
    final brush = Paint()
      ..shader = LinearGradient(
        begin: top,
        end: bottom,
        colors: [
          Colors.white.withValues(alpha: depth * (dark ? .10 : .15)),
          tint.withValues(alpha: depth * (dark ? .025 : .018)),
          tint.withValues(alpha: depth * (dark ? .095 : .087)),
        ],
      ).createShader(box);
    canvas.drawRRect(shape, brush);

    // A single inset ring shares the exact outline of the clip. Stacking
    // offset strokes made a second, uneven white lip along the bottom.
    brush.shader = LinearGradient(
      begin: Alignment.topCenter,
      end: Alignment.bottomCenter,
      colors: [
        Colors.white.withValues(alpha: depth * (dark ? .27 : .51)),
        Colors.black.withValues(alpha: depth * (dark ? .18 : .11)),
        Colors.black.withValues(alpha: depth * (dark ? .19 : .12)),
      ],
      stops: const [0, .44, 1],
    ).createShader(box);
    canvas.drawDRRect(shape, shape.deflate(.86), brush);
  }

  @override
  bool shouldRepaint(_Bevel old) =>
      old.depth != depth || old.bend != bend || old.dark != dark;
}
