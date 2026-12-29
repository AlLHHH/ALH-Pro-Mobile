import 'dart:ui' as ui;
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'dock_metrics.dart';

// 动态折射只作用于图标。静止、拖动与低动效模式共用同一片镜面。
const dockRefractionBand = .84;
const dockBlurSigma = 8.0;
const dockGlassIor = 1.34;
const dockGlassThickness = .39;
const dockDispersion = .072;
const dockLensBlur = .075;

/// 底座只在胶囊内模糊一次，支持运行时滤镜时，再折射已经模糊的像素。
class DockSurface extends StatelessWidget {
  const DockSurface({
    super.key,
    required this.dark,
    required this.depth,
    this.blur = true,
    this.refraction,
    required this.child,
  });
  final bool dark, blur;
  final ui.ImageFilter Function(Rect, Size)? refraction;
  final double depth;
  final Widget child;

  static Color labelVeil(bool dark) =>
      dark ? const Color(0xc9121212) : const Color(0xc9fafafa);

  static Color secondaryInk(bool dark) =>
      dark ? const Color(0xfffafafa) : const Color(0xff131416);

  static Color accent(bool dark) =>
      dark ? const Color(0xff0091ff) : const Color(0xff0088ff);

  // 小字号用同色相、对比度更高的蓝色。
  static Color accentLabel(bool dark) =>
      dark ? const Color(0xffb6dfff) : const Color(0xff003b86);

  static final _frost = ui.ImageFilter.blur(
    sigmaX: dockBlurSigma,
    sigmaY: dockBlurSigma,
    tileMode: ui.TileMode.clamp,
  );

  @override
  Widget build(BuildContext context) {
    final radius = BorderRadius.circular(DockMetrics.height / 2);
    final tray = _GlassFace(
      dark: dark,
      depth: depth,
      tray: true,
      child: CustomPaint(
        key: const ValueKey('dock-veil'),
        painter: DockVeil(dark, depth),
      ),
    );
    return Stack(
      fit: StackFit.expand,
      clipBehavior: Clip.none,
      children: [
        // 只有底座裁切模糊区域。把按压镜面留在外层，边缘才能完整浮出。
        LayoutBuilder(
          builder: (_, box) => Transform.scale(
            scale: DockMetrics.trayScale(box.maxWidth, depth),
            child: DecoratedBox(
              decoration: BoxDecoration(
                borderRadius: radius,
                boxShadow: [
                  BoxShadow(
                    color: Colors.black.withValues(alpha: dark ? .27 : .125),
                    blurRadius: 14,
                    blurStyle: BlurStyle.outer,
                  ),
                ],
              ),
              child: ClipRRect(
                borderRadius: radius,
                child: blur
                    ? Stack(
                        fit: StackFit.expand,
                        children: [
                          // 合并滤镜时部分 GLES 设备会丢失模糊或扩大取样区域。
                          // 在同一圆角内依次绘制，保证第二次采样只读到已磨砂的背景。
                          BackdropFilter(
                            filter: _frost,
                            child: const SizedBox.expand(),
                          ),
                          if (refraction case final lens?)
                            _DockBackdrop(filter: lens, child: tray)
                          else
                            tray,
                        ],
                      )
                    : ColoredBox(
                        color: dark
                            ? const Color(0xff191b20)
                            : const Color(0xfffcfcfd),
                        child: tray,
                      ),
              ),
            ),
          ),
        ),
        child,
      ],
    );
  }
}

// BackdropFilter 取得的是窗口纹理，ImageFiltered 取得的是局部图标纹理。
// 在 paint 阶段计算全局矩形，包含安全区、居中、横竖屏和按压缩放。
class _DockBackdrop extends SingleChildRenderObjectWidget {
  const _DockBackdrop({required this.filter, required super.child});
  final ui.ImageFilter Function(Rect, Size) filter;

  @override
  _RenderDockBackdrop createRenderObject(BuildContext context) =>
      _RenderDockBackdrop(filter, MediaQuery.sizeOf(context));

  @override
  void updateRenderObject(
    BuildContext context,
    _RenderDockBackdrop renderObject,
  ) {
    renderObject
      ..filter = filter
      ..viewport = MediaQuery.sizeOf(context)
      ..markNeedsPaint();
  }
}

class _RenderDockBackdrop extends RenderProxyBox {
  _RenderDockBackdrop(this.filter, this.viewport);
  ui.ImageFilter Function(Rect, Size) filter;
  Size viewport;

  @override
  bool get alwaysNeedsCompositing => true;

  @override
  void paint(PaintingContext context, Offset offset) {
    final rect = MatrixUtils.transformRect(
      getTransformTo(null),
      Offset.zero & size,
    );
    if (rect.isEmpty || !rect.isFinite || viewport.isEmpty) {
      layer = null;
      super.paint(context, offset);
      return;
    }
    final lens = (layer as BackdropFilterLayer?) ?? BackdropFilterLayer();
    lens.filter = filter(rect, viewport);
    layer = lens;
    context.pushLayer(lens, super.paint, offset);
  }
}

BorderRadius liquidContour(Size size, double flow) {
  final r = size.shortestSide / 2;
  final room = size.width / 2 - r;
  final dx = (flow * r * .24).clamp(-room, room);
  return BorderRadius.horizontal(
    left: Radius.elliptical(r + dx, r),
    right: Radius.elliptical(r - dx, r),
  );
}

// 0、1 和采样器 0 属于引擎。测试画笔也使用同一套几何和光学参数。
void configureDockGlass(
  ui.FragmentShader shader,
  Rect rect,
  Size extent,
  double depth,
  double bend, {
  bool backdrop = false,
}) {
  shader
    ..setFloat(2, rect.width / extent.width)
    ..setFloat(3, rect.height / extent.height)
    ..setFloat(4, depth)
    ..setFloat(5, bend)
    ..setFloat(6, rect.center.dx / extent.width)
    ..setFloat(7, rect.center.dy / extent.height)
    ..setFloat(8, backdrop ? .75 : dockRefractionBand)
    ..setFloat(9, dockGlassIor)
    ..setFloat(10, backdrop ? 1.45 : dockGlassThickness)
    ..setFloat(11, backdrop ? 0 : dockDispersion)
    ..setFloat(12, backdrop ? 0 : dockLensBlur);
}

class GlassSelection extends StatefulWidget {
  const GlassSelection({
    super.key,
    required this.rect,
    required this.extent,
    required this.dark,
    required this.depth,
    required this.bend,
    required this.child,
    required this.labels,
  });

  final Rect rect;
  final Size extent;
  final Widget labels;
  final bool dark;
  final double depth, bend;
  final Widget Function(bool refractVectors) child;

  @override
  State<GlassSelection> createState() => _GlassSelectionState();
}

class _GlassSelectionState extends State<GlassSelection> {
  ui.FragmentShader? _shader, _trayShader;

  @override
  void initState() {
    super.initState();
    if (ui.ImageFilter.isShaderFilterSupported) _load();
  }

  Future<void> _load() async {
    ui.FragmentShader? shader, tray;
    try {
      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_glass.frag',
      );
      if (!mounted) return;
      shader = program.fragmentShader();
      ui.ImageFilter.shader(shader);
      // 底座和前景分开绑定，拖动时不能把选中项的位置写进背景滤镜。
      tray = program.fragmentShader();
      ui.ImageFilter.shader(tray);
    } catch (error) {
      shader?.dispose();
      tray?.dispose();
      debugPrint('底栏使用矢量玻璃回退：$error');
      return;
    }
    setState(() {
      _shader = shader;
      _trayShader = tray;
    });
  }

  @override
  void dispose() {
    _shader?.dispose();
    _trayShader?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final rect = widget.rect;
    final extent = widget.extent;
    if (!extent.isFinite || extent.isEmpty) return const SizedBox.shrink();
    final depth = widget.depth;
    final shader = _shader;
    final tray = _trayShader;
    final dark = widget.dark;
    final bend = widget.bend;
    final active = depth > .001;
    final filter = active ? shader : null;
    if (filter != null) {
      configureDockGlass(filter, rect, extent, depth, bend);
    }

    return DockSurface(
      dark: dark,
      depth: depth,
      refraction: tray == null
          ? null
          : (bounds, viewport) {
              configureDockGlass(tray, bounds, viewport, 1, 0, backdrop: true);
              return ui.ImageFilter.shader(tray);
            },
      child: Stack(
        clipBehavior: Clip.none,
        fit: StackFit.expand,
        children: [
          DockCapsule(rect: rect, dark: dark, depth: depth, bend: bend),
          if (filter != null)
            // 微透明底色固定离屏纹理的尺寸，避免随图标覆盖范围漂移。
            ImageFiltered(
              imageFilter: ui.ImageFilter.shader(filter),
              child: ColoredBox(
                color: dark ? const Color(0x01000000) : const Color(0x01ffffff),
                child: widget.child(false),
              ),
            )
          else
            widget.child(active),
          widget.labels,
        ],
      ),
    );
  }
}

/// 上半部透出页面色彩，字行所在区域加深遮罩，保证滚动时依旧可读。
class DockVeil extends CustomPainter {
  const DockVeil(this.dark, this.depth);
  final bool dark;
  final double depth;

  LinearGradient get gradient {
    final surface = dark ? const Color(0xff121212) : const Color(0xfffafafa);
    return LinearGradient(
      begin: Alignment.topCenter,
      end: Alignment.bottomCenter,
      stops: const [.19, .59],
      colors: [
        surface.withValues(alpha: .46 - .10 * depth),
        Color.lerp(
          surface.withValues(alpha: .88),
          DockSurface.labelVeil(dark),
          depth,
        )!,
      ],
    );
  }

  @override
  void paint(Canvas canvas, Size size) {
    final bounds = Offset.zero & size;
    canvas.drawRect(bounds, Paint()..shader = gradient.createShader(bounds));
  }

  @override
  bool shouldRepaint(DockVeil old) => old.dark != dark || old.depth != depth;
}

class DockCapsule extends StatelessWidget {
  const DockCapsule({
    super.key,
    required this.rect,
    required this.dark,
    this.depth = 0,
    this.bend = 0,
  });

  final Rect rect;
  final bool dark;
  final double depth, bend;

  static Color tint(bool dark, double depth) => Color.lerp(
    (dark ? Colors.white : Colors.black).withValues(alpha: .10),
    const Color(0x08000000),
    depth,
  )!;

  static double shadowOpacity(double depth) => depth * depth * (3 - 2 * depth);

  @override
  Widget build(BuildContext context) {
    final active = depth > .001;
    return Positioned.fromRect(
      rect: rect,
      child: DecoratedBox(
        key: const ValueKey('selection-capsule'),
        decoration: BoxDecoration(
          borderRadius: liquidContour(rect.size, bend),
          color: tint(dark, depth),
          boxShadow: active
              ? [
                  BoxShadow(
                    color: Colors.black.withValues(
                      alpha: shadowOpacity(depth) * (dark ? .21 : .13),
                    ),
                    blurRadius: 8,
                    blurStyle: BlurStyle.outer,
                  ),
                ]
              : null,
        ),
        child: _GlassFace(dark: dark, depth: depth, bend: bend),
      ),
    );
  }
}

class _GlassFace extends StatefulWidget {
  const _GlassFace({
    required this.dark,
    required this.depth,
    this.tray = false,
    this.bend = 0,
    this.child,
  });

  final bool dark, tray;
  final double depth, bend;
  final Widget? child;

  @override
  State<_GlassFace> createState() => _GlassFaceState();
}

class _GlassFaceState extends State<_GlassFace> {
  ui.FragmentShader? _surface;

  @override
  void initState() {
    super.initState();
    _loadSurface();
  }

  Future<void> _loadSurface() async {
    try {
      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_surface.frag',
      );
      if (!mounted) return;
      setState(() => _surface = program.fragmentShader());
    } catch (error) {
      debugPrint('镜面使用渐变回退：$error');
    }
  }

  @override
  void dispose() {
    _surface?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final _GlassFace(:dark, :depth, :bend, :tray) = widget;
    return CustomPaint(
      key: ValueKey(
        tray
            ? 'dock-tray'
            : depth > .001
            ? 'interaction-lens'
            : 'rest-lens',
      ),
      foregroundPainter: DockReflection(
        dark,
        depth,
        bend,
        _surface,
        tray: tray,
      ),
      child: widget.child,
    );
  }
}

class DockReflection extends CustomPainter {
  const DockReflection(
    this.dark,
    this.depth,
    this.bend,
    this.surface, {
    this.tray = false,
  });
  final bool dark, tray;
  final double depth, bend;
  final ui.FragmentShader? surface;

  @override
  void paint(Canvas canvas, Size size) {
    if (size.shortestSide < 3) return;
    final bounds = Offset.zero & size;
    final shape = liquidContour(size, bend).toRRect(bounds);
    final shader = surface;
    if (shader != null) {
      shader
        ..setFloat(0, size.width)
        ..setFloat(1, size.height)
        ..setFloat(2, bend)
        ..setFloat(3, depth)
        ..setFloat(4, dark ? 1 : 0)
        ..setFloat(5, tray ? 1 : 0);
      canvas.drawRRect(shape, Paint()..shader = shader);
      return;
    }

    // 加载期间和老引擎上保持一致的轮廓与中性底色。
    final tint = dark ? Colors.white : const Color(0xff1d2430);
    final lift = DockCapsule.shadowOpacity(depth);
    final strength = tray ? .75 - .20 * lift : .33 + .67 * lift;
    canvas.drawRRect(
      shape,
      Paint()
        ..shader = LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [
            Colors.white.withValues(alpha: strength * (dark ? .018 : .04)),
            tint.withValues(alpha: 0),
            tint.withValues(alpha: .012 * strength),
          ],
        ).createShader(bounds),
    );
    canvas.drawDRRect(
      shape,
      shape.deflate(.68),
      Paint()
        ..shader = LinearGradient(
          begin: Alignment(.10 * bend, -1),
          end: Alignment.bottomCenter,
          colors: [
            Colors.white.withValues(alpha: strength * (dark ? .24 : .54)),
            tint.withValues(alpha: .025 * strength),
            tint.withValues(alpha: .015 * strength),
          ],
          stops: const [0, .42, 1],
        ).createShader(bounds),
    );
  }

  @override
  bool shouldRepaint(DockReflection old) =>
      old.depth != depth ||
      old.bend != bend ||
      old.dark != dark ||
      old.tray != tray ||
      old.surface != surface;
}
