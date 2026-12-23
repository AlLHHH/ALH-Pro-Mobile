import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/dock_glass.dart';
import 'package:alh_mobile/dock_lens.dart';
import 'package:alh_mobile/engine.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  final pill = find.byKey(const ValueKey('selection-capsule'));
  Widget fixture({
    bool glass = true,
    bool reduce = false,
    bool contrast = false,
    bool dark = false,
    double width = 316,
    ValueChanged<int>? select,
  }) => MaterialApp(
    theme: dark ? ThemeData.dark() : ThemeData.light(),
    home: MediaQuery(
      data: MediaQueryData(disableAnimations: reduce, highContrast: contrast),
      child: Center(
        child: SizedBox(
          width: width,
          child: Dock(selected: 1, glass: glass, onSelect: select ?? (_) {}),
        ),
      ),
    ),
  );

  test(
    'glass keeps the face flat and bends crossing strokes at the side rim',
    () {
      const size = Size(86, 56);
      for (final sign in [-1.0, 1.0]) {
        final icon = Offset(10 * sign, -9);
        final rim = Offset(37 * sign, 0);
        final top = const Offset(0, -19);
        final edge = Offset(43 * sign, 0);
        Offset shift(Offset p) => refractDockPoint(p, size, 1, 0) - p;
        expect(shift(icon).distance, lessThan(.01));
        expect(shift(top).distance, closeTo(1.870, .01));
        expect(shift(rim).dx * sign, closeTo(6.72, .01));
        expect(shift(Offset(33 * sign, 0)).dx * sign, closeTo(2.606, .01));
        expect(shift(Offset(28 * sign, 0)).dx * sign, closeTo(.445, .01));
        expect(shift(Offset(24 * sign, 0)).dx * sign, greaterThan(0));
        expect(shift(Offset(23 * sign, 0)), Offset.zero);
        expect(shift(const Offset(0, 8)), Offset.zero);
        expect(shift(const Offset(0, 9)).dy, greaterThan(0));
        expect(shift(edge).dx * sign, closeTo(6.72, .01));
        expect(shift(Offset(sign * 43.01, 0)), Offset.zero);
        expect(shift(const Offset(0, -28)).dy, closeTo(-4.62, .01));
        expect(shift(const Offset(0, 28)).dy, closeTo(4.62, .01));
      }
    },
  );

  testWidgets('press lifts the capsule subtly and keeps the same centre', (
    t,
  ) async {
    await t.pumpWidget(fixture());
    final before = t.getRect(pill);
    final g = await t.startGesture(before.center);
    await t.pump();
    await t.pump(const Duration(milliseconds: 290));
    final held = t.getRect(pill);
    expect(held.center, before.center);
    expect(held.height - before.height, inInclusiveRange(1, 3));
    expect(held.width - before.width, inInclusiveRange(1, 4));
    await g.up();
    await t.pumpAndSettle();
    expect(t.getRect(pill), before);
  });

  testWidgets(
    'press opens the surface while keeping one small stable blur behind labels',
    (t) async {
      for (final dark in [false, true]) {
        await t.pumpWidget(fixture(dark: dark));
        await t.pumpAndSettle();
        final layer = find.byType(BackdropFilter);
        final filter = t.widget<BackdropFilter>(layer).filter;
        List<Color> colors() {
          final box = t.widget<DecoratedBox>(
            find.descendant(of: layer, matching: find.byType(DecoratedBox)),
          );
          return ((box.decoration as BoxDecoration).gradient as LinearGradient)
              .colors;
        }

        final rest = colors();
        final g = await t.startGesture(t.getCenter(pill));
        await t.pump();
        await t.pump(const Duration(milliseconds: 300));
        final held = colors();
        for (int i = 0; i < rest.length; i++) {
          expect(rest[i].a, lessThan(.90));
          expect(held[i].a, lessThan(rest[i].a - .08));
        }
        expect(t.widget<BackdropFilter>(layer).filter, same(filter));
        expect(t.getSize(layer).height, 64);
        await g.up();
        await t.pumpAndSettle();
        expect(colors(), rest);
      }
    },
  );

  test('unselected labels keep contrast over black and white content', () {
    for (final dark in [false, true]) {
      final ink = DockSurface.secondaryInk(dark).computeLuminance();
      final veil = DockSurface.labelVeil(dark);
      expect(veil.a, lessThan(1));
      for (final color in [Colors.white, Colors.black]) {
        final bg = Color.alphaBlend(veil, color).computeLuminance();
        final ratio = (ink + .05) / (bg + .05);
        expect(ratio > 1 ? ratio : 1 / ratio, greaterThanOrEqualTo(4.5));
      }
    }
  });

  test('contour follows drag direction without crossing the optical axis', () {
    for (final size in const [Size(49, 60), Size(62, 60), Size(94, 57)]) {
      final rest = liquidContour(size, 0);
      expect(rest.topLeft, rest.topRight);
      for (final v in [.001, .25, .5, .875, 1.0]) {
        final right = liquidContour(size, v);
        final left = liquidContour(size, -v);
        expect(right.topLeft, left.topRight);
        expect(right.topRight, left.topLeft);
        expect(right.topLeft.x, greaterThanOrEqualTo(right.topRight.x));
        expect(right.topLeft.x, lessThanOrEqualTo(size.width / 2));
        expect(right.topRight.x, greaterThan(0));
        expect(right.topLeft.y, rest.topLeft.y);
        expect(
          right.topLeft.x + right.topRight.x,
          closeTo(size.shortestSide, .001),
        );
      }
    }
  });

  testWidgets('reversals return the optical axis to rest without moving text', (
    t,
  ) async {
    await t.pumpWidget(fixture());
    final symbols = t.getCenter(find.text(titles[1]));
    final g = await t.startGesture(symbols);
    await t.pump();
    await t.pump(const Duration(milliseconds: 280));
    Future<double> move(double distance) async {
      for (int i = 0; i < 10; i++) {
        await g.moveBy(Offset(distance, 0));
        await t.pump(const Duration(milliseconds: 10));
        expect(t.getCenter(find.text(titles[1])), symbols);
      }
      return t.widget<GlassSelection>(find.byType(GlassSelection)).bend;
    }

    expect(await move(6), greaterThan(0));
    expect(await move(-6), lessThan(0));
    await g.cancel();
    await t.pumpAndSettle();
    final glass = t.widget<GlassSelection>(find.byType(GlassSelection));
    expect(glass.bend, 0);
    expect(glass.depth, 0);
    expect(t.getCenter(pill).dx, closeTo(symbols.dx, .1));
  });

  testWidgets(
    'at rest the strip is translucent but the selected pill still matches disabled glass',
    (t) async {
      for (final dark in [false, true]) {
        await t.pumpWidget(fixture(dark: dark));
        await t.pumpAndSettle();
        expect(find.byType(DockSurface), findsOneWidget);
        expect(
          t.getRect(find.byType(DockSurface)),
          t.getRect(find.byType(Dock)),
        );
        expect(t.widget<DockSurface>(find.byType(DockSurface)).dark, dark);
        expect(find.byType(BackdropFilter), findsOneWidget);
        expect(find.byKey(const ValueKey('interaction-lens')), findsNothing);
        expect(t.widget<DockSurface>(find.byType(DockSurface)).depth, 0);
        final decoration =
            t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
        expect(decoration.color!.a, 1);
        expect(decoration.boxShadow, isNull);
        expect(decoration.gradient, isNull);
        expect(decoration.border, isNull);
        final glass = t.widget<GlassSelection>(find.byType(GlassSelection));
        expect(glass.depth, 0);
        expect(t.getCenter(pill).dx, t.getCenter(find.text(titles[1])).dx);
        expect(t.getSize(pill), glass.rect.size);
        await t.pumpWidget(fixture(dark: dark, glass: false));
        await t.pumpAndSettle();
        final plain = t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
        expect(decoration.color, plain.color);
        expect(t.getSize(pill), glass.rect.size);
      }
    },
  );

  testWidgets(
    'lens covers symbols and the label row until release or cancellation',
    (t) async {
      const key = ValueKey('interaction-lens');
      for (final cancel in [false, true]) {
        await t.pumpWidget(fixture());
        final target = find.text(titles[1]);
        final original = t.getCenter(target);
        final g = await t.startGesture(original);
        await t.pump();
        await t.pump(const Duration(milliseconds: 190));
        final lens = find.byKey(key);
        expect(lens, findsOneWidget);
        expect(find.byType(BackdropFilter), findsOneWidget);
        expect(t.getRect(lens).contains(original), isTrue);
        expect(
          find.descendant(
            of: find.byType(GlassSelection),
            matching: find.byType(Text),
          ),
          findsNWidgets(4),
        );
        final stack = t.widget<Stack>(
          find.ancestor(of: lens, matching: find.byType(Stack)).first,
        );
        final textIndex = stack.children.indexOf(
          t.widget<GlassSelection>(find.byType(GlassSelection)).labels,
        );
        final iconIndex = stack.children.indexWhere((w) => w is DockLens);
        expect(iconIndex, greaterThanOrEqualTo(0));
        expect(textIndex, greaterThan(iconIndex));
        expect(textIndex, lessThan(stack.children.length - 1));
        await g.moveBy(const Offset(26, 0));
        await t.pump(const Duration(milliseconds: 16));
        expect(t.getCenter(target), original);
        if (cancel) {
          await g.cancel();
        } else {
          await g.up();
        }
        await t.pumpAndSettle();
        expect(lens, findsNothing);
        expect(find.byType(BackdropFilter), findsOneWidget);
        expect(
          (t.widget<DecoratedBox>(pill).decoration as BoxDecoration).boxShadow,
          isNull,
        );
      }
    },
  );

  testWidgets(
    'disabling the effect even during a press avoids any live filter',
    (t) async {
      int? selected;
      await t.pumpWidget(fixture());
      final gesture = await t.startGesture(t.getCenter(find.text(titles[2])));
      await t.pump();
      await t.pump(const Duration(milliseconds: 250));
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).depth, 1);
      for (final config in [
        fixture(contrast: true),
        fixture(reduce: true),
        fixture(glass: false, select: (index) => selected = index),
      ]) {
        await t.pumpWidget(config);
        expect(find.byType(GlassSelection), findsNothing);
        expect(find.byType(BackdropFilter), findsNothing);
        expect(t.widget<DockLens>(find.byType(DockLens)).depth, 0);
      }
      await gesture.up();
      await t.pumpAndSettle();
      expect(selected, 2);
      await t.pumpWidget(fixture());
      expect(find.byType(DockSurface), findsOneWidget);
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).depth, 0);
    },
  );

  testWidgets(
    'sliding stretches and settles with one damped rebound, without shifting the target',
    (t) async {
      var commits = 0;
      await t.pumpWidget(fixture(select: (_) => commits++));
      final rest = t.getRect(pill);
      final start = t.getCenter(find.text(titles[1]));
      final end = t.getCenter(find.text(titles[2]));
      final g = await t.startGesture(start);
      await t.pump();
      await t.pump(const Duration(milliseconds: 200));
      final decoration =
          t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
      expect(decoration.boxShadow!.single.offset, Offset.zero);
      for (int i = 1; i <= 10; i++) {
        await g.moveTo(Offset.lerp(start, end, i / 10)!);
        await t.pump(const Duration(milliseconds: 14));
      }
      expect(t.getSize(pill).width, greaterThan(rest.width + 14));
      expect(t.getSize(pill).height, lessThan(rest.height - 2));
      await g.up();
      await t.pump();
      final widths = <double>[];
      for (int i = 0; i < 34; i++) {
        await t.pump(const Duration(milliseconds: 16));
        final rect = t.getRect(pill);
        widths.add(rect.width);
        expect(rect.center.dx, closeTo(end.dx, .01));
        expect(rect.center.dy, closeTo(rest.center.dy, .01));
        expect(rect.height, lessThan(61));
      }
      expect(widths.take(10).any((x) => x < rest.width - 1), isTrue);
      expect(widths.skip(10).take(10).any((x) => x > rest.width + 1), isTrue);
      await t.pumpAndSettle();
      expect(t.getSize(pill), rest.size);
      expect(commits, 1);
    },
  );
  testWidgets(
    'another gesture and disabling animations stop a rebound cleanly',
    (t) async {
      await t.pumpWidget(fixture());
      final start = t.getCenter(pill);
      final size = t.getSize(pill);
      final g = await t.startGesture(start);
      await t.pump();
      await g.moveBy(const Offset(56, 0));
      await t.pump(const Duration(milliseconds: 33));
      await g.up();
      await t.pump();
      await t.pump(const Duration(milliseconds: 65));
      final next = await t.startGesture(start);
      await t.pumpWidget(fixture(reduce: true));
      await next.cancel();
      await t.pumpAndSettle();
      expect(t.getRect(pill).center, start);
      expect(t.getSize(pill), size);
      expect(find.byType(BackdropFilter), findsNothing);
    },
  );
  testWidgets('lens never leaves the rim at speed, including narrow layouts', (
    t,
  ) async {
    for (final width in [244.0, 316.0, 420.0]) {
      await t.pumpWidget(fixture(width: width));
      final dock = t.getRect(find.byType(Dock));
      final g = await t.startGesture(t.getCenter(find.text(titles[1])));
      await t.pump();
      await t.pump(const Duration(milliseconds: 230));
      for (final x in [
        -40.0,
        .29 * width,
        .56 * width,
        width + 30,
        .7 * width,
        .2 * width,
      ]) {
        await g.moveTo(Offset(dock.left + x, dock.center.dy));
        await t.pump(const Duration(milliseconds: 9));
        final r = t.getRect(pill);
        expect(
          dock.contains(r.topLeft) && dock.contains(r.bottomRight),
          isTrue,
        );
        expect(r.center.dy, dock.center.dy);
      }
      await g.cancel();
      await t.pumpAndSettle();
      expect(
        t.getCenter(pill).dx,
        closeTo(t.getCenter(find.text(titles[1])).dx, .01),
      );
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).bend, 0);
    }
  });
}
