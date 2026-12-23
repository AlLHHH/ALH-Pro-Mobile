import 'dart:math' as math;
import 'package:flutter/material.dart';
import 'package:flutter/physics.dart'
    show SpringSimulation, SpringDescription, Tolerance;
import 'package:flutter/scheduler.dart' show Ticker;
import 'engine.dart';
import 'dock_lens.dart';
import 'dock_glass.dart';
import 'widgets.dart' show settleCurve;

class Dock extends StatefulWidget {
  const Dock({
    super.key,
    required this.selected,
    required this.onSelect,
    this.glass = true,
  });
  final int selected;
  final bool glass;
  final ValueChanged<int> onSelect;
  @override
  State<Dock> createState() => _DockState();
}

// Filter signed speed in slots per second. A one-pixel reversal must unwind
// the old deformation before the other side stretches, even at 120 Hz.
double filterDockSpeed(double previous, double delta, double seconds) {
  final dt = seconds.clamp(.001, .05);
  final rate = delta / dt;
  final target = rate / math.sqrt(rate * rate + 25);
  return previous + (target - previous) * (1 - math.exp(-dt / .052));
}

class _DockState extends State<Dock> with TickerProviderStateMixin {
  static const height = 64.0, inset = 5.0;
  late final press = AnimationController(vsync: this);
  late final recoil = AnimationController.unbounded(vsync: this);
  late final position = AnimationController.unbounded(
    vsync: this,
    value: widget.selected.toDouble(),
  );
  late final highlight = ValueNotifier<int>(widget.selected);
  final speed = ValueNotifier<double>(0);

  @override
  void initState() {
    super.initState();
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
  bool still = false, dragging = false, glass = false;
  int? pointer;
  Offset origin = Offset.zero;
  double step = 1, grip = 0;
  late int goal = widget.selected;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    still = MediaQuery.disableAnimationsOf(context);
    _applyPreferences();
  }

  void _applyPreferences() {
    glass = widget.glass && !still && !MediaQuery.highContrastOf(context);
    if (!glass) {
      flow.stop();
      speed.value = 0;
      recoil.value = 0;
    }
    if (still) {
      press.value = 0;
      if (pointer == null) position.value = goal.toDouble();
    }
  }

  @override
  void didUpdateWidget(Dock old) {
    super.didUpdateWidget(old);
    if (widget.glass != old.glass) _applyPreferences();
    // Only a committed page change should retarget the capsule.
    if (widget.selected != old.selected &&
        pointer == null &&
        widget.selected != goal) {
      _move(widget.selected);
    }
  }

  @override
  void dispose() {
    flow.dispose();
    speed.dispose();
    position.dispose();
    highlight.dispose();
    press.dispose();
    recoil.dispose();
    super.dispose();
  }

  void _track() {
    if (!glass || flow.isActive) return;
    _lastTime = Duration.zero;
    _lastPlace = position.value;
    flow.start();
  }

  void _advance(Duration time) {
    final dt = (time - _lastTime).inMicroseconds / 1e6;
    if (dt <= 0) return;
    final delta = position.value - _lastPlace;
    _lastPlace = position.value;
    _lastTime = time;
    final value = filterDockSpeed(speed.value, delta, dt);
    if (!position.isAnimating && delta.abs() < .0001 && value.abs() < .004) {
      speed.value = 0;
      flow.stop();
    } else {
      speed.value = value;
    }
  }

  double _slot(double x) =>
      ((x - inset) / step - .5).clamp(0.0, titles.length - 1.0);

  void _move(int to) {
    if (goal == to && position.isAnimating) return;
    goal = to;
    final distance = (position.value - to).abs();
    if (still || distance < .001) {
      position.value = to.toDouble();
      return;
    }
    _track();
    position.animateTo(
      to.toDouble(),
      duration: Duration(
        milliseconds: (188 + 32 * distance).round().clamp(190, 280),
      ),
      curve: settleCurve,
    );
  }

  void _down(PointerDownEvent e) {
    if (pointer != null || (e.buttons != 0 && e.buttons & 1 == 0)) return;
    if (!step.isFinite || step <= 0) return;
    pointer = e.pointer;
    origin = e.localPosition;
    if (recoil.isAnimating) {
      recoil.animateTo(
        0,
        duration: const Duration(milliseconds: 72),
        curve: Curves.easeOut,
      );
    }
    dragging = false;
    final initial = _slot(origin.dx);
    // Preserve where the finger grabbed the capsule, including off-centre presses.
    grip = initial - initial.round();
    _move(initial.round());
    if (!still)
      press.animateTo(
        1,
        duration: const Duration(milliseconds: 162),
        curve: settleCurve,
      );
  }

  void _drag(PointerMoveEvent e) {
    if (e.pointer != pointer) return;
    if (step <= 0 || !step.isFinite) return;
    final delta = e.localPosition - origin;
    if (!dragging) {
      if (delta.dy.abs() > 11 && delta.dy.abs() > delta.dx.abs()) {
        _end(cancel: true);
        return;
      }
      if (delta.dx.abs() < 6 || delta.dx.abs() < delta.dy.abs()) return;
      dragging = true;
    }
    final raw = (origin.dx - inset) / step - .5;
    final start = raw.clamp(0.0, titles.length - 1.0) - grip;
    final to = (start + delta.dx / step).clamp(0.0, titles.length - 1.0);
    final error = (to - position.value) * step;
    if (error.abs() < .65) return;
    _track();
    // Ignore subpixel pointer noise without adding latency to deliberate drags.
    position.value += (to - position.value) * (error.abs() / 3).clamp(0.0, 1.0);
  }

  void _end({bool cancel = false}) {
    final index = cancel
        ? widget.selected
        : dragging
        ? position.value.round()
        : goal;
    // Apply the spring to the shape only. The centre and hit targets never
    // overshoot a slot, even if the previous drag is interrupted.
    if (glass && dragging && !cancel) {
      recoil.animateWith(
        SpringSimulation(
          const SpringDescription(mass: 1, stiffness: 470, damping: 19),
          recoil.value,
          0,
          19 + 13 * speed.value.abs(),
          tolerance: const Tolerance(distance: .012, velocity: .24),
          snapToEnd: true,
        ),
      );
    }
    pointer = null;
    dragging = false;
    _move(index);
    if (!still) {
      // A short tap and a long press share the same continuous envelope.
      // Re-pressing cancels the old controller future and never resets to zero.
      if (cancel || press.value >= .72) {
        _release();
      } else {
        press
            .animateTo(
              .72,
              duration: const Duration(milliseconds: 96),
              curve: settleCurve,
            )
            .then<void>((_) => _release());
      }
    }
    if (!cancel) widget.onSelect(index);
  }

  void _release() {
    if (mounted && pointer == null) {
      press.animateBack(
        0,
        duration: const Duration(milliseconds: 276),
        curve: const Cubic(.3, .03, .25, 1),
      );
    }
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
            if (!width.isFinite || width <= 2 * inset + titles.length * 2)
              return const SizedBox.shrink();
            step = (width - 2 * inset) / titles.length;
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
            return Listener(
              behavior: HitTestBehavior.opaque,
              onPointerDown: _down,
              onPointerMove: _drag,
              onPointerUp: (e) {
                if (pointer == e.pointer) _end();
              },
              onPointerCancel: (e) {
                if (pointer == e.pointer) _end(cancel: true);
              },
              child: DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: radius,
                  boxShadow: [
                    BoxShadow(
                      color: Colors.black.withValues(alpha: dark ? .20 : .105),
                      blurRadius: 15,
                      spreadRadius: -2,
                      offset: const Offset(0, 5),
                    ),
                  ],
                ),
                // Only the frosted backdrop requires the outer clip. The
                // moving capsule needs room for its soft, concentric shadow.
                child: Stack(
                  clipBehavior: Clip.none,
                  fit: StackFit.expand,
                  children: [
                    ClipRRect(
                      borderRadius: radius,
                      child: glass
                          ? AnimatedBuilder(
                              animation: press,
                              builder: (_, _) => DockSurface(
                                dark: dark,
                                depth: press.value,
                                surface: surface,
                              ),
                            )
                          : ColoredBox(color: surface),
                    ),
                    ExcludeSemantics(
                      child: AnimatedBuilder(
                        animation: Listenable.merge([
                          position,
                          press,
                          speed,
                          recoil,
                        ]),
                        // Lay out native labels once and paint them under the
                        // lens. Hit targets stay in the fixed semantics row.
                        child: ValueListenableBuilder<int>(
                          valueListenable: highlight,
                          builder: (_, slot, _) => row(
                            (i) => Padding(
                              padding: const EdgeInsets.only(top: 28),
                              child: Center(
                                child: FittedBox(
                                  fit: BoxFit.scaleDown,
                                  child: Text(
                                    titles[i],
                                    maxLines: 1,
                                    style: TextStyle(
                                      fontSize: 11.5,
                                      fontWeight: FontWeight.w600,
                                      color: slot == i
                                          ? colors.primary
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
                          final bend = speed.value * depth;
                          final travel = bend.abs();
                          final pulse = glass ? recoil.value : 0.0;
                          final w = math.min(
                            math.max(
                              1.0,
                              step - 2 + depth * 3 + travel * 24 - pulse * 10,
                            ),
                            2.0 * math.min(center - 1.5, width - center - 1.5),
                          );
                          final h =
                              height -
                              2 * inset +
                              depth * 2.5 -
                              travel * 10.5 +
                              pulse * 3.2;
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
                          );
                          if (glass) {
                            return GlassSelection(
                              rect: rect,
                              dark: dark,
                              depth: depth,
                              bend: bend,
                              solid: solid,
                              labels: labels!,
                              child: symbols,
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
                          _move(i);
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
