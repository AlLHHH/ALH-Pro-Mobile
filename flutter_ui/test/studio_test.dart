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

class _HintEngine extends FakeEngine {
  _HintEngine({
    this.page = 2,
    this.battery,
    this.device = 'GPU',
    this.eta = '预计剩余 2 分 15 秒',
    this.paused = false,
  });
  final int page;
  final bool? battery;
  final String device;
  final String eta;
  final bool paused;
  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'backgroundStatus' && battery != null) {
      return {'battery': battery!, 'notifications': true};
    }
    return super.native(action, data);
  }

  @override
  Future<dynamic> call(String action, [Object? data]) async {
    final busyStatus = {
      'busy': true,
      'page': page,
      'paused': paused,
      'pct': 12,
      'message': '超分 第2帧/共120帧',
      'outputRate': page == 0 ? '' : '输出 24 fps',
      'speed': page == 0 ? '' : '平均 0.1 帧/秒',
      'device': device,
      'eta': eta,
      'hint': '当前每帧实测约 9.5 秒，处理耗时较长；如需提速可停止后换用轻量模型或 2× 倍率。',
      'log': '',
      'pending': '',
    };
    if (action == 'init') {
      return {
        'prefs': prefs,
        'terms': [],
        'agreement': false,
        'alh': true,
        'extra': '{}',
        'status': busyStatus,
      };
    }
    if (action == 'status') return busyStatus;
    return super.call(action, data);
  }
}

class _ResultEngine extends FakeEngine {
  _ResultEngine(this.outputs);
  final List<Map<String, String>> outputs;
  final List<(String, Object?)> nativeCalls = [];
  bool done = false;

  @override
  Future<dynamic> native(String action, [Object? data]) async {
    nativeCalls.add((action, data));
    if (action == 'openOutput' || action == 'shareOutput') return true;
    return super.native(action, data);
  }

  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'init') {
      return {
        'prefs': prefs,
        'terms': [],
        'agreement': false,
        'alh': true,
        'extra': '{}',
        'status': done
            ? {
                'busy': false,
                'page': 0,
                'pct': 100,
                'message': '完成 ${outputs.length} 个\n已保存到手机相册',
                'outputs': outputs,
              }
            : {
                'busy': true,
                'page': 0,
                'paused': false,
                'pct': 50,
                'message': '1/2 处理中',
                'device': 'CPU',
                'eta': '预计剩余 30 秒',
                'pending': '',
                'log': '',
              },
      };
    }
    if (action == 'status') {
      return {
        'busy': false,
        'page': 0,
        'paused': false,
        'pct': 100,
        'message': '完成 ${outputs.length} 个\n已保存到手机相册',
        'outputs': outputs,
        'pending': '',
        'log': '',
      };
    }
    return super.call(action, data);
  }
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
  test('video defaults to general and accepts its seven compact networks', () {
    for (final id in [null, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, '2', false]) {
      final p = FakeEngine().prefs..['videoModel'] = id;
      expect(
        snapshot(2, p, defaults, [])['spec']['UpscaleModel'],
        id is int && id >= 0 && id <= 7 ? (id == 4 ? 3 : id) : 0,
      );
    }
  });
  test('model menus are ordered ascending by weight size with light anime above anime', () {
    expect(photoModelOptions, ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '高清', '超高清']);
    expect(photoModelValues, [5, 6, 7, 1, 0, 2, 3, 4]);
    expect(videoModelOptions, ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '高清']);
    expect(videoModelValues, [3, 5, 6, 1, 0, 2, 7]);
    expect(
      photoModelOptions.indexOf('动漫轻量'),
      lessThan(photoModelOptions.indexOf('动漫')),
    );
    expect(
      videoModelOptions.indexOf('动漫轻量'),
      lessThan(videoModelOptions.indexOf('动漫')),
    );
  });
  test(
    'smart dedup puts balanced in the middle and keeps backend tier values',
    () {
      expect(smartOptions, ['保守', '均衡', '激进']);
      expect(smartValues, [2, 0, 1]);
      expect(smartOptions[smartValues.indexOf(0)], '均衡');
      expect(smartOptions[smartValues.indexOf(1)], '激进');
      expect(smartOptions[smartValues.indexOf(2)], '保守');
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
      for (final option in {'动漫轻量': 3, '写实': 5, '实拍': 6, '细节': 2, '高清': 7}.entries) {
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
  test('2x-only compact model clamps snapshot scale to 2x on photo and video', () {
    final photoPrefs = FakeEngine().prefs..['photoModel'] = photoCompactModel;
    final videoPrefs = FakeEngine().prefs..['videoModel'] = videoCompactModel;
    expect(is2xOnlyModel(0, photoPrefs), isTrue);
    expect(is2xOnlyModel(2, videoPrefs), isTrue);
    expect(is2xOnlyModel(1, videoPrefs), isFalse);
    for (final s in [0, 1, 2]) {
      expect(
        snapshot(0, photoPrefs, {...defaults, 'scale0': s}, [])['spec']['UpscaleScale'],
        2,
      );
      expect(
        snapshot(2, videoPrefs, {...defaults, 'scale2': s}, [])['spec']['UpscaleScale'],
        2,
      );
    }
    final spanPhoto = FakeEngine().prefs..['photoModel'] = 6;
    final spanVideo = FakeEngine().prefs..['videoModel'] = 5;
    expect(is2xOnlyModel(0, spanPhoto), isFalse);
    expect(is2xOnlyModel(2, spanVideo), isFalse);
    expect(
      snapshot(0, spanPhoto, {...defaults, 'scale0': 2}, [])['spec']['UpscaleScale'],
      4,
    );
    expect(
      snapshot(2, spanVideo, {...defaults, 'scale2': 1}, [])['spec']['UpscaleScale'],
      3,
    );
  });
  testWidgets('compact model shows 2x badge, disables 3x/4x and restores scales on switch', (
    t,
  ) async {
    final api = FakeEngine();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    for (final page in [0, 2]) {
      if (page == 2) {
        await t.tap(find.text('视频超分').last);
        await t.pumpAndSettle();
      }
      await t.tap(find.text('超分模型'));
      await t.pumpAndSettle();
      final compactRow = find.widgetWithText(ListTile, '实拍');
      expect(
        find.descendant(of: compactRow, matching: find.text('仅限2×')),
        findsOneWidget,
      );
      await t.tap(compactRow);
      await t.pumpAndSettle();
      expect(find.text('仅限2×'), findsOneWidget);
      expect(find.text('2×'), findsOneWidget);
      expect(find.text('3×'), findsOneWidget);
      expect(find.text('4×'), findsOneWidget);
      final beforeTap = api.last['extra'];
      await t.tap(find.text('3×'));
      await t.tap(find.text('4×'));
      await t.pump(const Duration(milliseconds: 260));
      expect(api.last['extra'], beforeTap);
      final threeInk = t.widget<InkWell>(
        find.ancestor(of: find.text('3×'), matching: find.byType(InkWell)).first,
      );
      final fourInk = t.widget<InkWell>(
        find.ancestor(of: find.text('4×'), matching: find.byType(InkWell)).first,
      );
      expect(threeInk.onTap, isNull);
      expect(fourInk.onTap, isNull);
      await t.tap(find.text('超分模型'));
      await t.pumpAndSettle();
      await t.tap(find.widgetWithText(ListTile, '写实'));
      await t.pumpAndSettle();
      expect(find.text('仅限2×'), findsNothing);
      await t.tap(find.text('4×'));
      await t.pump(const Duration(milliseconds: 260));
      expect(api.last['extra']['scale$page'], 2);
    }
  });
  testWidgets('active job card displays slow frame hint without blocking', (
    t,
  ) async {
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = _HintEngine();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    final hint = find.text('当前每帧实测约 9.5 秒，处理耗时较长；如需提速可停止后换用轻量模型或 2× 倍率。');
    await t.scrollUntilVisible(
      hint,
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(hint, findsOneWidget);
    expect(find.text('暂停'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('battery optimization banner shows only for running video jobs', (
    t,
  ) async {
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final videoApi = _HintEngine(page: 2, battery: false);
    await t.pumpWidget(Studio(engine: videoApi));
    await t.pumpAndSettle();
    final banner = find.text('未开启后台保活，切后台可能被系统冻结暂停');
    await t.scrollUntilVisible(
      banner,
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(banner, findsOneWidget);
    expect(find.text('去开启'), findsOneWidget);
    await t.pumpWidget(const SizedBox());

    final photoApi = _HintEngine(page: 0, battery: false);
    await t.pumpWidget(Studio(engine: photoApi));
    await t.pumpAndSettle();
    expect(banner, findsNothing);
    expect(find.text('去开启'), findsNothing);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('pause and stop buttons have matching size', (t) async {
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = _HintEngine(page: 2, battery: false);
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    final pause = find.widgetWithText(OutlinedButton, '暂停');
    final stop = find.widgetWithText(FilledButton, '停止');
    await t.scrollUntilVisible(
      pause,
      200,
      scrollable: find.byType(Scrollable).first,
    );
    await t.pumpAndSettle();
    final pauseSize = t.getSize(pause);
    final stopSize = t.getSize(stop);
    expect(pauseSize.height, closeTo(52.0, 0.5));
    expect(stopSize.height, closeTo(52.0, 0.5));
    expect(pauseSize.height, closeTo(stopSize.height, 0.5));
    expect(pauseSize.width, closeTo(stopSize.width, 0.5));
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('running card shows GPU/CPU badge and ETA and hides ETA while paused', (
    t,
  ) async {
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);

    final videoApi = _HintEngine(page: 2, device: 'GPU', eta: '预计剩余 2 分 15 秒');
    await t.pumpWidget(Studio(engine: videoApi));
    await t.pumpAndSettle();
    await t.scrollUntilVisible(
      find.byKey(const ValueKey('job-device-2')),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.text('GPU'), findsOneWidget);
    expect(find.byKey(const ValueKey('job-eta-2')), findsOneWidget);
    expect(find.text('预计剩余 2 分 15 秒'), findsOneWidget);
    await t.pumpWidget(const SizedBox());

    final photoApi = _HintEngine(page: 0, device: 'CPU', eta: '预计剩余 40 秒');
    await t.pumpWidget(Studio(engine: photoApi));
    await t.pumpAndSettle();
    await t.scrollUntilVisible(
      find.byKey(const ValueKey('job-device-0')),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.text('CPU'), findsOneWidget);
    expect(find.text('预计剩余 40 秒'), findsOneWidget);
    await t.pumpWidget(const SizedBox());

    final pausedApi = _HintEngine(
      page: 2,
      device: 'GPU',
      eta: '预计剩余 2 分 15 秒',
      paused: true,
    );
    await t.pumpWidget(Studio(engine: pausedApi));
    await t.pumpAndSettle();
    await t.scrollUntilVisible(
      find.byKey(const ValueKey('job-device-2')),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.text('GPU'), findsOneWidget);
    expect(find.byKey(const ValueKey('job-eta-2')), findsNothing);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('finished outputs show open/share actions in dialog and result card', (
    t,
  ) async {
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);

    final multi = _ResultEngine([
      {'uri': 'content://media/external/images/media/1', 'mime': 'image/png'},
      {'uri': 'content://media/external/images/media/2', 'mime': 'image/png'},
    ]);
    await t.pumpWidget(Studio(engine: multi));
    await t.pumpAndSettle();

    // 完成弹窗应展示「打开查看」和「分享 (2)」
    expect(find.text('处理结果'), findsOneWidget);
    expect(find.widgetWithText(OutlinedButton, '打开查看'), findsOneWidget);
    expect(find.widgetWithText(TextButton, '分享 (2)'), findsOneWidget);
    await t.tap(find.widgetWithText(TextButton, '分享 (2)'));
    await t.pumpAndSettle();
    expect(
      multi.nativeCalls.where((c) => c.$1 == 'shareOutput').single.$2,
      {
        'uris': [
          'content://media/external/images/media/1',
          'content://media/external/images/media/2',
        ],
        'mime': 'image/png',
      },
    );

    // 底部结果卡也应展示快捷按钮
    final resultCard = find.byKey(const ValueKey('result-actions-0'));
    await t.scrollUntilVisible(
      resultCard,
      200,
      scrollable: find.byType(Scrollable).first,
    );
    await t.tap(
      find.descendant(of: resultCard, matching: find.text('打开查看')),
    );
    await t.pumpAndSettle();
    expect(
      multi.nativeCalls.where((c) => c.$1 == 'openOutput').single.$2,
      {
        'uri': 'content://media/external/images/media/1',
        'mime': 'image/png',
      },
    );
    await t.pumpWidget(const SizedBox());

    // 无 outputs 时不展示快捷按钮
    final empty = _ResultEngine(const []);
    await t.pumpWidget(Studio(engine: empty));
    await t.pumpAndSettle();
    expect(find.text('处理结果'), findsOneWidget);
    expect(find.text('打开查看'), findsNothing);
    expect(find.text('分享'), findsNothing);
    await t.tap(find.text('知道了'));
    await t.pumpAndSettle();
    expect(find.byKey(const ValueKey('result-actions-0')), findsNothing);
    await t.pumpWidget(const SizedBox());
  });
  testWidgets('help icons open blur repair and tile sheets and hideHelp toggles all', (
    t,
  ) async {
    expect(restoreOptions({'hideHelp': true})['hideHelp'], isTrue);
    expect(restoreOptions({'hideHelp': 'bad'})['hideHelp'], isFalse);
    t.view.physicalSize = const Size(393, 960);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = FakeEngine();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();

    // 图片放大页「模糊图智能修复」问号提示
    expect(find.byTooltip('模糊图智能修复说明'), findsOneWidget);
    await t.tap(find.byTooltip('模糊图智能修复说明'));
    await t.pumpAndSettle();
    expect(find.text('固定缩放'), findsWidgets);
    await t.tap(find.text('知道了'));
    await t.pumpAndSettle();

    // 视频超分页「分块大小」问号提示
    await t.tap(find.text('视频超分').last);
    await t.pumpAndSettle();
    expect(find.byTooltip('超分模型说明'), findsOneWidget);
    expect(find.byTooltip('分块大小说明'), findsOneWidget);
    await t.tap(find.byTooltip('分块大小说明'));
    await t.pumpAndSettle();
    expect(find.text('自动（推荐）'), findsOneWidget);
    await t.tap(find.text('知道了'));
    await t.pumpAndSettle();

    // 设置 -> 主题和样式 -> 开启「隐藏问号提示」
    await t.tap(find.text('设置').last);
    await t.pumpAndSettle();
    expect(find.byTooltip('性能模式说明'), findsOneWidget);
    await t.tap(find.text('主题和样式'));
    await t.pumpAndSettle();
    await t.tap(find.text('隐藏问号提示'));
    await t.pumpAndSettle();
    await t.tap(find.byTooltip('返回'));
    await t.pumpAndSettle();
    expect(find.byTooltip('性能模式说明'), findsNothing);

    await t.tap(find.text('视频超分').last);
    await t.pumpAndSettle();
    expect(find.byTooltip('超分模型说明'), findsNothing);
    expect(find.byTooltip('分块大小说明'), findsNothing);

    await t.tap(find.text('图片放大').last);
    await t.pumpAndSettle();
    expect(find.byTooltip('模糊图智能修复说明'), findsNothing);

    // 关闭「隐藏问号提示」后恢复显示
    await t.tap(find.text('设置').last);
    await t.pumpAndSettle();
    await t.tap(find.text('主题和样式'));
    await t.pumpAndSettle();
    await t.tap(find.text('隐藏问号提示'));
    await t.pumpAndSettle();
    await t.tap(find.byTooltip('返回'));
    await t.pumpAndSettle();
    expect(find.byTooltip('性能模式说明'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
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
