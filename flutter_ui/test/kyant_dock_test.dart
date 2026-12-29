import 'dart:async';
import 'package:alh_mobile/kyant_dock.dart';
import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  const channel = MethodChannel('alh/kyant');
  late DockSource source;
  final messenger =
      TestWidgetsFlutterBinding.ensureInitialized().defaultBinaryMessenger;
  const fallback = ValueKey('compatibility-glass');
  setUp(() => source = DockSource());
  tearDown(() {
    messenger.setMockMethodCallHandler(channel, null);
    source.dispose();
  });

  Widget fixture({
    double progress = 0,
    double x = 40,
    double bend = 0,
    double pixelRatio = 2,
    Color page = Colors.red,
  }) => MaterialApp(
    home: Center(
      child: SizedBox(
        width: 320,
        height: 248,
        child: Stack(
          fit: StackFit.expand,
          children: [
            DockPage(
              source: source,
              child: ColoredBox(color: page),
            ),
            Positioned(
              left: 14,
              right: 14,
              bottom: 14,
              height: 56,
              child: KyantDock(
                source: source,
                extent: const Size(292, 56),
                pixelRatio: pixelRatio,
                rect: Rect.fromCenter(
                  center: Offset(x, 28),
                  width: 71 * (1 + .25 * progress),
                  height: 48 + 12 * progress,
                ),
                pressure: progress,
                bend: bend,
                dark: false,
                fallback: const ColoredBox(key: fallback, color: Colors.blue),
              ),
            ),
          ],
        ),
      ),
    ),
  );

  Future<void> drain(WidgetTester t, bool Function() done) async {
    for (var i = 0; i < 50 && !done(); i++) {
      await t.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 5)),
      );
      await t.pump(const Duration(milliseconds: 16));
    }
    await t.pump();
    expect(done(), isTrue);
  }

  testWidgets('原生首次绘制只取底栏后的页面，拖动复用背景和符号，空闲停止提交', (t) async {
    final frames = <Map>[];
    final closed = <int>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') {
        expect(call.arguments, {'width': 640, 'height': 168});
        return 42;
      }
      if (call.method == 'close') {
        closed.add(call.arguments['id']);
        return null;
      }
      frames.add(call.arguments);
      return true;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.isNotEmpty);
    expect(t.widget<Texture>(find.byType(Texture)).textureId, 42);
    expect(find.byKey(fallback), findsNothing);
    expect(frames.single['pageWidth'], 320);
    expect(frames.single['pageHeight'], 84);
    expect(frames.single['page'].length, 320 * 84 * 4);
    expect(frames.single['page'].take(4), [244, 67, 54, 255]);
    final symbols = frames.single['symbols'] as List<int>;
    expect(symbols.length, 640 * 168 * 4);
    // At 2x, the centres of the icon and text are at y=69 and y=105.
    // Both go through Kyant's original lens, with clear space in between.
    bool ink(int y0, int y1) =>
        symbols.getRange(y0 * 640 * 4, y1 * 640 * 4).any((c) => c != 0);
    expect(ink(48, 89), isTrue);
    expect(ink(90, 93), isFalse);
    expect(ink(96, 116), isTrue);
    await t.pumpWidget(fixture(progress: .8, x: 95));
    await drain(t, () => frames.length >= 2);
    expect(frames.last['x'], 95);
    expect(frames.last['pressure'], .8);
    expect(frames.last.containsKey('symbols'), isFalse);
    expect(frames.last.containsKey('page'), isFalse);
    await t.pumpWidget(fixture(progress: .8, x: 95, page: Colors.green));
    await drain(t, () => frames.length >= 3);
    expect(frames.last['page'].take(4), [76, 175, 80, 255]);
    expect(frames.last.containsKey('symbols'), isFalse);
    final count = frames.length;
    await t.pump(const Duration(seconds: 3));
    expect(frames.length, count);
    await t.pumpWidget(const SizedBox());
    expect(closed, [42]);
  });

  testWidgets('同一位置转向时刷新原生轮廓与高光，不重传背景和符号', (t) async {
    final frames = <Map>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 307;
      if (call.method == 'frame') frames.add(call.arguments);
      return true;
    });
    await t.pumpWidget(fixture(x: 140, progress: 1));
    await drain(t, () => frames.length == 1);
    for (final bend in [.65, -.65, 0.0]) {
      await t.pumpWidget(fixture(x: 140, progress: 1, bend: bend));
      await t.pump();
      expect(frames.last['bend'], bend);
      expect(frames.last['x'], 140);
      expect(frames.last.containsKey('page'), isFalse);
      expect(frames.last.containsKey('symbols'), isFalse);
    }
    expect(frames, hasLength(4));
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('仅放大和归位也在构建期发送，忙时合并为最新静止帧', (t) async {
    final frames = <Map>[];
    final phases = <SchedulerPhase>[];
    final busy = Completer<bool>();
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 306;
      if (call.method != 'frame') return null;
      frames.add(call.arguments);
      phases.add(t.binding.schedulerPhase);
      return frames.length == 2 ? busy.future : true;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.length == 1);
    await t.pumpWidget(fixture(progress: 1));
    expect(phases.last, SchedulerPhase.persistentCallbacks);
    expect(frames.last['h'], 60);
    expect(frames.last['trayScale'], closeTo(1 + 8 / 292, .00001));
    expect(frames.last['symbolScale'], 1.12);
    await t.pumpWidget(fixture(progress: .4));
    await t.pumpWidget(fixture());
    expect(frames, hasLength(2));
    busy.complete(true);
    await drain(t, () => frames.length == 3);
    expect(frames.last['pressure'], 0);
    expect(frames.last['h'], 48);
    expect(frames.last['symbolScale'], 1);
    expect(frames.last['trayScale'], 1);
    expect(frames.last.containsKey('symbols'), isFalse);
    expect(frames.last.containsKey('page'), isFalse);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('移动时在绘制前提交位置，原生忙时只保留最后一次反向位移', (t) async {
    final frames = <Map>[];
    final phases = <SchedulerPhase>[];
    final held = Completer<bool>();
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 304;
      if (call.method != 'frame') return null;
      frames.add(call.arguments);
      phases.add(t.binding.schedulerPhase);
      if (frames.length == 2) return held.future;
      return true;
    });
    Widget at(double x) => fixture(x: x, pixelRatio: 2.623);
    await t.pumpWidget(at(40));
    await drain(t, () => frames.length == 1);
    await t.pumpWidget(at(41));
    expect(phases.last, SchedulerPhase.persistentCallbacks);
    expect(frames.last['x'], 41);
    expect(frames.last['scaleX'], (320 * 2.623).round() / 320);
    expect(frames.last['scaleY'], (84 * 2.623).round() / 84);
    await t.pumpWidget(at(95));
    await t.pumpWidget(at(140));
    await t.pumpWidget(at(62.25));
    expect(frames, hasLength(2));
    held.complete(true);
    await drain(t, () => frames.length == 3);
    expect(frames.last['x'], 62.25);
    expect(frames.last.containsKey('page'), isFalse);
    expect(frames.last.containsKey('symbols'), isFalse);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('渲染中途异步失败时释放纹理并切回兼容玻璃，不重放滞留的拖动', (t) async {
    final closed = <int>[];
    final busy = Completer<bool>();
    var frames = 0;
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 305;
      if (call.method == 'frame' && ++frames == 2) return busy.future;
      if (call.method == 'close') closed.add(call.arguments['id']);
      return true;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => find.byType(Texture).evaluate().isNotEmpty);
    await t.pumpWidget(fixture(x: 85));
    await t.pumpWidget(fixture(x: 163));
    expect(closed, isEmpty);
    expect(find.byType(Texture), findsOneWidget);
    busy.completeError(PlatformException(code: 'draw'));
    await t.pumpAndSettle();
    expect(frames, 2);
    expect(find.byKey(fallback), findsOneWidget);
    expect(closed, [305]);
    await t.pumpWidget(const SizedBox());
    expect(closed, [305]);
  });

  testWidgets('内容不变的重绘不重复传输背景，换底色时仍传新像素', (t) async {
    final frames = <Map>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 301;
      if (call.method == 'frame') frames.add(call.arguments);
      return true;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.length == 1);
    for (var i = 0; i < 10; ++i) {
      source.invalidate();
      await t.pump();
      await t.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 8)),
      );
    }
    await t.pump();
    expect(frames, hasLength(1));
    source.invalidate();
    await t.pumpWidget(fixture(x: 91, progress: .6));
    await drain(t, () => frames.length > 1);
    expect(frames.last['x'], 91);
    expect(frames.last.containsKey('page'), isFalse);
    await t.pumpWidget(fixture(x: 91, progress: .6, page: Colors.green));
    await drain(t, () => frames.length >= 3);
    expect(frames.last['page'].take(4), [76, 175, 80, 255]);
    expect(frames.where((f) => f.containsKey('symbols')), hasLength(1));
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('纹理丢失暂停发送，恢复后即便背景相同也强制重传', (t) async {
    final frames = <Map>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 302;
      if (call.method == 'frame') frames.add(call.arguments);
      return frames.length != 2;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.length == 1);
    await t.pumpWidget(fixture(x: 160));
    await drain(t, () => frames.length == 2);
    source.invalidate();
    await t.pumpWidget(fixture(x: 180));
    expect(frames, hasLength(2));
    expect(find.byKey(fallback), findsOneWidget);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await drain(t, () => frames.length == 3);
    expect(frames.last.keys, containsAll(['symbols', 'page']));
    expect(frames.last['x'], 180);
    expect(find.byType(Texture), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('同时滚动和拖动，每个刷新周期至多提交一次并且最后画面正确', (t) async {
    final frames = <Map>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 303;
      if (call.method == 'frame') frames.add(call.arguments);
      return true;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.length == 1);
    for (var i = 1; i <= 6; i++) {
      final before = frames.length;
      await t.pumpWidget(
        fixture(
          x: 40 + i * 10.0,
          progress: 1,
          // A repeated color could match an older readback at the final x.
          page: Color.fromARGB(255, 40 + i, 150, 220),
        ),
      );
      // Submit the last movement while the penultimate read may still be in flight.
      if (i != 5) {
        await t.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 12)),
        );
      }
      expect(frames.length - before, lessThanOrEqualTo(1));
    }
    Iterable<int> lastPixel() =>
        (frames.lastWhere((f) => f.containsKey('page'))['page'] as List<int>)
            .take(4);
    await drain(t, () => frames.last['x'] == 100 && lastPixel().first == 46);
    expect(lastPixel(), orderedEquals([46, 150, 220, 255]));
    expect(frames.where((f) => f.containsKey('symbols')), hasLength(1));
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('关闭后才收到原生纹理句柄也要释放，不能抢回新底栏', (t) async {
    final open = Completer<int>();
    final closed = <int>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return open.future;
      if (call.method == 'close') closed.add(call.arguments['id']);
      return null;
    });
    await t.pumpWidget(fixture());
    await t.pumpWidget(const SizedBox());
    open.complete(11);
    await t.pumpAndSettle();
    expect(closed, [11]);
  });

  testWidgets('高密度设备限制符号缓冲，原生绘制超时安全回退', (t) async {
    final draw = Completer<bool>();
    final calls = <String>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      calls.add(call.method);
      if (call.method == 'open') {
        expect(call.arguments, {'width': 1040, 'height': 273});
        return 77;
      }
      if (call.method == 'frame') return draw.future;
      return null;
    });
    await t.pumpWidget(fixture(pixelRatio: 5));
    await drain(t, () => calls.contains('frame'));
    await t.pump(const Duration(seconds: 4));
    draw.complete(true);
    await t.pumpAndSettle();
    expect(find.byKey(fallback), findsOneWidget);
    expect(calls, ['open', 'frame', 'close']);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('无原生支持保留兼容层，渲染失败后关闭纹理且停止重试', (t) async {
    await t.pumpWidget(fixture());
    await t.pumpAndSettle();
    expect(find.byKey(fallback), findsOneWidget);
    await t.pumpWidget(const SizedBox());
    final calls = <String>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      calls.add(call.method);
      if (call.method == 'open') return 4;
      if (call.method == 'frame') throw PlatformException(code: 'draw');
      return null;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => calls.contains('close'));
    source.invalidate();
    await t.pumpAndSettle();
    expect(find.byKey(fallback), findsOneWidget);
    expect(calls, ['open', 'frame', 'close']);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('原生绘制未返回时合并请求，恢复前台后重新提交完整图层', (t) async {
    final first = Completer<bool>();
    final frames = <Map>[];
    messenger.setMockMethodCallHandler(channel, (call) async {
      if (call.method == 'open') return 7;
      if (call.method == 'frame') {
        frames.add(call.arguments);
        if (frames.length == 1) return first.future;
        return true;
      }
      return null;
    });
    await t.pumpWidget(fixture());
    await drain(t, () => frames.isNotEmpty);
    await t.pumpWidget(fixture(progress: .3, x: 71));
    await t.pumpWidget(fixture(progress: .8, x: 120));
    await t.pumpWidget(fixture(progress: 1, x: 170));
    expect(frames.length, 1);
    first.complete(true);
    await drain(t, () => frames.length == 2);
    expect(frames.last['x'], 170);
    expect(frames.last.containsKey('page'), isFalse);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    source.invalidate();
    await t.pump(const Duration(seconds: 1));
    expect(frames.length, 2);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await drain(t, () => frames.length == 3);
    expect(frames.last['id'], 7);
    expect(frames.last.containsKey('page'), isTrue);
    expect(frames.last.containsKey('symbols'), isTrue);
    await t.pumpWidget(const SizedBox());
  });
}
