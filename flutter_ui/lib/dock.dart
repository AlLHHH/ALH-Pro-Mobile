import 'dart:math' as math;
import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart' show Ticker;
import 'engine.dart';
import 'dock_lens.dart';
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
  static const icons = [
    Icons.photo_outlined,
    Icons.slow_motion_video_rounded,
    Icons.video_settings_outlined,
    Icons.tune_rounded,
  ];
  late final press = AnimationController(vsync: this);
  late final position = AnimationController.unbounded(
    vsync: this,
    value: widget.selected.toDouble(),
  );
  final speed = ValueNotifier<double>(0);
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
    // The body cannot swipe between pages. Its scroll animation must not
    // feed intermediate page offsets back into the user's dock gesture.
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
    press.dispose();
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
                  color: surface,
                  boxShadow: [
                    BoxShadow(
                      color: Colors.black.withValues(alpha: dark ? .20 : .105),
                      blurRadius: 19,
                      offset: const Offset(0, 5),
                    ),
                  ],
                ),
                child: ClipRRect(
                  borderRadius: radius,
                  child: Stack(
                    fit: StackFit.expand,
                    children: [
                      ExcludeSemantics(
                        child: AnimatedBuilder(
                          animation: Listenable.merge([position, press, speed]),
                          child: row(
                            (i) => _TabGlyph(
                              index: i,
                              position: position,
                              child: Icon(icons[i], size: 22),
                            ),
                          ),
                          builder: (ctx, iconsLayer) {
                            final depth = glass ? press.value : 0.0;
                            final center = inset + (position.value + .5) * step;
                            final bend = speed.value * depth;
                            final travel = bend.abs();
                            final w = math.min(
                              step - 2 + depth * 4 + travel * 8,
                              2.0 *
                                  math.min(center - 1.5, width - center - 1.5),
                            );
                            final h =
                                height - 2 * inset + depth * 4 - travel * 1.8;
                            final rect = Rect.fromCenter(
                              center: Offset(center, height / 2),
                              width: w,
                              height: h,
                            );
                            final tint = Color.lerp(
                              solid,
                              dark
                                  ? const Color(0xff444852)
                                  : const Color(0xffdfe4ec),
                              depth,
                            )!;
                            return Stack(
                              fit: StackFit.expand,
                              children: [
                                Positioned.fromRect(
                                  rect: rect,
                                  child: DecoratedBox(
                                    key: const ValueKey('selection-capsule'),
                                    decoration: BoxDecoration(
                                      borderRadius: radius,
                                      color: tint,
                                    ),
                                  ),
                                ),
                                DockLens(
                                  bounds: rect,
                                  depth: depth,
                                  bend: bend,
                                  child: iconsLayer!,
                                ),
                              ],
                            );
                          },
                        ),
                      ),
                      // Text is always native-resolution Flutter text. Never put it
                      // through the icon mask or the glass fragment shader.
                      ExcludeSemantics(
                        child: row(
                          (i) => _TabGlyph(
                            index: i,
                            position: position,
                            selected: widget.selected == i,
                            child: Text(titles[i], maxLines: 1),
                          ),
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
              ),
            );
          },
        ),
      ),
    );
  }
}

class _TabGlyph extends StatelessWidget {
  const _TabGlyph({
    required this.index,
    required this.position,
    required this.child,
    this.selected,
  });
  final int index;
  final Animation<double> position;
  final bool? selected;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = Theme.of(context).colorScheme;
    if (selected != null) {
      return Padding(
        padding: const EdgeInsets.only(top: 28),
        child: Center(
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: DefaultTextStyle(
              style: TextStyle(
                fontSize: 11.5,
                fontWeight: FontWeight.w600,
                color: selected! ? c.primary : c.onSurfaceVariant,
              ),
              child: child,
            ),
          ),
        ),
      );
    }
    return Center(
      child: Transform.translate(
        offset: const Offset(0, -9),
        child: AnimatedBuilder(
          animation: position,
          child: child,
          builder: (ctx, glyph) {
            final lens = DockLens.of(ctx);
            final offset = (position.value - index).clamp(-1.0, 1.0);
            final focus = 1.0 - offset.abs();
            final amount = (lens?.depth ?? 0) * focus * focus;
            final bend = (lens?.bend ?? 0) * focus;
            return Transform(
              alignment: Alignment.center,
              transform: Matrix4.identity()
                ..setEntry(0, 0, 1 + amount * .10 + bend.abs() * .06)
                ..setEntry(1, 1, 1 + amount * .075)
                ..setEntry(0, 1, -.045 * bend)
                ..setEntry(0, 3, offset * amount * 5 - bend * .8),
              child: IconTheme(
                data: IconThemeData(
                  color: Color.lerp(c.onSurfaceVariant, c.primary, focus),
                ),
                child: glyph!,
              ),
            );
          },
        ),
      ),
    );
  }
}
