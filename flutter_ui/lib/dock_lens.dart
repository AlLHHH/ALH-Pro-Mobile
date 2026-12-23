import 'package:flutter/material.dart';

/// Only the glyph directly beneath the moving capsule is displaced. Keep the
/// glyphs as vectors: no screenshot/readback or GPU program to create on a tap.
class DockLens extends InheritedWidget {
  const DockLens({
    super.key,
    required super.child,
    required this.bounds,
    required this.depth,
    required this.bend,
  });
  final Rect bounds;
  final double depth, bend;

  static DockLens? of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<DockLens>();

  @override
  bool updateShouldNotify(DockLens oldWidget) =>
      depth != oldWidget.depth ||
      bend != oldWidget.bend ||
      (depth > 0 && bounds != oldWidget.bounds);
}
