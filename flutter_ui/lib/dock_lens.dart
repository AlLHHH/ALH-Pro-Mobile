import 'dart:math' as math;
import 'dart:ui' as ui;
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart' show RenderRepaintBoundary;

/// Sample just the four stationary icons. One small alpha mask is reused for
/// every frame of a drag; the page and its scrolling content are never sampled.
class DockLens extends StatefulWidget {
  const DockLens({
    super.key,
    required this.child,
    required this.enabled,
    required this.bounds,
    required this.tint,
    required this.depth,
    required this.bend,
    required this.width,
  });
  final Widget child;
  final bool enabled;
  final Rect bounds;
  final Color tint;
  final double depth, bend, width;

  @override
  State<DockLens> createState() => _DockLensState();
}

typedef _Geometry = (double, double, double, bool);

class _DockLensState extends State<DockLens> {
  final _labels = GlobalKey();
  static Future<ui.FragmentProgram>? _program;
  ui.FragmentShader? _shader;
  ui.Image? _mask;
  _Geometry? _layout;

  void _disposeTexture() {
    _shader?.dispose();
    _shader = null;
    _mask?.dispose();
    _mask = null;
  }

  @override
  void dispose() {
    _disposeTexture();
    super.dispose();
  }

  Future<void> _prepare(_Geometry layout) async {
    ui.Image? mask;
    ui.FragmentShader? shader;
    try {
      final program = await (_program ??= ui.FragmentProgram.fromAsset(
        'shaders/dock_lens.frag',
      ));
      if (!mounted || _layout != layout) return;
      final layer = _labels.currentContext?.findRenderObject();
      if (layer is! RenderRepaintBoundary ||
          !layer.hasSize ||
          layer.size.isEmpty)
        return;
      mask = layer.toImageSync(pixelRatio: layout.$2);
      shader = program.fragmentShader()..setImageSampler(0, mask);
      _disposeTexture();
      _mask = mask;
      _shader = shader;
      if (widget.depth > 0) setState(() {});
    } catch (error) {
      shader?.dispose();
      mask?.dispose();
      // The native labels and solid selection pill also work without shaders.
      debugPrint('Dock lens unavailable: $error');
    }
  }

  @override
  Widget build(BuildContext context) {
    final layout = widget.enabled
        ? (
            widget.width,
            math.min(7.0, MediaQuery.devicePixelRatioOf(context) * 2.0),
            MediaQuery.textScalerOf(context).scale(11.5),
            MediaQuery.boldTextOf(context),
          )
        : null;
    if (layout != _layout) {
      _layout = layout;
      if (layout == null) {
        _disposeTexture();
      } else {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted && layout == _layout) _prepare(layout);
        });
      }
    }
    return CustomPaint(
      foregroundPainter: _shader != null && widget.depth > .001
          ? _Refraction(
              _shader!,
              widget,
              Theme.of(context).colorScheme.primary,
              layout!.$2,
              _mask!,
            )
          : null,
      child: RepaintBoundary(key: _labels, child: widget.child),
    );
  }
}

class _Refraction extends CustomPainter {
  const _Refraction(this.shader, this.lens, this.ink, this.density, this.mask);
  final double density;
  final ui.Image mask;
  final ui.FragmentShader shader;
  final DockLens lens;
  final Color ink;

  @override
  void paint(Canvas canvas, Size size) {
    final r = lens.bounds;
    final tint = lens.tint;
    shader
      ..setFloat(0, mask.width / density)
      ..setFloat(1, mask.height / density)
      ..setFloat(2, r.center.dx)
      ..setFloat(3, r.center.dy)
      ..setFloat(4, r.width / 2)
      ..setFloat(5, r.height / 2)
      ..setFloat(6, lens.depth)
      ..setFloat(7, lens.bend)
      ..setFloat(8, .5 / density)
      ..setFloat(9, tint.r)
      ..setFloat(10, tint.g)
      ..setFloat(11, tint.b)
      ..setFloat(12, ink.r)
      ..setFloat(13, ink.g)
      ..setFloat(14, ink.b);
    canvas.drawRRect(
      RRect.fromRectAndRadius(r, Radius.circular(r.height / 2)),
      Paint()..shader = shader,
    );
  }

  @override
  bool shouldRepaint(_Refraction old) =>
      shader != old.shader ||
      lens.bounds != old.lens.bounds ||
      lens.depth != old.lens.depth ||
      lens.bend != old.lens.bend ||
      density != old.density ||
      lens.tint != old.lens.tint ||
      ink != old.ink;
}
