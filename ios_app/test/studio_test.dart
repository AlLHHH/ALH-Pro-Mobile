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
  test(
    'RIFE is the default unless ALH is explicitly available and selected',
    () {
      for (final old in [null, 0, -1, 2, 99, '1', 1.0, true]) {
        final p = FakeEngine().prefs..['engine'] = old;
        expect(snapshot(1, p, defaults, [])['spec']['InterpEngine'], 0);
      }
      final p = FakeEngine().prefs..remove('engine');
      expect(snapshot(1, p, defaults, [])['spec']['InterpEngine'], 0);
      expect(interpolationEngine(1, hasAlh: false), 0);
      p['engine'] = 1;
      final spec = snapshot(1, p, defaults, [])['spec'];
      p['engine'] = 0;
      expect(spec['InterpEngine'], 1);
      expect(snapshot(1, p, defaults, [])['spec']['InterpEngine'], 0);
    },
  );
  test(
    'video defaults to general and only accepts its four compact networks',
    () {
      for (final id in [null, -1, 0, 1, 2, 3, 4, 5, '2', false]) {
        final p = FakeEngine().prefs..['videoModel'] = id;
        expect(
          snapshot(2, p, defaults, [])['spec']['UpscaleModel'],
          id is int && id >= 0 && id <= 4 ? (id == 4 ? 3 : id) : 0,
        );
      }
    },
  );
  testWidgets(
    'missing engine opens RIFE, model changes stay on their own page',
    (t) async {
      final api = FakeEngine();
      api.prefs.remove('engine');
      api.prefs.remove('videoModel');
      await t.pumpWidget(Studio(engine: api));
      await t.pumpAndSettle();
      await t.tap(find.text('视频补帧').last);
      await t.pumpAndSettle();
      expect(find.text('均衡'), findsOneWidget);
      await t.tap(find.text('ALH Frame'));
      await t.pumpAndSettle();
      expect(find.text('Lite'), findsOneWidget);
      await t.tap(find.text('RIFE'));
      await t.pumpAndSettle();
      expect(api.last['engine'], 0);
      await t.tap(find.text('视频超分').last);
      await t.pumpAndSettle();
      expect(find.byTooltip('超分模型说明'), findsOneWidget);
      for (final option in {'细节': 2, '动漫轻量': 3}.entries) {
        await t.tap(find.text('超分模型'));
        await t.pumpAndSettle();
        await t.tap(find.widgetWithText(ListTile, option.key));
        await t.pumpAndSettle();
        expect(api.last['videoModel'], option.value);
      }
      expect(api.prefs['photoModel'], 0);
    },
  );
  test(
    'video tile and audio defaults survive legacy and broken preferences',
    () {
      for (final value in [
        null,
        '{}',
        'bad',
        '{"keepAudio":0,"videoTile":-1}',
        '{"keepAudio":"false","videoTile":512}',
      ]) {
        final x = readOptions(value);
        final spec = snapshot(2, FakeEngine().prefs, x, [])['spec'];
        expect(spec['UpscaleTileSize'], 0);
        expect(spec['KeepAudio'], true);
      }
    },
  );
  test(
    'only video upscale jobs receive the selected pixels and audio mode',
    () {
      for (var i = 0; i < videoTiles.length; i++) {
        final x = restoreOptions({'videoTile': i, 'keepAudio': false});
        for (int page = 0; page < 3; page++) {
          final spec = snapshot(page, FakeEngine().prefs, x, [])['spec'];
          expect(
            spec['UpscaleTileSize'],
            page == 2 ? [0, 128, 256, 384, 512][i] : null,
          );
          expect(spec['KeepAudio'], page == 2 ? false : null);
        }
      }
    },
  );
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
      expect(p['spec'].containsKey('SourceMix'), isFalse);
      expect(p['spec'].containsKey('Sharpen'), i == 0);
    }
  });
  test('legacy video mix is discarded and cannot reach a new job', () {
    for (final key in ['sourceMix', 'sourceMixPercent']) {
      for (final old in [null, 0, 25, 40, 75, '40', 999]) {
        final saved = restoreOptions({'scale2': 1, key: old});
        expect(saved.containsKey(key), isFalse);
        final job = snapshot(2, FakeEngine().prefs, {...saved, key: old}, []);
        expect(job['spec'].containsKey('SourceMix'), isFalse);
        expect(job['spec']['UpscaleScale'], 3);
      }
    }
  });
  test('Plus is only used by photo jobs and respects the selected scale', () {
    final prefs = FakeEngine().prefs..['photoModel'] = 4;
    for (final scale in [0, 1, 2]) {
      final photo = snapshot(0, prefs, {...defaults, 'scale0': scale}, []);
      expect(photo['photoModel'], 4);
      expect(photo['spec']['UpscaleScale'], 2 + scale);
      final video = snapshot(2, prefs, defaults, []);
      expect(video.containsKey('photoModel'), isFalse);
      expect(video['spec']['UpscaleModel'], prefs['videoModel']);
    }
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
        expect(find.text('原片混合'), findsNothing);
        expect(find.text('超高清'), findsNothing);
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
