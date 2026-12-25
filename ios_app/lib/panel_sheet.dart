import 'package:flutter/material.dart';

/// Keep the route value in physical travel units. BottomSheet writes to this
/// controller directly while dragging, including during an interrupted opening.
class _SheetTravel extends AnimationController {
  _SheetTravel({
    required super.vsync,
    required super.duration,
    required super.reverseDuration,
    required this.spring,
  });

  final bool spring;

  @override
  TickerFuture forward({double? from}) {
    if (from != null) value = from;
    final returning = value > 0;
    return animateTo(
      1,
      duration: returning && duration != Duration.zero
          ? const Duration(milliseconds: 225)
          : duration,
      curve: returning
          ? Curves.easeOutCubic
          : spring
          ? const Cubic(.28, 0, .19, 1)
          : Curves.easeInOutCubic,
    );
  }

  @override
  TickerFuture reverse({double? from}) {
    if (from != null) value = from;
    return animateBack(0, curve: const Cubic(.38, 0, .72, 1));
  }
}

/// Translate the already laid out sheet, including its handle and text, as
/// one composited layer. No intrinsic height measurement during the slide.
class PanelSheetRoute<T> extends PopupRoute<T> {
  PanelSheetRoute({
    required this.builder,
    required this.themes,
    required this.barrierLabel,
    required this.still,
    required this.spring,
  });

  final WidgetBuilder builder;
  final CapturedThemes themes;
  final bool still;
  final bool spring;

  @override
  final String barrierLabel;
  @override
  bool get barrierDismissible => true;
  @override
  Color get barrierColor => Colors.black54;
  @override
  Curve get barrierCurve => Curves.linear;
  @override
  Duration get transitionDuration =>
      still ? Duration.zero : const Duration(milliseconds: 430);
  @override
  Duration get reverseTransitionDuration =>
      still ? Duration.zero : const Duration(milliseconds: 265);

  @override
  AnimationController createAnimationController() => _SheetTravel(
    vsync: navigator!,
    duration: transitionDuration,
    reverseDuration: reverseTransitionDuration,
    spring: spring,
  );

  @override
  Widget buildPage(
    BuildContext context,
    Animation<double> animation,
    Animation<double> secondaryAnimation,
  ) => themes.wrap(
    SafeArea(
      bottom: false,
      child: Align(
        alignment: Alignment.bottomCenter,
        child: SlideTransition(
          position: Tween<Offset>(
            begin: const Offset(0, 1),
            end: Offset.zero,
          ).animate(animation),
          child: RepaintBoundary(
            child: Semantics(
              scopesRoute: true,
              namesRoute: true,
              explicitChildNodes: true,
              label: MaterialLocalizations.of(context).bottomSheetLabel,
              child: BottomSheet(
                animationController: controller,
                showDragHandle: true,
                elevation: 0,
                backgroundColor: Theme.of(context).colorScheme.surface,
                clipBehavior: Clip.antiAlias,
                shape: const RoundedRectangleBorder(
                  borderRadius: BorderRadius.vertical(top: Radius.circular(28)),
                ),
                builder: builder,
                onClosing: () {
                  if (isCurrent) navigator!.pop();
                },
              ),
            ),
          ),
        ),
      ),
    ),
  );
}
