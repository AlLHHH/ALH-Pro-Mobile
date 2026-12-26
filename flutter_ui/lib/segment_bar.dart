import 'package:flutter/material.dart';
import 'package:flutter/physics.dart'
    show SpringDescription, SpringSimulation, Tolerance;

/// The indicator clips a second ink layer. Text and touch targets always stay
/// in their slots, even on a jump over the middle option.
class SegmentBar extends StatefulWidget {
  const SegmentBar({
    super.key,
    required this.items,
    required this.index,
    required this.onChanged,
    required this.bounce,
    this.disabled = const {},
  });

  final List<String> items;
  final int index;
  final ValueChanged<int> onChanged;
  final bool bounce;
  final Set<int> disabled;
  bool get _hasSelection => index >= 0 && index < items.length;

  @override
  State<SegmentBar> createState() => _SegmentBarState();
}

class _SegmentBarState extends State<SegmentBar> with TickerProviderStateMixin {
  late final slot = AnimationController.unbounded(
    vsync: this,
    value: widget.index.toDouble(),
  );
  late final stretch = AnimationController.unbounded(vsync: this);
  late final motion = Listenable.merge([slot, stretch]);
  bool still = false;
  bool get elastic => widget.bounce && !still;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    still = MediaQuery.disableAnimationsOf(context);
    if (still) _settle();
  }

  void _settle() {
    slot.value = widget.index.toDouble();
    stretch.value = 0;
  }

  @override
  void didUpdateWidget(SegmentBar old) {
    super.didUpdateWidget(old);
    if (still ||
        !old._hasSelection ||
        !widget._hasSelection ||
        old.items.length != widget.items.length ||
        old.bounce != widget.bounce) {
      _settle();
      return;
    }
    if (old.index == widget.index) return;
    final target = widget.index.toDouble();
    if (!elastic) {
      slot.animateTo(
        target,
        duration: const Duration(milliseconds: 260),
        curve: Curves.easeOutCubic,
      );
      return;
    }
    // Keep the actual position across interruptions. Limit incoming velocity
    // near the destination so a quick reversal never skips the requested slot.
    final speedLimit = (target - slot.value).abs() * 12;
    slot.animateWith(
      SpringSimulation(
        const SpringDescription(mass: 1, stiffness: 580, damping: 35),
        slot.value,
        target,
        slot.velocity.clamp(-speedLimit, speedLimit),
        tolerance: const Tolerance(distance: .0008, velocity: .03),
        snapToEnd: true,
      ),
    );
    _rebound(4.9);
  }

  void _rebound(double impulse) {
    if (!elastic) return;
    stretch.animateWith(
      SpringSimulation(
        const SpringDescription(mass: 1, stiffness: 450, damping: 17),
        stretch.value,
        0,
        impulse,
        tolerance: const Tolerance(distance: .001, velocity: .03),
        snapToEnd: true,
      ),
    );
  }

  @override
  void dispose() {
    slot.dispose();
    stretch.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final base = DefaultTextStyle.of(context).style.copyWith(
      fontSize: 14,
      fontWeight: MediaQuery.boldTextOf(context)
          ? FontWeight.bold
          : FontWeight.w600,
    );
    final active = base.copyWith(color: colors.onPrimary);
    final inactive = base.copyWith(color: colors.onSurfaceVariant);
    return RepaintBoundary(
      child: Material(
        color: colors.surfaceContainerHighest,
        clipBehavior: Clip.antiAlias,
        borderRadius: BorderRadius.circular(16),
        child: Stack(
          children: [
            Padding(
              padding: const EdgeInsets.all(4),
              child: Row(
                children: [
                  for (int i = 0; i < widget.items.length; i++)
                    Expanded(
                      child: Builder(
                        builder: (_) {
                          final isDisabled = widget.disabled.contains(i);
                          return Semantics(
                            button: true,
                            enabled: !isDisabled,
                            selected: i == widget.index,
                            child: InkWell(
                              borderRadius: BorderRadius.circular(13),
                              onTapDown: elastic && !isDisabled
                                  ? (_) => stretch.animateTo(
                                      -.06,
                                      duration: const Duration(milliseconds: 95),
                                      curve: Curves.easeOutCubic,
                                    )
                                  : null,
                              onTapCancel: () => _rebound(0),
                              onTap: isDisabled
                                  ? null
                                  : () {
                                      _rebound(i == widget.index ? -2.5 : 0);
                                      widget.onChanged(i);
                                    },
                              child: ConstrainedBox(
                                constraints: const BoxConstraints(minHeight: 40),
                                child: Center(
                                  child: Text(
                                    widget.items[i],
                                    style: isDisabled
                                        ? inactive.copyWith(
                                            color: colors.onSurface.withValues(
                                              alpha: .32,
                                            ),
                                          )
                                        : inactive,
                                    textAlign: TextAlign.center,
                                  ),
                                ),
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                ],
              ),
            ),
            Positioned.fill(
              child: IgnorePointer(
                child: ExcludeSemantics(
                  child: ClipRRect(
                    key: const ValueKey('segment-ink'),
                    clipper: _IndicatorClipper(
                      slot,
                      stretch,
                      widget._hasSelection ? widget.items.length : 0,
                      Directionality.of(context),
                      motion,
                    ),
                    child: ColoredBox(
                      color: colors.primary,
                      child: Padding(
                        padding: const EdgeInsets.all(4),
                        child: Row(
                          children: [
                            for (final item in widget.items)
                              Expanded(
                                child: Center(
                                  child: RichText(
                                    text: TextSpan(text: item, style: active),
                                    textScaler: MediaQuery.textScalerOf(
                                      context,
                                    ),
                                    textAlign: TextAlign.center,
                                  ),
                                ),
                              ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

// Reclip on the display clock without rebuilding the row or measuring labels.
class _IndicatorClipper extends CustomClipper<RRect> {
  _IndicatorClipper(
    this.slot,
    this.stretch,
    this.count,
    this.direction,
    Listenable motion,
  ) : super(reclip: motion);

  final Animation<double> slot, stretch;
  final int count;
  final TextDirection direction;

  @override
  RRect getClip(Size size) {
    if (count == 0 || !size.isFinite || size.shortestSide <= 8) {
      return RRect.zero;
    }
    final width = (size.width - 8) / count;
    final height = size.height - 8;
    final scale = stretch.value.clamp(-.085, .16);
    final x = 4 + (slot.value + .5) * width;
    final half = width * (count == 1 ? 1 : 1 + scale) / 2;
    // Preserve a visible inset even at the extremes of a multi-slot jump.
    final center = (direction == TextDirection.ltr ? x : size.width - x).clamp(
      half + 2,
      size.width - half - 2,
    );
    return RRect.fromRectAndRadius(
      Rect.fromCenter(
        center: Offset(center, size.height / 2),
        width: half * 2,
        height: height * (1 - scale * .55),
      ),
      const Radius.circular(13),
    );
  }

  @override
  bool shouldReclip(_IndicatorClipper old) =>
      count != old.count ||
      direction != old.direction ||
      slot != old.slot ||
      stretch != old.stretch;
}
