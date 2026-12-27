import 'dart:async';
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/dock_glass.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/render_stats.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'regression_test.dart' show RegressionDevice, open;
import 'render_stats_test.dart' show frame;

class FaultDevice extends RegressionDevice {
  int inits = 0, failures = 0, polls = 0, picks = 0;
  bool failPoll = false, failPicker = false, failPermission = false;
  Completer<void>? permission;
  final started = <MapData>[];
  final writes = <MapData>[];
  @override
  Future<dynamic> call(String action, [Object? data]) async {
    switch (action) {
      case 'init':
        if (++inits <= failures)
          throw PlatformException(code: 'init', message: '初始化中断');
      case 'status':
        polls++;
        if (failPoll) {
          failPoll = false;
          throw PlatformException(code: 'status', message: '状态读取中断');
        }
      case 'start':
        started.add(data as MapData);
        status = {
          'busy': true,
          'page': data['page'],
          'paused': false,
          'message': '运行中',
          'pct': 25,
          'log': '',
        };
        return {...status};
      case 'settings':
        writes.add(data as MapData);
    }
    return super.call(action, data);
  }

  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'pick') {
      picks++;
      if (failPicker) throw PlatformException(code: 'dialog', message: '选择中断');
    }
    if (action == 'permissions') {
      if (failPermission)
        throw PlatformException(code: 'permission', message: '未授权');
      await permission?.future;
      return true;
    }
    return super.native(action, data);
  }
}

Finder tab(int index) =>
    find.descendant(of: find.byType(Dock), matching: find.text(titles[index]));
Future<void> moveToStart(WidgetTester t, int page) async {
  await t.drag(
    find.byKey(PageStorageKey('page-$page')),
    const Offset(0, -1500),
  );
  await t.pumpAndSettle();
  expect(find.text('开始处理').hitTestable(), findsOneWidget);
}

Future<void> closeStudio(WidgetTester t) async {
  await t.pumpWidget(const SizedBox());
  await t.pump(const Duration(seconds: 4));
  expect(t.takeException(), isNull);
}

void main() {
  for (final page in [0, 1, 2, motionBlurPage]) {
    testWidgets('工具 $page 滚动后整个开始按钮可移出悬浮底栏并正常提交', (t) async {
      final api = FaultDevice();
      await open(t, api);
      if (page != 0) {
        await t.tap(tab(page));
        await t.pumpAndSettle();
      }
      await t.tap(find.text(page == 0 ? '选择图片' : '选择视频'));
      await t.pumpAndSettle();
      final start = find.ancestor(
        of: find.text('开始处理'),
        matching: find.byWidgetPredicate((w) => w is FilledButton),
      );
      final dock = find.byType(Dock);
      for (final height in [850.0, 620.0, 760.0]) {
        t.view.physicalSize = Size(390, height);
        await t.pumpAndSettle();
        await moveToStart(t, page);
        final button = t.getRect(start);
        expect(button.bottom, lessThan(t.getRect(dock).top));
        expect(button.top, greaterThan(0));
        expect(t.widget<Dock>(dock).selected, page);
      }
      await t.tap(start);
      await t.pump();
      expect(api.started.single['page'], page);
      expect(t.widget<Dock>(dock).selected, page);
      await closeStudio(t);
    });
  }
  testWidgets('启动异常连续两次后可重试，且只恢复一套页面', (t) async {
    final api = FaultDevice()..failures = 2;
    await open(t, api);
    for (var attempt = 0; attempt < 2; attempt++) {
      expect(find.byType(Dock), findsNothing);
      await t.tap(find.textContaining('重试'));
      await t.pumpAndSettle();
    }
    expect(api.inits, 3);
    expect(find.byType(Dock), findsOneWidget);
    expect(find.text('选择图片'), findsOneWidget);
    await closeStudio(t);
  });
  testWidgets('冷启动慢时保留原请求，准备好后自动进入首页', (t) async {
    final api = FaultDevice()..boot = Completer<void>();
    await open(t, api);
    await t.pump(const Duration(seconds: 11));
    expect(find.textContaining('重试'), findsNothing);
    await t.pump(const Duration(seconds: 1));
    await t.pumpAndSettle();
    expect(find.textContaining('可以继续等待'), findsOneWidget);
    api.boot!.complete();
    await t.pumpAndSettle();
    expect(api.inits, 1);
    expect(find.byType(Dock), findsOneWidget);
    expect(find.textContaining('重试'), findsNothing);
    await closeStudio(t);
  });
  for (final lateError in [false, true]) {
    testWidgets('慢启动重试后忽略首个请求的迟到结果，错误=$lateError', (t) async {
      final first = Completer<void>();
      final api = FaultDevice()..boot = first;
      await open(t, api);
      await t.pump(const Duration(seconds: 13));
      await t.pumpAndSettle();
      api.boot = Completer<void>();
      await t.tap(find.textContaining('重试'));
      await t.pumpAndSettle();
      expect(find.textContaining('正在重新读取'), findsOneWidget);
      expect(find.textContaining('重试'), findsNothing);
      if (lateError) {
        first.completeError(PlatformException(code: 'stale'));
      } else {
        first.complete();
      }
      await t.pumpAndSettle();
      expect(find.byType(Dock), findsNothing);
      expect(find.textContaining('stale'), findsNothing);
      await t.pump(const Duration(seconds: 12));
      await t.pumpAndSettle();
      expect(find.textContaining('可以继续等待'), findsOneWidget);
      api.boot!.complete();
      await t.pumpAndSettle();
      expect(api.inits, 2);
      expect(find.byType(Dock), findsOneWidget);
      await closeStudio(t);
    });
  }
  for (final step in ['boot', 'picker', 'permissions', 'poll']) {
    testWidgets('页面销毁后忽略迟到回包 $step', (t) async {
      final api = FaultDevice();
      if (step == 'boot') api.boot = Completer<void>();
      if (step == 'poll') {
        api.status = {
          'busy': true,
          'page': 1,
          'pct': 9,
          'paused': true,
          'message': '等待',
          'log': '',
        };
        api.nextStatus = Completer<MapData>();
      }
      final delayed = api.nextStatus;
      await open(t, api);
      if (step == 'picker' || step == 'permissions') {
        if (step == 'picker') api.picking = Completer<List<MapData>>();
        await t.tap(find.text('选择图片'));
        await t.pumpAndSettle();
        if (step == 'permissions') {
          api.permission = Completer<void>();
          await moveToStart(t, 0);
          await t.tap(find.text('开始处理'));
          await t.pump();
        }
      }
      if (step == 'poll') expect(api.polls, 1);
      await t.pumpWidget(const SizedBox());
      api.boot?.complete();
      api.picking?.complete([
        {'uri': 'content://late', 'name': 'late', 'size': 1},
      ]);
      api.permission?.complete();
      delayed?.complete({'busy': false, 'page': 1, 'message': '完成'});
      await t.pump(const Duration(seconds: 3));
      expect(api.started, isEmpty);
      expect(find.text('处理结果'), findsNothing);
      expect(t.takeException(), isNull);
    });
  }

  for (final page in [0, 1, 2, motionBlurPage]) {
    testWidgets('工具 $page 选择器失败重开、同一素材去重、权限等待期间连点只提交一次', (t) async {
      final api = FaultDevice()..failPicker = true;
      await open(t, api);
      if (page != 0) {
        await t.tap(tab(page));
        await t.pumpAndSettle();
      }
      final picker = find.text(page == 0 ? '选择图片' : '选择视频');
      await t.tap(picker);
      await t.pumpAndSettle();
      expect(find.text('正在读取素材…'), findsNothing);
      api.failPicker = false;
      final item = {'uri': 'content://item/1', 'name': '样本', 'size': 4312};
      api.picking = Completer<List<MapData>>()
        ..complete([
          item,
          {...item},
          {'uri': false},
        ]);
      await t.tap(picker);
      await t.pumpAndSettle();
      expect(api.picks, 2);
      await moveToStart(t, page);
      api.permission = Completer<void>();
      await t.tap(find.text('开始处理'));
      await t.pump();
      await t.tap(find.text('开始处理'), warnIfMissed: false);
      await t.pump();
      expect(api.started, isEmpty);
      api.permission!.complete();
      await t.pump();
      await t.pump(const Duration(milliseconds: 100));
      expect(api.started.single['page'], page);
      expect(api.started.single['files'], ['content://item/1']);
      await closeStudio(t);
    });
  }
  testWidgets('权限请求异常后保留已选素材并允许重新开始', (t) async {
    final api = FaultDevice()..failPermission = true;
    await open(t, api);
    await t.tap(find.text('选择图片'));
    await t.pumpAndSettle();
    await moveToStart(t, 0);
    await t.tap(find.text('开始处理'));
    await t.pumpAndSettle();
    expect(api.started, isEmpty);
    api.failPermission = false;
    await t.tap(find.text('开始处理'));
    await t.pump();
    expect(api.started.single['files'], ['content://test']);
    await closeStudio(t);
  });

  testWidgets('临时状态异常自动恢复，后台不轮询，恢复后不产生重复定时器', (t) async {
    final api = FaultDevice()..failPoll = true;
    api.status = {
      'busy': true,
      'page': 2,
      'paused': true,
      'pct': 34,
      'message': '运行中',
      'log': '',
    };
    await open(t, api);
    await t.pump(const Duration(seconds: 1));
    expect(api.polls, greaterThan(1));
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    final before = api.polls;
    await t.pump(const Duration(seconds: 12));
    expect(api.polls, before);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pump();
    expect(api.polls, before + 1);
    await t.pump(const Duration(milliseconds: 421));
    expect(api.polls, before + 2);
    await closeStudio(t);
  });

  testWidgets('未到防抖时间切后台，倍率保存一次并能重新读取', (t) async {
    final api = FaultDevice();
    await open(t, api);
    await t.tap(find.text('3×').first);
    await t.pump();
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    await t.pump(const Duration(seconds: 2));
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pump();
    final values =
        api.writes.where((w) => w.containsKey('extra')).single['extra']
            as MapData;
    expect(restoreOptions(values)['scale0'], 1);
    expect(restoreOptions(values)['scale1'], 0);
    await closeStudio(t);
  });

  for (final hz in [60, 90, 120, 144]) {
    testWidgets('$hz Hz 连续折返、双指接触、系统取消和再次拖动', (t) async {
      t.view.display.refreshRate = hz.toDouble();
      addTearDown(t.view.display.resetRefreshRate);
      final dt = Duration(microseconds: (1000000 / hz).round());
      final selected = <int>[];
      await t.pumpWidget(
        MaterialApp(
          home: Center(
            child: SizedBox(
              width: 324,
              child: Dock(selected: 1, onSelect: selected.add),
            ),
          ),
        ),
      );
      final pill = find.byKey(const ValueKey('selection-capsule'));
      final rest = t.getRect(pill);
      final finger = await t.startGesture(rest.center);
      await t.pumpAndSettle();
      final other = await t.startGesture(rest.center + const Offset(82, 0));
      await other.moveBy(const Offset(30, 0));
      await other.up();
      expect(selected, isEmpty);
      for (var i = 0; i < hz; i++) {
        final v = (i % 20 - 10).abs();
        final target = rest.center + Offset((v - 5) * 11.0, 0);
        await finger.moveTo(target);
        await t.pump(dt);
        final glass = t.widget<GlassSelection>(find.byType(GlassSelection));
        expect(glass.bend, inInclusiveRange(-1, 1));
        expect(t.getCenter(pill).dx, closeTo(target.dx, .001));
        expect(
          t.getSize(pill).width,
          inInclusiveRange(rest.width, rest.width * 1.6),
        );
      }
      await finger.cancel();
      await t.pumpAndSettle(dt);
      expect(selected, isEmpty);
      expect(t.getRect(pill), rest);
      final retry = await t.startGesture(rest.center);
      await retry.moveBy(const Offset(72, 0));
      await retry.up();
      await t.pumpAndSettle(dt);
      expect(selected, [2]);
      expect(t.binding.hasScheduledFrame, isFalse);
    });
    test('$hz Hz 帧预算临界值及采样窗口重置', () {
      final budget = (1000000 / hz).round();
      final stats = RenderStats();
      stats.record([
        frame(0, budget, budget),
        frame(100000, budget + 1, 1),
        frame(200000, 1, 50000),
      ], hz.toDouble());
      final values = stats.take()!;
      expect(values['frames'], 3);
      expect(values['over'], 2);
      expect(values['slow'], 1);
      expect(stats.take(), isNull);
    });
  }
}
