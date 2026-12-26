import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';

/// The selected tab belongs to Studio. Motion never decides which tab is active.
/// Only the outgoing and incoming pages are kept during the slide.
class PageSlide extends StatefulWidget {
  const PageSlide({
    super.key,
    required this.index,
    required this.count,
    required this.swipe,
    required this.onSelect,
    required this.child,
  });
  final int index, count;
  final bool swipe;
  final ValueChanged<int> onSelect;
  final Widget child;

  @override
  State<PageSlide> createState() => _PageSlideState();
}

class _PageSlideState extends State<PageSlide>
    with SingleTickerProviderStateMixin {
  late final x = AnimationController.unbounded(vsync: this);
  Widget? leaving;
  int previous = -1;
  double direction = 0;
  bool still = false;
  Offset? origin;
  double distance = 0;
  final fingers = <int>{};
  int _settlement = 0;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    still = MediaQuery.disableAnimationsOf(context);
    if (still) {
      leaving = null;
      x.value = 0;
    }
  }

  @override
  void didUpdateWidget(PageSlide old) {
    super.didUpdateWidget(old);
    if (widget.index != old.index) {
      origin = null;
      distance = 0;
      if (still) return;
      // Reversing an unfinished transition reuses the current screen positions.
      final reverse = leaving != null && previous == widget.index;
      final dx = x.value;
      if (reverse || leaving == null || dx.abs() <= .5) {
        leaving = old.child;
        previous = old.index;
      }
      final oldDirection = direction;
      direction = (widget.index - previous).sign.toDouble();
      final start = reverse
          ? dx - oldDirection
          : direction + dx - (previous == old.index ? 0 : oldDirection);
      x.value = start.clamp(-1.0, 1.0);
      settle();
    } else if (old.swipe && !widget.swipe) {
      cancel();
    }
  }

  void settle() {
    final current = ++_settlement;
    final d = x.value.abs();
    if (still || d < .001) {
      x.value = 0;
      leaving = null;
      return;
    }
    x
        .animateTo(
          0,
          curve: const Cubic(.22, .68, .24, 1),
          duration: Duration(milliseconds: (145 + 165 * d).round()),
        )
        .then((_) {
          // 即使上一次完成回调已入队，也只能移除它自己的离场页。
          if (mounted && current == _settlement && leaving != null) {
            setState(() => leaving = null);
          }
        });
  }

  void cancel() {
    if (origin == null) return;
    origin = null;
    distance = 0;
    if (leaving == null) settle();
  }

  double? get _width {
    if (!mounted) return null;
    final box = context.findRenderObject();
    if (box is! RenderBox || !box.attached || !box.hasSize) return null;
    final size = box.size;
    return size.isFinite && !size.isEmpty ? size.width : null;
  }

  void update(DragUpdateDetails e) {
    final start = origin;
    if (start == null) return;
    final delta = e.globalPosition - start;
    final width = _width;
    if (width == null ||
        !delta.isFinite ||
        (delta.dy.abs() > 14 && delta.dy.abs() * 1.7 > delta.dx.abs())) {
      cancel();
      return;
    }
    distance = delta.dx;
    if (still) return;
    final target = widget.index - distance.sign.toInt();
    final edge = target < 0 || target >= widget.count;
    final amount = distance / width;
    x.value = amount / (1 + amount.abs() * (edge ? 20 : 3.4));
  }

  void finish(DragEndDetails e) {
    if (origin == null) return;
    final width = _width;
    if (width == null) {
      cancel();
      return;
    }
    final v = e.primaryVelocity ?? 0;
    final dx = distance;
    final next = widget.index - dx.sign.toInt();
    final deliberate =
        dx.abs() > (width * .22).clamp(56, 102) ||
        (dx.abs() >= 36 && v.isFinite && v.abs() > 650 && v.sign == dx.sign);
    origin = null;
    distance = 0;
    if (deliberate && next >= 0 && next < widget.count) {
      widget.onSelect(next);
    } else {
      settle();
    }
  }

  Widget layer(int id, Widget page, {required bool active}) => AnimatedBuilder(
    key: ValueKey(id),
    animation: x,
    child: IgnorePointer(
      ignoring: !active,
      child: ExcludeSemantics(
        excluding: !active,
        child: TickerMode(
          enabled: active,
          child: RepaintBoundary(child: page),
        ),
      ),
    ),
    builder: (_, child) => FractionalTranslation(
      translation: Offset(x.value - (active ? 0 : direction), 0),
      child: child,
    ),
  );

  @override
  Widget build(BuildContext context) => Listener(
    onPointerDown: (e) {
      fingers.add(e.pointer);
      if (fingers.length > 1) cancel();
    },
    onPointerUp: (e) => fingers.remove(e.pointer),
    onPointerCancel: (e) {
      if (fingers.remove(e.pointer)) cancel();
    },
    child: GestureDetector(
      behavior: HitTestBehavior.translucent,
      excludeFromSemantics: true,
      dragStartBehavior: DragStartBehavior.down,
      onHorizontalDragDown: widget.swipe
          ? (e) {
              if (leaving == null && fingers.length <= 1) {
                origin = e.globalPosition;
                distance = 0;
              }
            }
          : null,
      onHorizontalDragUpdate: widget.swipe ? update : null,
      onHorizontalDragEnd: widget.swipe ? finish : null,
      onHorizontalDragCancel: widget.swipe ? cancel : null,
      child: ClipRect(
        child: Stack(
          fit: StackFit.expand,
          children: [
            if (leaving != null) layer(previous, leaving!, active: false),
            layer(widget.index, widget.child, active: true),
          ],
        ),
      ),
    ),
  );

  @override
  void dispose() {
    x.dispose();
    super.dispose();
  }
}
