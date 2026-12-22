import 'dart:async';
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'navigation_test.dart' show Device;

class RegressionDevice extends Device {
  Object? extra = '{}';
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
          'status': {...status},
        };
      case 'status':
        return <String, dynamic>{...status};
      case 'answer':
        answers.add(data);
        status['pending'] = '';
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
  testWidgets('settings stay editable during export except cleanup and reset', (
    t,
  ) async {
    final api = RegressionDevice()
      ..ask(71)
      ..battery = true
      ..notifications = true;
    api.status['pending'] = '';
    await open(t, api);
    await t.tap(dockTab(3));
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
      for (final key in defaults.keys)
        if (defaults[key] is bool) key: !(defaults[key] as bool),
      'scale0': 2,
      'scale1': 1,
      'scale2': 2,
      'jpeg': 1,
      'export1': 3,
      'export2': 0,
      'sourceMixPercent': 40,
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
      await t.tap(find.text('继续').first);
      await t.pump();
      await t.pump();
      expect(find.text('暂停'), findsWidgets);
      await t.pumpWidget(const SizedBox());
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
    final switchLabel = find.text('显示运行日志');
    await t.ensureVisible(switchLabel);
    await t.pumpAndSettle();
    await t.tap(switchLabel);
    await t.pumpAndSettle();
    await t.tap(tab('图片放大'));
    await t.pumpAndSettle();
    expect(find.text('最新一条日志'), findsWidgets);
    expect(find.text('处理结果'), findsNothing);
  });
}
