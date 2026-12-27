import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/dock_lens.dart';
import 'package:alh_mobile/dock_glass.dart' show liquidContour;
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/page_slide.dart';
import 'package:alh_mobile/widgets.dart' show Brand;
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'motion_test.dart' show Saved;

void main() {
  Future<Saved> open(
    WidgetTester t, {
    bool swipe = true,
    bool motion = true,
  }) async {
    t.view.physicalSize = const Size(390, 850);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = Saved()..extras = {'swipePages': swipe, 'animations': motion};
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    return api;
  }

  Finder tab(int i) =>
      find.descendant(of: find.byType(Dock), matching: find.text(titles[i]));
  Finder body(int i) => find.byKey(PageStorageKey('page-$i'));
  int selected(WidgetTester t) => t.widget<Dock>(find.byType(Dock)).selected;
  Future<void> move(WidgetTester t, double dx, {double dy = 0}) async {
    await t.dragFrom(const Offset(185, 190), Offset(dx, dy));
    await t.pumpAndSettle();
  }

  testWidgets('页面缩至零宽和多指取消后可再次单指滑动', (t) async {
    final selected = <int>[];
    Widget frame(double width) => MaterialApp(
      home: Center(
        child: SizedBox(
          width: width,
          height: 300,
          child: PageSlide(
            index: 0,
            count: 2,
            swipe: true,
            onSelect: selected.add,
            child: const ColoredBox(color: Colors.blue),
          ),
        ),
      ),
    );
    await t.pumpWidget(frame(320));
    final slide = find.byType(PageSlide);
    final center = t.getCenter(slide);
    final drag = await t.startGesture(center);
    await drag.moveBy(const Offset(-120, 0));
    await t.pumpWidget(frame(0));
    await drag.up();
    await t.pumpAndSettle();
    expect(selected, isEmpty);
    await t.pumpWidget(frame(320));
    final first = await t.startGesture(center);
    await first.moveBy(const Offset(-90, 0));
    final second = await t.startGesture(center);
    await second.cancel();
    await first.up();
    await t.pumpAndSettle();
    expect(selected, isEmpty);
    await t.dragFrom(center, const Offset(-120, 0));
    await t.pumpAndSettle();
    expect(selected, [1]);
  });

  testWidgets('快速反向切页只开启当前页时钟，销毁时清理过渡', (t) async {
    Widget frame(int index) => MaterialApp(
      home: PageSlide(
        index: index,
        count: 3,
        swipe: true,
        onSelect: (_) {},
        child: SizedBox.expand(key: ValueKey('page$index')),
      ),
    );
    await t.pumpWidget(frame(0));
    await t.pumpWidget(frame(1));
    await t.pump(const Duration(milliseconds: 88));
    await t.pumpWidget(frame(0));
    expect(
      TickerMode.of(t.element(find.byKey(const ValueKey('page0')))),
      isTrue,
    );
    expect(
      TickerMode.of(t.element(find.byKey(const ValueKey('page1')))),
      isFalse,
    );
    await t.pumpWidget(frame(2));
    await t.pumpWidget(const SizedBox());
    await t.pumpAndSettle();
    expect(t.takeException(), isNull);
  });

  testWidgets(
    'the text follows the drag preview and cancel restores the original slot',
    (t) async {
      await open(t);
      final first = t.getCenter(tab(0));
      final last = t.getCenter(tab(settingsPage));
      final color = t.widget<Text>(tab(0)).style!.color;
      final gesture = await t.startGesture(first);
      await gesture.moveTo(last);
      await t.pump();
      expect(selected(t), 0);
      expect(t.widget<Text>(tab(settingsPage)).style!.color, color);
      expect(t.widget<Text>(tab(0)).style!.color, isNot(color));
      await gesture.cancel();
      await t.pumpAndSettle();
      expect(t.widget<Text>(tab(0)).style!.color, color);
      expect(selected(t), 0);
    },
  );
  testWidgets(
    'multi-touch cancels a pending swipe before it can submit a navigation',
    (t) async {
      await open(t);
      final g = await t.startGesture(const Offset(288, 188));
      await g.moveBy(const Offset(-104, 0));
      final g2 = await t.startGesture(const Offset(250, 220));
      await g.moveBy(const Offset(-98, 0));
      await g2.up();
      await g.up();
      await t.pumpAndSettle();
      expect(selected(t), 0);
      expect(t.getTopLeft(body(0)).dx, 0);
    },
  );
  for (final motion in [true, false]) {
    testWidgets(
      'header clears labels at rest and respects motion limits: $motion',
      (t) async {
        await open(t, motion: motion);
        await t.tap(tab(settingsPage));
        await t.pumpAndSettle();
        final header = t.getRect(find.byType(Brand));
        final edge = find.byKey(const ValueKey('header-fade'));
        final bounds = t.getRect(edge);
        expect(bounds.top - header.bottom, closeTo(8, .01));
        expect(t.renderObject(edge), paintsNothing);
        final drag = await t.startGesture(const Offset(24, 470));
        await drag.moveBy(const Offset(0, -30));
        await t.pump(const Duration(milliseconds: 18));
        await drag.moveBy(const Offset(0, -115));
        await t.pump();
        await t.pump(const Duration(milliseconds: 220));
        expect(t.getRect(find.byType(Brand)), header);
        expect(
          t.renderObject(edge),
          paints
            ..rect(rect: Rect.fromLTRB(0, -1, bounds.width, motion ? 26 : 4)),
        );
        await drag.up();
        await t.pumpAndSettle();
        expect(
          t.renderObject(edge),
          paints..rect(rect: Rect.fromLTRB(0, -1, bounds.width, 4)),
        );
        await t.tap(tab(0));
        await t.pumpAndSettle();
        expect(t.renderObject(edge), paintsNothing);
        await t.tap(tab(settingsPage));
        await t.pumpAndSettle();
        expect(
          t.renderObject(edge),
          paints..rect(rect: Rect.fromLTRB(0, -1, bounds.width, 4)),
        );
      },
    );
  }
  testWidgets(
    'both video pages expose the centred import mark and retain the full picker target',
    (t) async {
      final api = await open(t);
      final icon = find.byKey(const ValueKey('add-video-mark'));
      expect(icon, findsNothing);
      for (final i in [1, 2]) {
        await t.tap(tab(i));
        await t.pumpAndSettle();
        expect(t.getSize(icon), const Size.square(29));
        expect(
          t.getCenter(icon).dx,
          closeTo(t.getCenter(find.text('选择视频')).dx, .01),
        );
        final previous = api.calls.where((k) => k == 'pick').length;
        await t.tap(icon);
        await t.pumpAndSettle();
        expect(api.calls.where((k) => k == 'pick').length, previous + 1);
      }
    },
  );
  for (final motion in [true, false]) {
    testWidgets(
      'picker follows native sheet motion and drag dismissal: $motion',
      (t) async {
        final api = await open(t, motion: motion);
        final original = api.prefs['photoModel'];
        await t.tap(find.text('超分模型'));
        await t.pump();
        final sheet = find.byType(BottomSheet);
        final title = find.descendant(of: sheet, matching: find.text('超分模型'));
        double titleOffset() => t.getTopLeft(title).dy - t.getTopLeft(sheet).dy;
        final height = t.getSize(sheet).height;
        final start = t.getTopLeft(sheet);
        await t.pump(const Duration(milliseconds: 30));
        final firstStep = start.dy - t.getTopLeft(sheet).dy;
        final titleStart = titleOffset();
        await t.pump(const Duration(milliseconds: 55));
        expect(sheet, findsOneWidget);
        final route = ModalRoute.of(t.element(sheet))!;
        final moving = t.getTopLeft(sheet);
        expect(
          route.transitionDuration,
          motion ? const Duration(milliseconds: 430) : Duration.zero,
        );
        await t.pumpAndSettle();
        final top = t.getTopLeft(sheet);
        if (motion) {
          expect(firstStep / height, inExclusiveRange(0, .06));
          expect(moving.dy, greaterThan(top.dy));
          expect(titleOffset(), closeTo(titleStart, .01));
          final finger = await t.startGesture(top + const Offset(195, 18));
          await finger.moveBy(const Offset(0, 26));
          await t.pump();
          final mid = t.getTopLeft(sheet);
          await finger.moveBy(const Offset(0, 42));
          await t.pump();
          expect(t.getTopLeft(sheet).dy - mid.dy, closeTo(42, .01));
          await t.pump(const Duration(milliseconds: 180));
          await finger.up();
          await t.pumpAndSettle();
          expect(t.getTopLeft(sheet), top);
        } else {
          expect(moving, top);
        }
        await t.dragFrom(top + const Offset(195, 18), const Offset(0, 540));
        await t.pumpAndSettle();
        expect(sheet, findsNothing);
        expect(api.prefs['photoModel'], original);
      },
    );
  }
  testWidgets(
    'dock slides pages together and keeps header and labels stationary',
    (t) async {
      await open(t);
      final anchor = t.getCenter(tab(1));
      final header = t.getCenter(find.text('ALH Pro'));
      await t.tap(tab(1));
      await t.pump();
      await t.pump(const Duration(milliseconds: 80));
      expect(selected(t), 1);
      final left = t.getRect(body(0));
      final right = t.getRect(body(1));
      expect(left.left, lessThan(0));
      expect(right.left, greaterThan(0));
      expect(left.right, closeTo(right.left, .01));
      expect(t.getCenter(tab(1)), anchor);
      expect(t.getCenter(find.text('ALH Pro')), header);
      await t.pumpAndSettle();
      expect(body(0), findsNothing);
      expect(t.getTopLeft(body(1)).dx, 0);
    },
  );
  testWidgets(
    'reversing before completion retains positions and at most two pages',
    (t) async {
      await open(t);
      await t.tap(tab(settingsPage));
      await t.pump();
      await t.pump(const Duration(milliseconds: 95));
      final screen = t.getTopLeft(body(0)).dx;
      await t.tap(tab(0));
      await t.pump();
      expect(t.getTopLeft(body(0)).dx, closeTo(screen, .1));
      for (final i in [
        2,
        1,
        0,
        3,
        2,
        1,
        if (settingsPage > 3) 3,
        settingsPage,
      ]) {
        await t.tap(tab(i));
        await t.pump(const Duration(milliseconds: 16));
        expect(selected(t), i);
        expect(
          [
            for (int n = 0; n < titles.length; n++)
              if (body(n).evaluate().isNotEmpty) n,
          ].length,
          lessThanOrEqualTo(2),
        );
      }
      await t.pumpAndSettle();
      expect(body(settingsPage), findsOneWidget);
      expect(t.getTopLeft(body(settingsPage)).dx, 0);
    },
  );
  testWidgets('swipe opt-in is persistent and works in both directions', (
    t,
  ) async {
    final api = await open(t, swipe: false);
    expect(restoreOptions({'swipePages': 'yes'})['swipePages'], false);
    await move(t, -159);
    expect(selected(t), 0);
    await t.tap(tab(settingsPage));
    await t.pumpAndSettle();
    await t.tap(find.text('主题和样式'));
    await t.pumpAndSettle();
    await t.tap(find.text('左右滑动切换页面'));
    await t.pumpAndSettle();
    expect(api.extras['swipePages'], true);
    await t.pumpWidget(const SizedBox());
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    await move(t, -162);
    expect(selected(t), 1);
    await move(t, 156);
    expect(selected(t), 0);
  });
  testWidgets(
    'short, diagonal, interrupted and edge drags stay on current page',
    (t) async {
      await open(t);
      await move(t, 170);
      await move(t, -30);
      await move(t, -125, dy: 155);
      expect(selected(t), 0);
      final gesture = await t.startGesture(const Offset(250, 198));
      await gesture.moveBy(const Offset(-142, 0));
      await t.pump();
      await gesture.cancel();
      await t.pumpAndSettle();
      expect(selected(t), 0);
      expect(t.getTopLeft(body(0)).dx, 0);
    },
  );
  testWidgets('horizontal adjustment changes only the slider, never the page', (
    t,
  ) async {
    await open(t);
    await t.tap(tab(1));
    await t.pumpAndSettle();
    final slider = find.byType(Slider).first;
    final rect = t.getRect(slider);
    final value = t.widget<Slider>(slider).value;
    await t.dragFrom(rect.center, const Offset(86, 0));
    await t.pumpAndSettle();
    expect(selected(t), 1);
    expect(t.widget<Slider>(slider).value, greaterThan(value));
  });
  testWidgets('swipes with motion disabled never leave a stale layer', (
    t,
  ) async {
    await open(t, motion: false);
    await move(t, -150);
    expect(selected(t), 1);
    expect(body(0), findsNothing);
    expect(t.getRect(body(1)).left, 0);
    expect(find.byType(PageSlide), findsOneWidget);
  });
  test('lens is identity outside the capsule and when disabled', () {
    const s = Size(90, 58);
    for (final p in [
      const Offset(45.1, 0),
      const Offset(0, 29.1),
      const Offset(-40, 25),
    ]) {
      expect(refractDockPoint(p, s, 1, -.9), p);
    }
    const p = Offset(10, -15);
    expect(refractDockPoint(p, s, 0, .7), p);
    expect(refractDockPoint(p, Size.zero, 1, .7), p);
  });
  test(
    'projection is symmetric and monotone inside the independently clipped rim',
    () {
      for (final size in [
        const Size(61, 58),
        const Size(83, 54),
        const Size(143, 58),
      ]) {
        for (final y in [-20.0, -13.0, 0.0, 10.0]) {
          double? previous;
          final clip = liquidContour(size, .83).toRRect(
            Rect.fromCenter(
              center: Offset.zero,
              width: size.width,
              height: size.height,
            ),
          );
          for (int j = -360; j <= 360; j++) {
            final p = Offset(j / 4, y);
            final projected = refractDockPoint(p, size, 1, .83);
            final opposite = refractDockPoint(Offset(-p.dx, y), size, 1, -.83);
            expect(projected.dx, closeTo(-opposite.dx, .00001));
            if (!clip.contains(p)) {
              previous = null;
              continue;
            }
            if (previous != null) {
              expect(projected.dx, greaterThan(previous));
              expect(projected.dx - previous, lessThan(1.55));
            }
            previous = projected.dx;
          }
        }
      }
    },
  );
}
