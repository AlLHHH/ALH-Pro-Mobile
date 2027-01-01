import 'dart:async';
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/widgets.dart' show Panel, Toggle;
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'navigation_test.dart' show Device;

class RegressionDevice extends Device {
  bool safeGraphics = false;
  MapData? hardware;
  int hardwareReads = 0;
  Completer<MapData>? probe;
  Completer<List<MapData>>? picking;
  bool cancelled = false;
  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'pick' && picking != null) return picking!.future;
    return super.native(action, data);
  }

  Object? extra = '{}';
  String usage = '0B';
  int cacheReads = 0;
  Completer<String>? nextUsage;
  Completer<MapData>? nextStatus;
  final answers = <Object?>[];
  MapData status = {'busy': false, 'page': 0, 'log': ''};
  Completer<void>? boot;
  void ask(int number) {
    status = {
      'busy': true,
      'paused': false,
      'message': '预检中',
      'pct': 5,
      'page': 2,
      'pending': '适配尺寸 $number',
      'approvalId': number,
      'log': '',
    };
  }

  @override
  Future<dynamic> call(String action, [Object? data]) async {
    switch (action) {
      case 'init':
        if (boot != null) await boot!.future;
        return <String, dynamic>{
          ...await super.call(action),
          'extra': extra,
          'safeGraphics': safeGraphics,
          'status': {...status},
          if (hardware != null) 'hardware': hardware,
        };
      case 'hardware':
        hardwareReads++;
        return probe == null ? hardware : await probe!.future;
      case 'logs':
        return '详细运行记录';
      case 'cache':
        cacheReads++;
        final pending = nextUsage;
        nextUsage = null;
        return pending == null ? usage : await pending.future;
      case 'status':
        final delayed = nextStatus;
        nextStatus = null;
        if (delayed != null) return delayed.future;
        return <String, dynamic>{...status};
      case 'answer':
        answers.add(data);
        status['pending'] = '';
        return true;
      case 'cancel':
        cancelled = true;
        return true;
      case 'pause':
        status['paused'] = data;
        return <String, dynamic>{...status};
      case 'settings':
        if ((data as MapData)['logs'] == true) status['log'] = '最新一条日志';
    }
    return super.call(action, data);
  }
}

Future<void> open(WidgetTester t, RegressionDevice api) async {
  t.view.physicalSize = const Size(390, 850);
  t.view.devicePixelRatio = 1;
  addTearDown(t.view.resetPhysicalSize);
  addTearDown(t.view.resetDevicePixelRatio);
  await t.pumpWidget(Studio(engine: api));
  await t.pumpAndSettle();
}

Future<void> tick(WidgetTester t) async {
  await t.pump(const Duration(milliseconds: 500));
  await t.pumpAndSettle();
}

void main() {
  Finder dockTab(int i) =>
      find.descendant(of: find.byType(Dock), matching: find.text(titles[i]));
  testWidgets('运动模糊同一百分比内刷新当前帧', (t) async {
    final api = RegressionDevice()..ask(1);
    api.status.addAll({
      'pending': '',
      'page': motionBlurPage,
      'pct': 80,
      'message': '1/1 运动模糊 第1152帧/共1440帧',
    });
    await open(t, api);
    expect(find.textContaining('第1152帧'), findsOneWidget);
    api.status['message'] = '1/1 运动模糊 第1153帧/共1440帧';
    await t.pump(const Duration(milliseconds: 180));
    await t.pump();
    expect(find.textContaining('第1153帧'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  test('处理时削弱动效默认关闭，已保存的开关保持原值', () {
    for (final input in [null, '{}', '{', '{"reduceMotionWhileProcessing":2}']) {
      expect(readOptions(input)['reduceMotionWhileProcessing'], isFalse);
    }
    for (final enabled in [true, false]) {
      final opts = readOptions('{"reduceMotionWhileProcessing":$enabled}');
      expect(opts['reduceMotionWhileProcessing'], enabled);
    }
  });

  testWidgets('异常启动保护只影响当次玻璃效果，首页不触发驱动探测', (t) async {
    final api = RegressionDevice()
      ..safeGraphics = true
      ..hardware = {'npuPending': true, 'gpuPending': true};
    await open(t, api);
    await t.pump(const Duration(seconds: 8));
    expect(api.hardwareReads, 0);
    expect(t.widget<Dock>(find.byType(Dock)).glass, isFalse);
    await t.pumpWidget(const SizedBox());
    api.safeGraphics = false;
    await open(t, api);
    expect(t.widget<Dock>(find.byType(Dock)).glass, isTrue);
    await t.tap(dockTab(settingsPage));
    await tick(t);
    expect(api.hardwareReads, greaterThan(0));
    await t.tap(dockTab(0));
    await t.pumpAndSettle();
    final after = api.hardwareReads;
    await t.pump(const Duration(seconds: 5));
    expect(api.hardwareReads, after);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('设置页未检测时只读取一次缓存，不轮询、不误报不可用，重进显示实际结果', (t) async {
    final api = RegressionDevice()
      ..hardware = {
        'cpuCores': 8,
        'gpuTested': false,
        'npuTested': false,
        'gpuReady': null,
        'npuReady': null,
      };
    api.prefs['backend'] = 3;
    await open(t, api);
    await t.tap(dockTab(settingsPage));
    await tick(t);
    await t.pump(const Duration(seconds: 20));
    expect(api.hardwareReads, 1);
    expect(find.text('GPU: 未检测'), findsOneWidget);
    expect(find.text('NPU: 未检测'), findsOneWidget);
    expect(find.text('CPU: 8 核'), findsOneWidget);
    expect(find.textContaining('未检测到可用硬件 NPU'), findsNothing);
    await t.tap(dockTab(0));
    await t.pumpAndSettle();
    api.hardware = {
      'cpuCores': 8,
      'gpuTested': true,
      'npuTested': true,
      'gpuReady': true,
      'npuReady': false,
    };
    await t.tap(dockTab(settingsPage));
    await tick(t);
    expect(api.hardwareReads, 2);
    expect(find.text('GPU: 可用'), findsOneWidget);
    expect(find.text('NPU: 不可用'), findsOneWidget);
    expect(find.textContaining('未检测到可用硬件 NPU'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('连续相同的硬件探测结果不重复重建底栏，完成后仍更新', (t) async {
    final api = RegressionDevice()
      ..hardware = {'npuPending': true, 'npuReady': false};
    await open(t, api);
    await t.tap(dockTab(settingsPage));
    await t.pumpAndSettle();
    final dock = t.widget<Dock>(find.byType(Dock));
    final reads = api.hardwareReads;
    api.hardware = {...api.hardware!};
    await t.pump(const Duration(milliseconds: 600));
    await t.pump();
    expect(api.hardwareReads, greaterThan(reads));
    expect(t.widget<Dock>(find.byType(Dock)), same(dock));
    api.hardware = {'npuPending': false, 'npuReady': false};
    await t.pump(const Duration(milliseconds: 600));
    await t.pumpAndSettle();
    expect(find.text('NPU: 不可用'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('探测中不误报 NPU 不可用，回前台后忽略过期硬件回包', (t) async {
    final api = RegressionDevice()
      ..hardware = {'npuPending': true, 'npuReady': false};
    api.prefs['backend'] = 3;
    await open(t, api);
    await t.tap(dockTab(settingsPage));
    await t.pumpAndSettle();
    expect(find.text('NPU: 检测中'), findsOneWidget);
    expect(find.textContaining('未检测到可用硬件 NPU'), findsNothing);
    final old = api.probe = Completer<MapData>();
    await t.pump(const Duration(milliseconds: 600));
    expect(api.hardwareReads, greaterThan(0));
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    await t.pump();
    api.probe = null;
    api.hardware = {'npuReady': true, 'npuLabel': 'LiteRT'};
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await tick(t);
    expect(find.text('NPU: 可用'), findsOneWidget);
    expect(find.byTooltip('LiteRT'), findsOneWidget);
    old.complete({'npuReady': false});
    await tick(t);
    expect(find.text('NPU: 可用'), findsOneWidget);
    expect(find.byTooltip('LiteRT'), findsOneWidget);
    final reads = api.hardwareReads;
    await t.pump(const Duration(seconds: 12));
    expect(api.hardwareReads, reads);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('slow import on another tab cannot lock pause or stop', (
    t,
  ) async {
    final api = RegressionDevice()..ask(9);
    api.status['pending'] = '';
    api.picking = Completer<List<MapData>>();
    await open(t, api);
    await t.tap(dockTab(0));
    await t.pumpAndSettle();
    await t.tap(find.text('选择图片'));
    await t.pumpAndSettle();
    expect(find.text('正在读取素材…'), findsOneWidget);
    await t.tap(dockTab(2));
    await t.pumpAndSettle();
    await t.ensureVisible(find.text('暂停'));
    await t.pumpAndSettle();
    await t.tap(find.text('暂停'));
    await t.pumpAndSettle();
    expect(api.status['paused'], isTrue);
    await t.tap(find.text('停止'));
    await t.pumpAndSettle();
    expect(api.cancelled, isTrue);
    api.picking!.complete([
      {'uri': 'content://test', 'name': 'A.png', 'size': 128},
    ]);
    await t.pumpAndSettle();
    expect(find.text('A.png'), findsNothing);
    await t.tap(dockTab(0));
    await t.pumpAndSettle();
    expect(find.text('A.png'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('video menu persists and audio is scoped to upscale page', (
    t,
  ) async {
    final api = RegressionDevice();
    await open(t, api);
    await t.tap(dockTab(2));
    await t.pumpAndSettle();
    await t.tap(find.text('分块大小'));
    await t.pumpAndSettle();
    await t.tap(find.text('256 × 256 px'));
    await t.pumpAndSettle();
    await t.ensureVisible(find.text('保留音频'));
    await t.pumpAndSettle();
    await t.tap(find.text('保留音频'));
    await tick(t);
    final saved = api.last['extra'];
    expect(saved['videoTile'], 2);
    expect(saved['keepAudio'], false);
    await t.tap(dockTab(1));
    await t.pumpAndSettle();
    expect(find.text('分块大小'), findsNothing);
    expect(find.text('保留音频'), findsNothing);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets(
    'processing keeps animations by default and respects live opt-in',
    (t) async {
      final api = RegressionDevice()..ask(18);
      api.status['pending'] = '';
      await open(t, api);
      bool reduced() => MediaQuery.of(
        t.element(find.byType(Dock, skipOffstage: false)),
      ).disableAnimations;
      expect(reduced(), isFalse);
      await t.tap(dockTab(settingsPage));
      await t.pumpAndSettle();
      await t.tap(find.text('主题和样式'));
      await t.pumpAndSettle();
      final row = find.widgetWithText(Toggle, '丝滑回弹');
      Switch bounce() =>
          t.widget(find.descendant(of: row, matching: find.byType(Switch)));
      expect(bounce().value, isTrue);
      expect(bounce().onChanged, isNotNull);
      final log = find.widgetWithText(Panel, '显示运行日志');
      final reduction = find.widgetWithText(Panel, '处理时削弱界面动效');
      expect(t.getTopLeft(reduction).dy, greaterThan(t.getTopLeft(log).dy));
      expect(
        find.descendant(of: reduction, matching: find.byType(Switch)),
        findsOneWidget,
      );
      for (final enable in [true, false, true]) {
        await t.tap(find.text('处理时削弱界面动效'));
        await t.pumpAndSettle();
        final stored = restoreOptions(api.last['extra']);
        expect(stored['reduceMotionWhileProcessing'], enable);
        expect(stored['sliderBounce'], true);
        expect(bounce().value, !enable);
        expect(bounce().onChanged == null, enable);
        expect(stored['animations'], true);
        expect(stored['liquidGlass'], true);
        expect(
          MediaQuery.of(t.element(find.text('处理时削弱界面动效'))).disableAnimations,
          enable,
        );
      }
      expect(reduced(), isTrue);
      api.status.addAll({'busy': false, 'message': '完成'});
      await tick(t);
      expect(bounce().value, isTrue);
      expect(bounce().onChanged, isNotNull);
      expect(reduced(), isFalse);
      await t.tap(find.byType(BackButton));
      await t.pumpAndSettle();
    },
  );

  testWidgets(
    'restored opt-out keeps motion while running, global setting wins',
    (t) async {
      final api = RegressionDevice()..ask(20);
      api.status['pending'] = '';
      api.extra = '{"reduceMotionWhileProcessing":false}';
      await open(t, api);
      expect(
        MediaQuery.of(t.element(find.byType(Dock))).disableAnimations,
        false,
      );
      await t.tap(dockTab(settingsPage));
      await t.pumpAndSettle();
      await t.tap(find.text('主题和样式'));
      await t.pumpAndSettle();
      await t.tap(find.text('界面动画'));
      await t.pumpAndSettle();
      await t.tap(find.byType(BackButton));
      await t.pumpAndSettle();
      api.status['busy'] = false;
      await tick(t);
      expect(
        MediaQuery.of(t.element(find.byType(Dock))).disableAnimations,
        true,
      );
    },
  );
  testWidgets('任务准备时尊重弱动效，暂停也停止进度条循环，随后显示真实进度', (t) async {
    for (final reduce in [true, false]) {
      final api = RegressionDevice()..ask(19);
      api.status.addAll({'pending': '', 'pct': 0, 'paused': !reduce});
      api.extra = '{"reduceMotionWhileProcessing":$reduce}';
      await open(t, api);
      await t.drag(
        find.byKey(const PageStorageKey('page-2')),
        const Offset(0, -1050),
      );
      await t.pumpAndSettle();
      double? value() => t
          .widget<LinearProgressIndicator>(find.byType(LinearProgressIndicator))
          .value;
      expect(value(), 0);
      expect(t.binding.hasScheduledFrame, isFalse);
      if (!reduce) {
        api.status['paused'] = false;
        await t.pump(const Duration(milliseconds: 600));
        await t.pump();
        expect(value(), isNull);
      }
      api.status['pct'] = 32;
      await tick(t);
      expect(value(), .32);
      await t.pumpWidget(const SizedBox());
    }
  });

  testWidgets(
    'output rate stays right aligned, speed follows status and never migrates to another tool',
    (t) async {
      final api = RegressionDevice()..ask(55);
      api.status.addAll({
        'pending': '',
        'outputRate': '输出 119.88 fps',
        'speed': '平均 2.4 帧/秒',
      });
      await open(t, api);
      final owner = find.byKey(const ValueKey('active-job-2'));
      await t.drag(
        find.byKey(const PageStorageKey('page-2')),
        const Offset(0, -1050),
      );
      await t.pumpAndSettle();
      final rate = find.text('输出 119.88 fps');
      final title = find.descendant(of: owner, matching: find.text('视频超分'));
      // The Expanded title and trailing cell can touch, but must never overlap.
      expect(
        t.getRect(rate).left,
        greaterThanOrEqualTo(t.getRect(title).right),
      );
      expect(t.widget<Text>(rate).textAlign, TextAlign.end);
      expect(t.getRect(rate).right, closeTo(t.getRect(owner).right - 16, .1));
      expect(find.text('平均 2.4 帧/秒'), findsOneWidget);
      api.status['speed'] = '平均 3.5 帧/秒';
      await tick(t);
      expect(find.text('平均 3.5 帧/秒'), findsOneWidget);
      api.status['paused'] = true;
      await tick(t);
      expect(find.text('平均 3.5 帧/秒'), findsNothing);
      expect(rate, findsOneWidget);
      await t.tap(dockTab(0));
      await t.pumpAndSettle();
      expect(rate, findsNothing);
      await t.pumpWidget(const SizedBox.shrink());
    },
  );
  for (final owner in [0, 1, 2]) {
    testWidgets(
      'tool $owner owns its logs and controls while the other tools can prepare input',
      (t) async {
        final api = RegressionDevice()..ask(70);
        api.status.addAll({'pending': '', 'page': owner, 'log': '当前任务明细'});
        await open(t, api);
        for (final i in [0, 1, 2].where((p) => p != owner)) {
          await t.tap(dockTab(i));
          await t.pumpAndSettle();
          final banner = find.byKey(ValueKey('other-job-$i'));
          expect(banner, findsOneWidget);
          expect(find.text('${titles[owner]}处理中'), findsOneWidget);
          expect(find.text('暂停'), findsNothing);
          expect(find.text('当前任务明细'), findsNothing);
          await t.tap(find.text(i == 0 ? '选择图片' : '选择视频'));
          await t.pumpAndSettle();
          await t.tap(find.text('3×').first);
          await tick(t);
          expect(api.calls, contains('pick'));
          await t.drag(
            find.byKey(PageStorageKey('page-$i')),
            const Offset(0, -1150),
          );
          await t.pumpAndSettle();
          expect(banner.hitTestable(), findsOneWidget);
          final button = find.ancestor(
            of: find.text('开始处理'),
            matching: find.byWidgetPredicate((w) => w is FilledButton),
          );
          expect(t.widget<FilledButton>(button).onPressed, isNull);
          await t.tap(find.text('开始处理'));
          await t.pump();
          expect(api.calls, isNot(contains('permissions')));
          await t.tap(banner);
          await t.pumpAndSettle();
          expect(find.byKey(ValueKey('other-job-$owner')), findsNothing);
          await t.drag(
            find.byKey(PageStorageKey('page-$owner')),
            const Offset(0, -850),
          );
          await t.pumpAndSettle();
          expect(find.text('暂停'), findsOneWidget);
          expect(find.text('当前任务明细'), findsOneWidget);
        }
        final off = (owner + 1) % 3;
        await t.tap(dockTab(off));
        await t.pumpAndSettle();
        api.status.addAll({'busy': false, 'message': '完成'});
        await tick(t);
        expect(find.byKey(ValueKey('other-job-$off')), findsNothing);
        expect(find.text('处理结果'), findsNothing);
        final available = find.ancestor(
          of: find.text('开始处理'),
          matching: find.byWidgetPredicate((w) => w is FilledButton),
        );
        expect(t.widget<FilledButton>(available).onPressed, isNotNull);
        await t.pumpWidget(const SizedBox());
      },
    );
  }
  testWidgets(
    'processing cache refreshes while visible and ignores stale reads',
    (t) async {
      final api = RegressionDevice()..ask(90);
      api.status['pending'] = '';
      await open(t, api);
      final old = Completer<String>();
      api.nextUsage = old;
      await t.tap(dockTab(settingsPage));
      await t.pumpAndSettle();
      await t.ensureVisible(find.text('缓存占用'));
      api.usage = '3MB';
      final before = api.cacheReads;
      for (int i = 0; i < 5; i++) {
        await t.pump(const Duration(milliseconds: 430));
      }
      expect(api.cacheReads, before + 1);
      await t.pumpAndSettle();
      expect(find.text('3MB'), findsOneWidget);
      old.complete('1MB');
      await t.pumpAndSettle();
      expect(find.text('1MB'), findsNothing);
      api.status['busy'] = false;
      api.status['message'] = '完成';
      api.usage = '0B';
      await tick(t);
      expect(find.text('0B'), findsOneWidget);
      await t.pumpWidget(const SizedBox());
    },
  );
  testWidgets('settings stay editable during export except cleanup and reset', (
    t,
  ) async {
    final api = RegressionDevice()
      ..ask(71)
      ..battery = true
      ..notifications = true;
    api.status['pending'] = '';
    await open(t, api);
    await t.tap(dockTab(settingsPage));
    await t.pumpAndSettle();
    await t.ensureVisible(find.text('全速'));
    await t.pumpAndSettle();
    await t.tap(find.text('全速'));
    await tick(t);
    expect(api.last['gear'], 3);
    await t.ensureVisible(find.text('清理缓存'));
    await t.pumpAndSettle();
    await t.tap(find.text('清理缓存'));
    await t.pumpAndSettle();
    expect(find.byType(AlertDialog), findsNothing);
    expect(find.text('任务结束后可用'), findsWidgets);
    expect(api.status['busy'], true);
    await t.pumpWidget(const SizedBox());
  });
  test(
    'invalid saved options fall back per key, keeping valid fractional sliders',
    () {
      final restored = restoreOptions({
        'scale2': -2,
        'scale1': 2,
        'dedup': 'yes',
        'algo': -1,
        'denoise': 4,
        'sceneCut': 40.5,
        'fps': 23.9,
        'sad': 2.6,
        'ssim': .998,
        'hi': 3,
        'lo': 10,
        'frac': double.nan,
        'thr': .9,
        'jpeg': null,
        'detail': '30',
        'deblur': 61,
        'smart': 99,
        'anime': 4,
        'mode': 1,
        'scene': false,
        'export2': 3,
      });
      expect(restored, {
        ...defaults,
        'scale1': 2,
        'fps': 23.9,
        'sad': 2.6,
        'ssim': .998,
        'lo': 10,
        'deblur': 61,
        'anime': 4,
        'mode': 1,
        'scene': false,
        'export2': 3,
      });
    },
  );
  for (final broken in ['{"scale2":', '[]', 'null', null]) {
    testWidgets(
      'damaged options ($broken, ${broken.runtimeType}) do not permanently block startup',
      (t) async {
        await open(t, RegressionDevice()..extra = broken);
        expect(find.byType(Dock), findsOneWidget);
        expect(find.textContaining('重试'), findsNothing);
      },
    );
  }
  testWidgets(
    'closing before initialization does not create a ticker in dispose',
    (t) async {
      final api = RegressionDevice()..boot = Completer<void>();
      await t.pumpWidget(Studio(engine: api));
      await t.pumpWidget(const SizedBox());
      api.boot!.complete();
      await t.pump();
      expect(t.takeException(), isNull);
    },
  );
  test('the entire valid saved form survives a restart', () {
    final values = <String, dynamic>{
      ...defaults,
      'blurAlgorithm': 1,
      'blurRate': 41,
      'blurBlend': 67,
      'blurDirection': 1,
      'codec3': 2,
      'export3': 3,
      for (final key in defaults.keys)
        if (defaults[key] is bool) key: !(defaults[key] as bool),
      'scale0': 2,
      'scale1': 1,
      'scale2': 2,
      'jpeg': 1,
      'export1': 3,
      'export2': 3,
      'videoSharpen': 29,
      'videoTile': 4,
      'sceneCut': 70,
      'mode': 2,
      'smart': 1,
      'anime': 3,
      'algo': 3,
      'fps': 24.1,
      'sad': 1.5,
      'ssim': .992,
      'hi': 16,
      'lo': 7,
      'frac': .52,
      'thr': .245,
      'denoise': 3,
      'clarity': 1,
      'sharpen': 2,
      'unsharp': 3,
      'dehaze': 4,
      'detail': 5,
      'deblur': 6,
    };
    expect(restoreOptions(values), values);
  });
  testWidgets('an external stop or timeout clears only the current approval', (
    t,
  ) async {
    final api = RegressionDevice()..ask(51);
    await open(t, api);
    expect(find.text('适配尺寸 51'), findsOneWidget);
    api.status = {'busy': false, 'page': 2, 'message': '已停止', 'pending': ''};
    await tick(t);
    expect(find.text('确认超分尺寸'), findsNothing);
    expect(find.text('处理结果'), findsOneWidget);
    expect(api.answers, isEmpty);
    await t.tap(find.text('知道了'));
    await tick(t);
    expect(find.text('处理结果'), findsNothing);
  });
  testWidgets('compatible dimensions apply only to the current video', (
    t,
  ) async {
    final api = RegressionDevice()..ask(27);
    api.status['hasCompatibleSize'] = true;
    await open(t, api);
    await t.tap(find.text('本机兼容'));
    await tick(t);
    expect(api.answers, [
      {'id': 27, 'accepted': true, 'compatible': true},
    ]);
    api.ask(28);
    await tick(t);
    expect(find.text('本机兼容'), findsNothing);
    await t.tap(find.text('按此尺寸处理'));
    await tick(t);
    expect(api.answers.last, {'id': 28, 'accepted': true});
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('a replaced prompt never approves the wrong resize', (t) async {
    final api = RegressionDevice()..ask(1);
    await open(t, api);
    api.ask(2);
    await tick(t);
    expect(find.text('适配尺寸 2'), findsOneWidget);
    expect(api.answers, isEmpty);
    await t.tap(find.text('按此尺寸处理'));
    await tick(t);
    expect(api.answers, [
      {'id': 2, 'accepted': true},
    ]);
    expect(api.calls.where((s) => s == 'screen'), hasLength(1));
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('a pre-pause poll cannot undo a newer control response', (t) async {
    final api = RegressionDevice()..ask(3);
    api.status['pending'] = '';
    await open(t, api);
    await t.ensureVisible(find.text('暂停').first);
    await t.pumpAndSettle();
    final stale = {...api.status};
    final response = api.nextStatus = Completer<MapData>();
    await t.pump(const Duration(milliseconds: 500));
    expect(api.nextStatus, isNull);
    await t.tap(find.text('暂停').first);
    await t.pump();
    await t.pump();
    expect(find.text('继续'), findsWidgets);
    response.complete(stale);
    await t.pump();
    await t.pump();
    expect(find.text('继续'), findsWidgets);
    api.status['message'] = '已暂停';
    await tick(t);
    expect(find.text('已暂停'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('progress updates preserve the dock, options and unchanged logs', (t) async {
    final api = RegressionDevice()..ask(4);
    api.status.addAll({'pending': '', 'log': '首次任务记录'});
    await open(t, api);
    await t.ensureVisible(find.text('暂停').first);
    await t.pumpAndSettle();
    final dock = t.widget<Dock>(find.byType(Dock));
    final log = find.byKey(const ValueKey('run-log-2'));
    final panel = t.widget<Panel>(log);
    api.status.addAll({'pct': 41, 'message': '超分第 7 帧'});
    await tick(t);
    expect(find.text('超分第 7 帧'), findsOneWidget);
    expect(t.widget<Dock>(find.byType(Dock)), same(dock));
    expect(t.widget<Panel>(log), same(panel));
    api.status['log'] = '任务已更新';
    await tick(t);
    expect(t.widget<Panel>(log), isNot(same(panel)));
    expect(t.widget<Dock>(find.byType(Dock)), same(dock));
    await t.pumpWidget(const SizedBox());
  });
  testWidgets(
    'pause and resume reflect the native reply before the next poll',
    (t) async {
      final api = RegressionDevice()..ask(3);
      api.status['pending'] = '';
      await open(t, api);
      await t.ensureVisible(find.text('暂停').first);
      await t.pumpAndSettle();
      await t.tap(find.text('暂停').first);
      await t.pump();
      await t.pump();
      expect(find.text('继续'), findsWidgets);
      expect(find.textContaining('未完成的任务需重新处理'), findsOneWidget);
      expect(find.textContaining('已保存的成品会保留'), findsOneWidget);
      await t.tap(find.text('继续').first);
      await t.pump();
      await t.pump();
      expect(find.text('暂停'), findsWidgets);
      expect(find.textContaining('未完成的任务需重新处理'), findsNothing);
      await t.pumpWidget(const SizedBox());
    },
  );
  testWidgets(
    'cold start with no owner retains scoped logs and exposes an empty log card',
    (t) async {
      final api = RegressionDevice();
      api.status.addAll({
        'page': -1,
        'history': ['上次图片任务', '上次补帧任务', ''],
      });
      await open(t, api);
      for (int i = 0; i < 3; i++) {
        await t.tap(dockTab(i));
        await t.pumpAndSettle();
        final panel = find.byKey(ValueKey('run-log-$i'));
        await t.scrollUntilVisible(
          panel,
          220,
          scrollable: find
              .descendant(
                of: find.byKey(PageStorageKey('page-$i')),
                matching: find.byType(Scrollable),
              )
              .first,
        );
        await t.pumpAndSettle();
        expect(panel, findsOneWidget);
        expect(find.text('上次图片任务'), i == 0 ? findsWidgets : findsNothing);
        expect(find.text('上次补帧任务'), i == 1 ? findsWidgets : findsNothing);
        if (i == 2) {
          expect(find.text('暂无运行记录'), findsOneWidget);
          await t.ensureVisible(find.text('查看日志'));
          await t.pumpAndSettle();
          await t.tap(find.text('查看日志'));
          await t.pumpAndSettle();
          expect(find.text('详细运行记录'), findsWidgets);
          expect(find.text('版本 $fallbackVersion'), findsOneWidget);
        }
      }
    },
  );
  testWidgets(
    'hidden logs stay hidden across restart until the user enables them',
    (t) async {
      final api = RegressionDevice();
      api.prefs['logs'] = false;
      api.status.addAll({
        'page': -1,
        'history': ['不应显示', '', ''],
      });
      await open(t, api);
      expect(
        find.byKey(const ValueKey('run-log-0'), skipOffstage: false),
        findsNothing,
      );
      expect(find.text('不应显示'), findsNothing);
    },
  );
  testWidgets('turning logs on reloads existing lines without starting a job', (
    t,
  ) async {
    final api = RegressionDevice();
    api.prefs['logs'] = false;
    await open(t, api);
    Finder tab(String label) =>
        find.descendant(of: find.byType(Dock), matching: find.text(label));
    await t.tap(tab('设置'));
    await t.pumpAndSettle();
    await t.tap(find.text('主题和样式'));
    await t.pumpAndSettle();
    final switchLabel = find.text('显示运行日志');
    await t.ensureVisible(switchLabel);
    await t.pumpAndSettle();
    await t.tap(switchLabel);
    await t.pumpAndSettle();
    await t.tap(find.byType(BackButton));
    await t.pumpAndSettle();
    await t.tap(tab('图片放大'));
    await t.pumpAndSettle();
    expect(find.text('最新一条日志'), findsWidgets);
    expect(find.text('处理结果'), findsNothing);
  });
}
