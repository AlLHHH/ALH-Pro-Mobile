import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/engine.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

class FakeEngine extends Engine {
  final MapData prefs = {
    'theme': 0,
    'rife': 0,
    'quality': 0,
    'engine': 0,
    'tier': 1,
    'photoModel': 0,
    'videoModel': 1,
    'repair': 0,
    'gear': 2,
    'pipe': true,
    'backend': 0,
    'keep': true,
    'logs': true,
  };
  MapData last = {};
  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'init')
      return {
        'prefs': prefs,
        'terms': [],
        'agreement': false,
        'alh': true,
        'extra': '{}',
        'status': {'busy': false},
      };
    if (action == 'settings') last = data as MapData;
    if (action == 'cache') return '0 MB';
    return true;
  }

  @override
  Future<dynamic> native(String action, [Object? data]) async => [
    {'uri': 'content://test', 'name': '测试', 'size': 1024},
  ];
}

void main() {
  test('preserve requested scale and isolate operations', () {
    for (int i = 0; i < 3; i++) {
      final p = snapshot(
        i,
        FakeEngine().prefs,
        {...defaults, 'scale$i': 2},
        [
          {'uri': 'content://clip'},
        ],
      );
      expect(p['files'], ['content://clip']);
      expect(p['spec'][i == 1 ? 'InterpFactor' : 'UpscaleScale'], 4);
      expect(p['spec'].containsKey('Dedup'), i == 1);
      expect(p['spec'].containsKey('UpscaleModel'), i == 2);
      expect(p['spec']['SourceMix'], i == 2 ? 0 : null);
      expect(p['spec'].containsKey('Sharpen'), i == 0);
    }
  });
  test('pure SR default, old forms and intentional mixing on restart', () {
    for (final old in [null, 0, 25, 40, 75]) {
      final saved = restoreOptions({
        'scale2': 1,
        if (old != null) 'sourceMix': old,
      });
      expect(saved.containsKey('sourceMix'), isFalse);
      final job = snapshot(2, FakeEngine().prefs, saved, []);
      expect(job['spec']['SourceMix'], old == 40 ? 0 : old ?? 0);
      expect(job['spec']['UpscaleScale'], 3);
    }
    final explicit = restoreOptions({...defaults, 'sourceMixPercent': 40});
    expect(
      snapshot(2, FakeEngine().prefs, explicit, [])['spec']['SourceMix'],
      40,
    );
    expect(restoreOptions({'sourceMixPercent': 999})['sourceMixPercent'], 75);
    expect(restoreOptions({'sourceMix': '40'})['sourceMixPercent'], 0);
  });
  test('half flow only on compatible RIFE models', () {
    final p = FakeEngine().prefs..['quality'] = 2;
    expect(snapshot(1, p, defaults, [])['spec']['RifeHalfResFlow'], 1);
    p['rife'] = 1;
    expect(snapshot(1, p, defaults, [])['spec']['RifeHalfResFlow'], 0);
  });
  for (final width in [320.0, 393.0]) {
    testWidgets(
      'import, lock horizontal paging, drag dock, restore form at $width',
      (tester) async {
        tester.view.physicalSize = Size(width, 820);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final api = FakeEngine();
        await tester.pumpWidget(Studio(engine: api));
        await tester.pumpAndSettle();
        await tester.tap(find.text('固定缩放'));
        await tester.pumpAndSettle();
        expect(api.last['repair'], 3);
        await tester.tap(find.text('25%'));
        await tester.pumpAndSettle();
        expect(api.last['repair'], 4);
        final job = snapshot(0, api.prefs, defaults, []);
        await tester.tap(find.text('75%'));
        await tester.pumpAndSettle();
        expect(api.last['repair'], 5);
        expect(job['repair'], 4);
        await tester.tap(find.text('关').first);
        await tester.pumpAndSettle();
        expect(api.last['repair'], 2);
        expect(find.text('修复预缩比例'), findsNothing);
        await tester.tap(find.text('选择图片'));
        await tester.pumpAndSettle();
        expect(find.text('测试'), findsOneWidget);
        await tester.drag(
          find.byKey(const ValueKey('active-page')),
          Offset(-width * .83, 0),
        );
        await tester.pumpAndSettle();
        expect(find.text('测试'), findsOneWidget);
        await tester.tap(find.text('视频补帧').last);
        await tester.pumpAndSettle();
        expect(find.text('补帧算法'), findsOneWidget);
        await tester.tap(find.text('ALH Frame'));
        await tester.pumpAndSettle();
        expect(api.last['engine'], 1);
        await tester.drag(find.text('视频补帧').last, Offset(width * .24, 0));
        await tester.pumpAndSettle();
        expect(find.text('超分模型'), findsOneWidget);
        expect(find.text('原片混合'), findsOneWidget);
        await tester.tap(find.text('设置'));
        await tester.pumpAndSettle();
        expect(find.text('性能模式'), findsOneWidget);
        await tester.tap(find.text('全速'));
        await tester.pumpAndSettle();
        expect(api.last['gear'], 3);
        await tester.tap(find.text('图片放大').last);
        await tester.pumpAndSettle();
        expect(find.text('测试'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  }
}
