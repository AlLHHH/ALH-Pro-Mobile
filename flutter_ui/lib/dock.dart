import 'dart:math' as math;
import 'package:flutter/material.dart';
import 'package:flutter/physics.dart'
    show SpringSimulation, SpringDescription, Tolerance;
import 'package:flutter/scheduler.dart' show Ticker;
import 'engine.dart';
import 'dock_lens.dart';
import 'dock_metrics.dart';
import 'kyant_dock.dart';
import 'dock_glass.dart';
import 'widgets.dart' show BounceMotion;

class Dock extends StatefulWidget {
  const Dock({
    super.key,
    required this.selected,
    required this.onSelect,
    this.glass = true,
    this.source,
  });
  final int selected;
  final bool glass;
  final DockSource? source;
  final ValueChanged<int> onSelect;
  @override
  State<Dock> createState() => _DockState();
}

// Filter signed speed in slots per second. A one-pixel reversal must unwind
// the old deformation before the other side stretches, even at 120 Hz.
double filterDockSpeed(double previous, double delta, double seconds) {
  final dt = seconds.clamp(.001, .05);
  final rate = delta / dt;
  final target = rate / math.sqrt(rate * rate + 20.25);
  return previous + (target - previous) * (1 - math.exp(-dt / .040));
}

class _DockState extends State<Dock> with TickerProviderStateMixin {
  static const height = DockMetrics.height, inset = DockMetrics.inset;
  static const minTapLift = .58;
  late final press = AnimationController(vsync: this);
  // Give the rim its own press response without moving the shadow or hit area.
  late final edge = AnimationController.unbounded(vsync: this);
  late final position = AnimationController.unbounded(
    vsync: this,
    value: widget.selected.toDouble(),
  );
  late final highlight = ValueNotifier<int>(widget.selected);
  static const stopped = (direction: 0.0, travel: 0.0);
  final speed = ValueNotifier(stopped);
  late final motion = Listenable.merge([position, press, speed, edge]);

  @override
  void initState() {
    super.initState();
    goal = widget.selected;
    press.addListener(() {
      // Even a tap that ends before the first vsync gets a single lift.
      if (pointer == null &&
          press.value >= minTapLift &&
          (press.status == AnimationStatus.forward || press.isCompleted)) {
        _release();
      }
    });
    press.addStatusListener((status) {
      if (status == AnimationStatus.dismissed) _stopFlow();
    });
    // Text changes only at a slot boundary, never on each frame of a drag.
    position.addListener(() {
      if ((position.value - highlight.value).abs() > .53 || !dragging) {
        highlight.value = position.value.round().clamp(0, titles.length - 1);
      }
    });
  }

  late final Ticker flow = createTicker(_advance);
  Duration _lastTime = Duration.zero;
  double _lastPlace = 0;
  bool still = false, dragging = false, glass = false, bounce = false;
  bool get animateGlass => glass && !still;
  int? pointer;
  Offset origin = Offset.zero;
  double step = 1, dragAnchor = 0;
  bool horizontalLocked = false;
  // 在 initState 捕获首次选中页，避免首次外部切页才延迟读取新值。
  late int goal;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    still = MediaQuery.disableAnimationsOf(context);
    _applyPreferences();
  }

  void _applyPreferences() {
    glass = widget.glass && !MediaQuery.highContrastOf(context);
    final wasBouncing = bounce;
    bounce = animateGlass && BounceMotion.of(context);
    if (!bounce) {
      edge.value = 0;
    } else if (!wasBouncing) {
      edge.value = press.value;
      if (press.isAnimating) _stretch(press.status == AnimationStatus.forward);
    }
    if (!animateGlass) {
      _stopFlow();
      press.value = 0;
    }
    if (still && pointer == null) position.value = goal.toDouble();
  }

  @override
  void didUpdateWidget(Dock old) {
    super.didUpdateWidget(old);
    if (widget.glass != old.glass) _applyPreferences();
    // Only a committed page change should retarget the capsule.
    if (widget.selected != old.selected &&
        pointer == null &&
        widget.selected != goal) {
      _travel(widget.selected);
    }
  }

  @override
  void dispose() {
    flow.dispose();
    speed.dispose();
    position.dispose();
    highlight.dispose();
    edge.dispose();
    press.dispose();
    super.dispose();
  }

  void _stopFlow() {
    flow.stop();
    speed.value = stopped;
  }

  void _track() {
    // 只在镜面抬起时追踪速度，回到静息立即停表。
    if (!animateGlass ||
        flow.isActive ||
        (pointer == null && press.isDismissed && !press.isAnimating)) {
      return;
    }
    // Ticker's first callback has zero elapsed time. Use one refresh period
    // for the displacement already delivered before that first vsync.
    final hz = View.of(context).display.refreshRate;
    _lastTime = Duration(microseconds: -(1e6 / (hz >= 1 ? hz : 60)).round());
    _lastPlace = position.value;
    flow.start();
  }

  void _advance(Duration time) {
    final dt = (time - _lastTime).inMicroseconds / 1e6;
    if (dt <= 0) return;
    // The snap to a slot should not stretch the lens a second time.
    final delta = dragging ? position.value - _lastPlace : 0.0;
    _lastPlace = position.value;
    _lastTime = time;
    // A reversal changes the leading edge without briefly collapsing the
    // lens. Its stretch follows distance, independently of signed motion.
    final direction = filterDockSpeed(speed.value.direction, delta, dt);
    final travel = filterDockSpeed(speed.value.travel, delta.abs(), dt);
    if (delta.abs() < .0001 && travel < .004) {
      _stopFlow();
    } else {
      speed.value = (direction: direction, travel: travel);
    }
  }

  double _slot(double x) =>
      ((x - inset) / step - .5).clamp(0.0, titles.length - 1.0);

  // 页面左右滑动或无障碍切页也让镜面短暂抬起。新按压会接管同一控制器。
  void _travel(int to) {
    if (animateGlass && pointer == null && (to - position.value).abs() > .01) {
      _lift();
    }
    _move(to);
  }

  void _move(int to, {bool snap = false}) {
    if (goal == to && position.isAnimating) return;
    goal = to;
    final distance = (position.value - to).abs();
    if (still || distance < .001) {
      position.value = to.toDouble();
      return;
    }
    // Carry a forward swipe into the snap. If the nearest slot is behind
    // the finger, ease into the reversal instead of immediately snapping back.
    final toward = ((to - position.value).sign * speed.value.direction).clamp(
      0.0,
      1.0,
    );
    position.animateTo(
      to.toDouble(),
      duration: Duration(
        milliseconds: snap
            ? (118 + 52 * distance).round().clamp(118, 144)
            : (188 + 32 * distance).round().clamp(190, 280),
      ),
      curve: snap
          ? Cubic(.30, .36 * toward, .34, 1)
          : const Cubic(.23, .42, .25, 1),
    );
  }

  void _down(PointerDownEvent e) {
    if (pointer != null || (e.buttons != 0 && e.buttons & 1 == 0)) return;
    if (!step.isFinite || step <= 0 || !e.localPosition.isFinite) return;
    pointer = e.pointer;
    origin = e.localPosition;
    dragging = false;
    horizontalLocked = false;
    final target = _slot(origin.dx).round();
    final center = inset + (position.value + .5) * step;
    if (position.isAnimating && (origin.dx - center).abs() <= step / 2) {
      // A second touch can catch a travelling lens between two tabs.
      position.stop();
      dragAnchor = position.value;
      goal = target;
    } else {
      dragAnchor = target.toDouble();
      _move(target);
    }
    if (animateGlass) {
      _lift();
      if (speed.value != stopped) _track();
    }
  }

  void _drag(PointerEvent e) {
    if (!mounted || e.pointer != pointer) return;
    if (step <= 0 || !step.isFinite || !e.localPosition.isFinite) {
      _end(cancel: true);
      return;
    }
    final delta = e.localPosition - origin;
    if (!horizontalLocked) {
      final dx = delta.dx.abs(), dy = delta.dy.abs();
      if (dy > 11 && dy > dx) {
        _end(cancel: true);
        return;
      }
      // Preview the displacement immediately, while vertical scrolling can
      // still cancel a tentative horizontal move.
      if (!dragging && (dx < .5 || dx < dy)) return;
      horizontalLocked = dx >= 6 && dx >= dy;
    }
    if (!dragging) {
      position.stop();
      dragging = true;
    }
    // Absolute displacement preserves the original grip even on reversal.
    // Only filter tiny tremors at a resting slot. Speed affects shape alone.
    final to = (dragAnchor + delta.dx / step).clamp(0.0, titles.length - 1.0);
    if (to == position.value) return;
    if (e is PointerMoveEvent &&
        (position.value - position.value.roundToDouble()).abs() < 1e-6 &&
        (to - position.value).abs() * step < .5)
      return;
    _track();
    position.value = to;
  }

  void _end({bool cancel = false}) {
    if (!mounted) return;
    cancel = cancel || step <= 0;
    final index = cancel
        ? widget.selected
        : dragging
        ? position.value.round()
        : goal;
    final snap = dragging && !cancel;
    // Freeze the last drag speed so a flick carries its stretch into release.
    flow.stop();
    pointer = null;
    dragging = false;
    _move(index, snap: snap);
    if (animateGlass && (cancel || press.value >= minTapLift)) _release();
    if (!cancel) widget.onSelect(index);
  }

  // Critical damping keeps the lift, shadow and refraction in phase.
  // Retarget with the current velocity, including on a mid-return re-press.
  SpringSimulation _spring(double target, double rate) => SpringSimulation(
    SpringDescription(mass: 1, stiffness: rate * rate, damping: 2 * rate),
    press.value,
    target,
    press.velocity,
    tolerance: const Tolerance(distance: .002, velocity: .065),
    snapToEnd: true,
  );

  void _stretch(bool lifting) {
    if (!bounce) return;
    // Keep the springy press. On release, match the lift's critically damped
    // return, retaining velocity across short taps and mid-return re-grabs.
    final rate = lifting ? 43.0 : 22.5;
    edge.animateWith(
      SpringSimulation(
        SpringDescription.withDampingRatio(
          mass: 1,
          stiffness: rate * rate,
          ratio: lifting ? .43 : 1.0,
        ),
        edge.value,
        lifting ? 1 : 0,
        edge.velocity,
        tolerance: const Tolerance(distance: .002, velocity: .065),
        snapToEnd: true,
      ),
    );
  }

  void _lift() {
    _stretch(true);
    press.animateWith(_spring(1, 36));
  }

  void _release() {
    _stretch(false);
    press.animateBackWith(_spring(0, 21));
  }

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final dark = colors.brightness == Brightness.dark;
    final surface = dark ? const Color(0xff222328) : const Color(0xfffdfdfe);
    final solid = dark ? const Color(0xff383a40) : const Color(0xffe8eaee);
    final secondary = glass
        ? DockSurface.secondaryInk(dark)
        : colors.onSurfaceVariant;
    final radius = BorderRadius.circular(height / 2);
    return SizedBox(
      height: height,
      child: RepaintBoundary(
        child: LayoutBuilder(
          builder: (ctx, box) {
            final width = box.maxWidth;
            final visible =
                width.isFinite && width > 2 * inset + titles.length * 2;
            step = visible ? (width - 2 * inset) / titles.length : 0;
            Widget row(Widget Function(int) tab) => Padding(
              padding: const EdgeInsets.symmetric(horizontal: inset),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  for (int i = 0; i < titles.length; i++)
                    Expanded(child: tab(i)),
                ],
              ),
            );
            // 宽度暂时归零时继续接收原指针的抬起或取消，避免下次触摸被锁住。
            Widget listen({required Widget child}) => Listener(
              behavior: HitTestBehavior.opaque,
              onPointerDown: _down,
              onPointerMove: _drag,
              onPointerUp: (e) {
                // A coalesced up event can carry the last part of the swipe.
                _drag(e);
                if (pointer == e.pointer) _end();
              },
              onPointerCancel: (e) {
                if (pointer == e.pointer) _end(cancel: true);
              },
              child: child,
            );
            if (!visible) return listen(child: const SizedBox.shrink());
            return listen(
              child: DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: radius,
                  boxShadow: glass
                      ? null
                      : [
                          BoxShadow(
                            color: Colors.black.withValues(
                              alpha: dark ? .20 : .105,
                            ),
                            blurRadius: 15,
                            spreadRadius: -2,
                            offset: const Offset(0, 5),
                          ),
                        ],
                ),
                child: Stack(
                  clipBehavior: Clip.none,
                  fit: StackFit.expand,
                  children: [
                    if (!glass)
                      ClipRRect(
                        borderRadius: radius,
                        child: ColoredBox(color: surface),
                      ),
                    ExcludeSemantics(
                      child: AnimatedBuilder(
                        animation: motion,
                        // 图标进入折射层，文字与命中区域始终固定。
                        child: ValueListenableBuilder<int>(
                          valueListenable: highlight,
                          builder: (_, slot, _) => row(
                            (i) => Padding(
                              padding: const EdgeInsets.only(
                                top: 2 * DockMetrics.labelY,
                              ),
                              child: Center(
                                child: FittedBox(
                                  fit: BoxFit.scaleDown,
                                  child: Text(
                                    titles[i],
                                    maxLines: 1,
                                    style: TextStyle(
                                      fontSize: DockMetrics.fontSize,
                                      fontWeight: slot == i || !glass
                                          ? FontWeight.w600
                                          : FontWeight.w500,
                                      color: slot == i
                                          ? (glass
                                                ? DockSurface.accentLabel(dark)
                                                : colors.primary)
                                          : secondary,
                                    ),
                                  ),
                                ),
                              ),
                            ),
                          ),
                        ),
                        builder: (ctx, labels) {
                          final depth = glass ? press.value : 0.0;
                          final center = inset + (position.value + .5) * step;
                          final bend = speed.value.direction * depth;
                          final travel = speed.value.travel;
                          final lift = DockMetrics.lift * depth;
                          // The horizontal spring carries both the press and
                          // the flick. The centre still follows the finger 1:1.
                          final expansion = bounce
                              ? edge.value.clamp(0.0, 1.26)
                              : depth;
                          final stretch =
                              DockMetrics.lift / DockMetrics.lensHeight +
                              (bounce ? .19 : .13) * travel;
                          final w = math.min(
                            math.max(1.0, step * (1 + stretch * expansion)),
                            2 * (math.min(center, width - center) + 10 * depth),
                          );
                          final h =
                              DockMetrics.lensHeight +
                              lift -
                              travel * depth * (bounce ? 8.0 : 7.0);
                          final rect = Rect.fromCenter(
                            center: Offset(center, height / 2),
                            width: w,
                            height: h,
                          );
                          Widget symbols(bool refractVectors) => DockLens(
                            count: titles.length,
                            position: position.value,
                            size: rect.size,
                            depth: depth,
                            bend: bend,
                            inset: inset,
                            step: step,
                            refractVectors: refractVectors,
                            secondary: secondary,
                            glass: glass,
                            accent: glass
                                ? DockSurface.accent(dark)
                                : colors.primary,
                          );
                          if (glass && still) {
                            // 削弱动画时保留相同的镜面和轮廓，不启动实时滤镜。
                            return DockSurface(
                              dark: dark,
                              depth: 0,
                              blur: false,
                              child: Stack(
                                fit: StackFit.expand,
                                children: [
                                  DockCapsule(rect: rect, dark: dark),
                                  symbols(false),
                                  labels!,
                                ],
                              ),
                            );
                          }
                          if (glass) {
                            final fallback = GlassSelection(
                              rect: rect,
                              dark: dark,
                              depth: depth,
                              bend: bend,
                              extent: Size(width, box.maxHeight),
                              labels: labels!,
                              child: symbols,
                            );
                            final source = widget.source;
                            if (source == null || !KyantDock.supportedPlatform)
                              return fallback;
                            final ratio = MediaQuery.devicePixelRatioOf(ctx);
                            return KyantDock(
                              key: ValueKey((width, box.maxHeight, ratio)),
                              source: source,
                              extent: Size(width, box.maxHeight),
                              pixelRatio: ratio,
                              rect: rect,
                              pressure: depth,
                              bend: bounce ? bend : 0,
                              dark: dark,
                              fallback: fallback,
                              labels: labels,
                            );
                          }
                          return Stack(
                            fit: StackFit.expand,
                            children: [
                              Positioned.fromRect(
                                rect: rect,
                                child: DecoratedBox(
                                  key: const ValueKey('selection-capsule'),
                                  decoration: BoxDecoration(
                                    borderRadius: radius,
                                    color: solid,
                                  ),
                                ),
                              ),
                              symbols(false),
                              labels!,
                            ],
                          );
                        },
                      ),
                    ),
                    row(
                      (i) => Semantics(
                        label: titles[i],
                        button: true,
                        selected: i == widget.selected,
                        onTap: () {
                          _travel(i);
                          widget.onSelect(i);
                        },
                        child: const SizedBox.expand(),
                      ),
                    ),
                  ],
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}
