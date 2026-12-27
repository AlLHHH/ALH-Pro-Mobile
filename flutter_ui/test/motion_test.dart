import 'dart:async';
import 'dart:convert';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/dock_lens.dart';
import 'package:alh_mobile/widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'navigation_test.dart' show Device;

class Saved extends Device {
  Completer<void>? initDelay;
  MapData extras = {};
  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'init') {
      if (initDelay != null) await initDelay!.future;
      final response = await super.call(action, data);
      return <String, dynamic>{
        ...response,
        'extra': jsonEncode(extras),
        'status': {'busy': false, 'page': 0, 'log': 'sample log'},
      };
    }
    if (action == 'settings' && (data as MapData).containsKey('extra')) {
      extras = {...data['extra']};
    }
    return super.call(action, data);
  }
}

void main() {
  Future<Saved> start(WidgetTester t, {Saved? api, bool wait = true}) async {
    t.view.physicalSize = const Size(390, 850);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final device = api ?? Saved();
    await t.pumpWidget(Studio(engine: device));
    if (wait) await t.pumpAndSettle();
    return device;
  }

  Finder label(String text) =>
      find.descendant(of: find.byType(Dock), matching: find.text(text));
  Finder getPill() => find.byKey(const ValueKey('selection-capsule'));
  Future<void> tap(WidgetTester t, Finder f) async {
    await t.tap(f);
    await t.pumpAndSettle();
    expect(t.takeException(), isNull);
  }

  testWidgets('cold start centers the mark, then dismisses once', (t) async {
    t.view.padding = const FakeViewPadding(top: 44, bottom: 18);
    addTearDown(t.view.resetPadding);
    final device = Saved()..initDelay = Completer<void>();
    await start(t, api: device, wait: false);
    final mark = find.byKey(const ValueKey('launch-mark'));
    expect(t.getCenter(mark), const Offset(195, 425));
    expect(find.text('ALH Pro'), findsNothing);
    device.initDelay!.complete();
    await t.pump();
    await t.pump(const Duration(milliseconds: 170));
    expect(t.getCenter(mark).dx, 195);
    expect(t.getCenter(mark), const Offset(195, 425));
    expect(find.byKey(const ValueKey('launch-name')), findsNothing);
    expect(
      find.descendant(
        of: find.byType(AnimatedBuilder),
        matching: find.byKey(const ValueKey('launch-mark')),
      ),
      findsOneWidget,
    );
    await t.pumpAndSettle();
    expect(mark, findsNothing);
    await tap(t, label('设置'));
    expect(mark, findsNothing);
  });
  testWidgets(
    'stable press recognizer, release and capsule center across all four slots',
    (t) async {
      await start(t);
      for (final i in [3, 0, 1, 2, 0]) {
        final center = t.getCenter(label(titles[i]));
        final gesture = await t.startGesture(center);
        await t.pump();
        await t.pump(const Duration(milliseconds: 285));
        expect(t.getCenter(getPill()).dx, closeTo(center.dx, .15));
        expect(
          t.getCenter(getPill()).dy,
          closeTo(t.getCenter(find.byType(Dock)).dy, .1),
        );
        await gesture.up();
        await t.pumpAndSettle();
        expect(t.widget<Dock>(find.byType(Dock)).selected, i);
        expect(t.getCenter(getPill()).dx, closeTo(center.dx, .15));
      }
      final gesture = await t.startGesture(t.getCenter(label('图片放大')));
      await gesture.moveTo(t.getCenter(label('视频超分')));
      await t.pump();
      expect(
        t.getCenter(getPill()).dx,
        closeTo(t.getCenter(label('视频超分')).dx, .2),
      );
      await gesture.cancel();
      await t.pumpAndSettle();
      expect(
        t.getCenter(getPill()).dx,
        closeTo(t.getCenter(label('图片放大')).dx, .2),
      );
    },
  );
  testWidgets(
    'body drags never switch tabs, vertical scrolling and dock drag still work',
    (t) async {
      await start(t);
      final initial = t.getTopLeft(find.text('选择图片')).dy;
      final gesture = await t.startGesture(const Offset(328, 561));
      await gesture.moveBy(const Offset(-21, -15));
      await t.pump(const Duration(milliseconds: 14));
      await gesture.moveBy(const Offset(-19, -54));
      await t.pump(const Duration(milliseconds: 16));
      await gesture.moveBy(const Offset(-170, -297));
      await gesture.up();
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 0);
      expect(
        find.text('选择图片').evaluate().isEmpty ||
            t.getTopLeft(find.text('选择图片')).dy < initial,
        isTrue,
      );
      await t.drag(
        find.byKey(const ValueKey('active-page')),
        const Offset(-312, 0),
      );
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 0);
      await t.drag(label('图片放大'), const Offset(83, 0));
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
      await t.fling(
        find.byKey(const ValueKey('active-page')),
        const Offset(340, 0),
        1400,
      );
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
    },
  );
  testWidgets(
    'theme motion and glass preferences survive recreation independently',
    (t) async {
      final api = await start(t);
      await tap(t, label('设置'));
      expect(find.text('主题和样式'), findsOneWidget);
      expect(find.text('液态玻璃'), findsNothing);
      await tap(t, find.text('主题和样式'));
      await tap(t, find.text('丝滑回弹'));
      expect(api.extras['sliderBounce'], false);
      expect(api.extras['liquidGlass'], true);
      await tap(t, find.text('液态玻璃'));
      expect(api.extras['liquidGlass'], false);
      expect(api.extras['animations'], true);
      await tap(t, find.text('界面动画'));
      expect(api.extras['animations'], false);
      await t.pumpWidget(const SizedBox());
      await t.pumpWidget(Studio(engine: api));
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).glass, isFalse);
      expect(
        t.widget<BounceMotion>(find.byType(BounceMotion)).enabled,
        isFalse,
      );
      expect(
        MediaQuery.disableAnimationsOf(t.element(find.byType(Dock))),
        isTrue,
      );
      final log = t.widget<Panel>(
        find.byKey(const ValueKey('run-log-0'), skipOffstage: false),
      );
      expect(log.animate, isFalse);
      await t.tap(label('视频补帧'));
      await t.pump();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
      expect(find.byKey(const PageStorageKey('page-1')), findsOneWidget);
      await t.pumpAndSettle();
      // 编码选项展开后，日志卡片可能还未进入列表的构建范围。
      await t.scrollUntilVisible(
        find.byKey(const ValueKey('run-log-1')),
        220,
        scrollable: find
            .descendant(
              of: find.byKey(const PageStorageKey('page-1')),
              matching: find.byType(Scrollable),
            )
            .first,
      );
      await t.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('run-log-1'), skipOffstage: false),
        findsOneWidget,
      );
      expect(find.text('sample log'), findsNothing);
      expect(find.text('暂无运行记录', skipOffstage: false), findsOneWidget);
    },
  );
  testWidgets(
    'dragging refracts the capsule only and leaves labels in fixed slots',
    (t) async {
      await start(t);
      final anchors = [for (final name in titles) t.getCenter(label(name))];
      final before = t.getSize(getPill());
      final gesture = await t.startGesture(anchors[0]);
      await t.pump();
      await t.pump(const Duration(milliseconds: 175));
      await gesture.moveTo(Offset.lerp(anchors[1], anchors[2], .32)!);
      await t.pump();
      expect(t.getSize(getPill()).width, greaterThan(before.width));
      for (var i = 0; i < titles.length; i++) {
        expect(t.getCenter(label(titles[i])), anchors[i]);
      }
      await gesture.up();
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
      expect(t.getSize(getPill()), before);
      expect(t.getCenter(getPill()).dx, closeTo(anchors[1].dx, .2));
    },
  );

  testWidgets('quickly reversing inline expansion leaves one usable control', (
    t,
  ) async {
    await start(t);
    await t.tap(find.text('固定缩放'));
    await t.pump();
    await t.pump(const Duration(milliseconds: 120));
    await t.tap(find.text('自动').first);
    await t.pump(const Duration(milliseconds: 90));
    await tap(t, find.text('固定缩放'));
    expect(find.text('修复预缩比例'), findsOneWidget);
    await tap(t, find.text('75%'));
    await tap(t, find.text('关').first);
    expect(find.text('修复预缩比例'), findsNothing);
  });

  test('signed flow decays smoothly and is independent of display refresh', () {
    double glide(double hz) {
      double flow = 0;
      for (var frame = 0; frame < hz / 5; frame++) {
        flow = filterDockSpeed(flow, 4 / hz, 1 / hz);
      }
      return flow;
    }

    final right = glide(60);
    expect(right, greaterThan(.55));
    expect(glide(120), closeTo(right, .0001));
    expect(glide(90), closeTo(right, .0001));
    var reverse = filterDockSpeed(right, -.06, 1 / 120);
    expect(reverse, greaterThan(0));
    for (int i = 0; i < 10; i++) {
      final next = filterDockSpeed(reverse, -.06, 1 / 120);
      expect(next, lessThan(reverse));
      reverse = next;
    }
    expect(reverse, lessThan(0));
    for (int i = 0; i < 45; i++) {
      reverse = filterDockSpeed(reverse, 0, 1 / 120);
    }
    expect(reverse.abs(), lessThan(.001));
  });

  testWidgets(
    'native labels remain separate from icon paths and micro-moves do not jitter',
    (t) async {
      await start(t);
      final first = t.getCenter(label('图片放大'));
      final second = t.getCenter(label('视频补帧'));
      final g = await t.startGesture(first + const Offset(14, 0));
      await t.pump();
      await t.pump(const Duration(milliseconds: 184));
      await g.moveBy(second - first);
      await t.pump();
      final rest = t.getCenter(getPill());
      expect(rest.dx, closeTo(second.dx, .1));
      expect(
        find.descendant(of: find.byType(DockLens), matching: find.byType(Text)),
        findsNothing,
      );
      expect(
        find.descendant(
          of: find.byType(DockLens),
          matching: find.byWidgetPredicate(
            (w) => w is CustomPaint && w.painter is DockGlyph,
          ),
        ),
        findsNWidgets(titles.length),
      );
      for (int i = 0; i < 14; i++) {
        await g.moveBy(Offset(i.isEven ? -.4 : .4, 0));
        await t.pump(const Duration(milliseconds: 8));
        expect(t.getCenter(getPill()), rest);
      }
      await g.up();
      double last = t.widget<DockLens>(find.byType(DockLens)).depth;
      for (int i = 0; i < 28; i++) {
        await t.pump(const Duration(milliseconds: 16));
        final value = t.widget<DockLens>(find.byType(DockLens)).depth;
        expect(value, lessThanOrEqualTo(last));
        last = value;
      }
      expect(last, 0);
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
    },
  );

  testWidgets(
    'rapid retargeting, a second finger and vertical cancellation retain a single selection',
    (t) async {
      await start(t);
      for (final i in [1, 3, 0, 2, 1]) {
        await t.tap(label(titles[i]));
        await t.pump(const Duration(milliseconds: 57));
      }
      await t.pumpAndSettle();
      final name = label(titles[1]);
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
      final g = await t.startGesture(t.getCenter(name));
      final other = await t.startGesture(t.getCenter(label('设置')));
      await other.up();
      await g.moveBy(const Offset(2, -26));
      await g.up();
      await t.pumpAndSettle();
      expect(t.widget<Dock>(find.byType(Dock)).selected, 1);
      expect(t.getCenter(getPill()).dx, closeTo(t.getCenter(name).dx, .1));
    },
  );

  test('malformed style settings use enabled defaults', () {
    final s = restoreOptions({'animations': null, 'liquidGlass': 'never'});
    expect(s['animations'], true);
    expect(s['liquidGlass'], true);
    expect(s['sliderBounce'], true);
  });
}
