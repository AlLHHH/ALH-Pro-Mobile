import 'package:flutter/material.dart';
import 'widgets.dart';

/// The native launch screen hands off to the same centered mark while the
/// platform preferences load. The real page is laid out behind it immediately.
class LaunchCover extends StatefulWidget {
  const LaunchCover({super.key, required this.ready, required this.child});
  final bool ready;
  final Widget child;
  @override
  State<LaunchCover> createState() => _LaunchCoverState();
}

class _LaunchCoverState extends State<LaunchCover>
    with SingleTickerProviderStateMixin {
  late final intro =
      AnimationController(
        vsync: this,
        duration: const Duration(milliseconds: 570),
      )..addStatusListener((status) {
        if (status == AnimationStatus.completed && mounted)
          setState(() => done = true);
      });
  bool done = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    start();
  }

  @override
  void didUpdateWidget(LaunchCover old) {
    super.didUpdateWidget(old);
    start();
  }

  void start() {
    if (!widget.ready || done) return;
    if (MediaQuery.disableAnimationsOf(context)) {
      intro.stop();
      done = true;
    } else if (!intro.isAnimating) {
      intro.forward();
    }
  }

  @override
  void dispose() {
    intro.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final background = Theme.of(context).scaffoldBackgroundColor;
    return AnimatedBuilder(
      animation: intro,
      child: widget.child,
      builder: (ctx, page) {
        final t = done ? 1.0 : intro.value;
        final rise = const Interval(.22, 1, curve: settleCurve).transform(t);
        final fade = const Interval(
          .24,
          .88,
          curve: Cubic(.3, 0, .18, 1),
        ).transform(t);
        final breath = const Interval(
          0,
          .38,
          curve: Curves.easeOutCubic,
        ).transform(t);
        final dissolve = const Interval(
          .30,
          .72,
          curve: Curves.easeInOutCubic,
        ).transform(t);
        return Stack(
          fit: StackFit.expand,
          children: [
            Transform.translate(offset: Offset(0, 9 * (1 - rise)), child: page),
            if (!done && fade < 1)
              IgnorePointer(
                child: ExcludeSemantics(
                  child: ColoredBox(
                    color: background.withValues(alpha: 1 - fade),
                    child: Center(
                      child: Opacity(
                        opacity: 1 - dissolve,
                        child: Transform.scale(
                          scale: 1 + .042 * breath - .11 * dissolve,
                          child: const CustomPaint(
                            key: ValueKey('launch-mark'),
                            size: Size.square(76),
                            painter: BrandMark(),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
          ],
        );
      },
    );
  }
}
