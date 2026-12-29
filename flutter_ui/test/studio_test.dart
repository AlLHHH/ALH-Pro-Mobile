import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/settings_help.dart' show HardwareSummary;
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
  test('video encoding preferences restore per page and map indices to units', () {
    final prefs = FakeEngine().prefs;
    MapData spec(int page, MapData options) => snapshot(page, prefs, options, [])['spec'];
    final saved = readOptions(
      '{"codec1":1,"codec2":3,"bitrate1":5,"bitrate2":14,'
      '"bitrateMode1":2,"bitrateMode2":3,"gop1":0,"gop2":3}',
    );
    for (final field in {
      'VideoCodec': [1, 3],
      'VideoBitrateKbps': [12000, 150000],
      'VideoBitrateMode': [2, 3],
      'VideoKeyFrameSec': [1, 5],
    }.entries) {
      expect(spec(0, saved).containsKey(field.key), isFalse);
      expect(spec(1, saved)[field.key], field.value.first);
      expect(spec(2, saved)[field.key], field.value.last);
    }
    expect(saved['bitrateKbps1'], 12000);
    expect(saved['lastBitrateKbps1'], 12000);
    expect(saved['bitrateKbps2'], 150000);
    expect(saved['lastBitrateKbps2'], 150000);
    final direct = readOptions(
      '{"bitrateKbps1":37500,"bitrateKbps2":0,"lastBitrateKbps2":45000}',
    );
    expect(spec(1, direct)['VideoBitrateKbps'], 37500);
    expect(spec(2, direct)['VideoBitrateKbps'], 0);
    expect(direct['lastBitrateKbps2'], 45000);
    expect(formatBitrateMbps(20000), '20 Mbps');
    expect(formatBitrateMbps(12500), '12.5 Mbps');
    expect(formatBitrateMbps(500), '0.5 Mbps');
    for (final kbps in [501, 1250, 37005, 37555, 100000, 249999, 250000]) {
      expect(parseBitrateMbps(bitrateMbpsText(kbps)), kbps);
      expect(parseBitrateMbps(formatBitrateMbps(kbps)), kbps);
    }
    expect(parseBitrateMbps('37.5'), 37500);
    expect(parseBitrateMbps('20 mbps'), 20000);
    expect(parseBitrateMbps('0.5M'), 500);
    expect(parseBitrateMbps('250'), 250000);
    expect(parseBitrateMbps('0'), isNull);
    expect(parseBitrateMbps('300'), isNull);
    expect(parseBitrateMbps('abc'), isNull);
    expect(parseBitrateMbps(''), isNull);
    for (final page in [1, 2]) {
      for (final options in [
        readOptions('{}'),
        restoreOptions({
          'codec$page': 4,
          'bitrate$page': -1,
          'bitrateKbps$page': 400,
          'bitrateMode$page': '1',
          'gop$page': 5,
        }),
      ]) {
        final job = spec(page, options);
        expect(job['VideoCodec'], 0);
        expect(job['VideoBitrateKbps'], 0);
        expect(job['VideoBitrateMode'], 0);
        expect(job['VideoKeyFrameSec'], 2);
      }
      expect(videoBitrateOptions.length, videoBitrateValues.length);
      for (var i = 0; i < videoBitrateValues.length; ++i) {
        final job = spec(page, restoreOptions({'bitrate$page': i}));
        expect(job['VideoBitrateKbps'], videoBitrateValues[i]);
        if (i > 0) expect(videoBitrateOptions[i], '${videoBitrateValues[i] ~/ 1000} Mbps');
      }
      for (var i = 0; i < videoGopValues.length; ++i) {
        final job = spec(page, restoreOptions({'gop$page': i}));
        expect(job['VideoKeyFrameSec'], videoGopValues[i]);
      }
    }
  });

  testWidgets('video quality merges custom bitrate presets and free input per page', (t) async {
    t.view.physicalSize = const Size(390, 760);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = FakeEngine();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    await t.tap(find.text('视频超分').last);
    await t.pumpAndSettle();
    expect(find.byType(Slider), findsNothing);
    expect(find.text('目标码率'), findsNothing);
    expect(find.text('自定义码率'), findsNothing);
    await t.ensureVisible(find.text('自定义'));
    await t.pumpAndSettle();
    await t.tap(find.text('自定义'));
    await t.pumpAndSettle();
    await t.pump(const Duration(milliseconds: 300));
    expect(find.text('自定义码率'), findsOneWidget);
    expect(api.last['extra']['bitrateKbps2'], 20000);
    expect(api.last['extra']['bitrateKbps1'], 0);
    await t.ensureVisible(find.text('自定义码率'));
    await t.pumpAndSettle();
    await t.tap(find.text('自定义码率'));
    await t.pumpAndSettle();
    expect(find.text('高清高画质'), findsOneWidget);
    expect(find.textContaining('MB / 分钟'), findsOneWidget);
    await t.tap(find.byKey(const ValueKey('bitrate-preset-150000')));
    await t.pumpAndSettle();
    expect(find.text('极高码率 / 后期母带'), findsOneWidget);
    expect(find.text('应用 150 Mbps'), findsOneWidget);
    await t.tap(find.byKey(const ValueKey('custom-bitrate-apply')));
    await t.pumpAndSettle();
    await t.pump(const Duration(milliseconds: 300));
    expect(api.last['extra']['bitrateKbps2'], 150000);
    expect(api.last['extra']['lastBitrateKbps2'], 150000);
    expect(find.text('150 Mbps'), findsOneWidget);
    await t.tap(find.text('自定义码率'));
    await t.pumpAndSettle();
    await t.tap(find.byKey(const ValueKey('custom-bitrate-dec')));
    await t.pumpAndSettle();
    expect(find.text('应用 140 Mbps'), findsOneWidget);
    await t.enterText(find.byKey(const ValueKey('custom-bitrate-input')), '999');
    await t.pumpAndSettle();
    expect(find.text('请输入 0.5 ~ 250 之间的数值'), findsOneWidget);
    expect(find.text('请输入有效码率'), findsOneWidget);
    const input = ValueKey('custom-bitrate-input');
    await t.enterText(find.byKey(input), '37.555');
    await t.pumpAndSettle();
    await t.tap(find.byKey(const ValueKey('custom-bitrate-apply')));
    await t.pumpAndSettle();
    await t.pump(const Duration(milliseconds: 300));
    expect(api.last['extra']['bitrateKbps2'], 37555);
    expect(find.text('37.555 Mbps'), findsOneWidget);
    await t.tap(find.text('自定义码率'));
    await t.pumpAndSettle();
    expect(t.widget<TextField>(find.byKey(input)).controller!.text, '37.555');
    await t.enterText(find.byKey(input), '37.5');
    await t.pumpAndSettle();
    await t.tap(find.byKey(const ValueKey('custom-bitrate-apply')));
    await t.pumpAndSettle();
    await t.pump(const Duration(milliseconds: 300));
    expect(api.last['extra']['bitrateKbps2'], 37500);
    expect(api.last['extra']['lastBitrateKbps2'], 37500);
    expect(find.text('37.5 Mbps'), findsOneWidget);
    await t.ensureVisible(find.text('编码进阶'));
    await t.pumpAndSettle();
    await t.tap(find.text('编码进阶'));
    await t.pumpAndSettle();
    expect(find.text('码率模式'), findsOneWidget);
    expect(find.text('关键帧间隔'), findsOneWidget);
    for (final choice in {'码率模式': '画质优先 CQ', '关键帧间隔': '5 秒'}.entries) {
      await t.ensureVisible(find.text(choice.key));
      await t.pumpAndSettle();
      await t.tap(find.text(choice.key));
      await t.pumpAndSettle();
      final row = find.widgetWithText(ListTile, choice.value);
      await t.ensureVisible(row);
      await t.pumpAndSettle();
      await t.tap(row);
      await t.pumpAndSettle();
    }
    await t.pump(const Duration(milliseconds: 300));
    expect(find.textContaining('CQ 模式'), findsOneWidget);
    final saved = restoreOptions(api.last['extra']);
    expect(snapshot(2, api.prefs, saved, [])['spec']['VideoKeyFrameSec'], 5);
    expect(snapshot(2, api.prefs, saved, [])['spec']['VideoBitrateMode'], 3);
    expect(snapshot(2, api.prefs, saved, [])['spec']['VideoBitrateKbps'], 37500);
    expect(snapshot(1, api.prefs, saved, [])['spec']['VideoKeyFrameSec'], 2);
    expect(snapshot(1, api.prefs, saved, [])['spec']['VideoBitrateMode'], 0);
    expect(snapshot(1, api.prefs, saved, [])['spec']['VideoBitrateKbps'], 0);
    await t.ensureVisible(find.text('极高'));
    await t.pumpAndSettle();
    await t.tap(find.text('极高'));
    await t.pumpAndSettle();
    await t.pump(const Duration(milliseconds: 300));
    expect(api.last['extra']['export2'], 3);
    expect(api.last['extra']['bitrateKbps2'], 0);
    expect(api.last['extra']['lastBitrateKbps2'], 37500);
    expect(find.text('自定义码率'), findsNothing);
  });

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
    expect(photoModelOptions, ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '降噪修复', '超高清']);
    expect(photoModelValues, [5, 6, 7, 1, 0, 2, 3, 4]);
    expect(videoModelOptions, ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '降噪修复']);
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
      for (final option in {'动漫轻量': 3, '写实': 5, '实拍': 6, '细节': 2, '降噪修复': 7}.entries) {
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
      expect(p['spec'].containsKey('Sharpen'), i == 0 || i == 2);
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
  for (final supported in [true, false]) {
    testWidgets('rife.cpp is offered only where it runs: $supported', (t) async {
      final api = FakeEngine()
        ..prefs['rifeCpp'] = supported
        ..prefs['quality'] = 2;
      await t.pumpWidget(Studio(engine: api));
      await t.pumpAndSettle();
      await t.tap(find.text('视频补帧').last);
      await t.pumpAndSettle();
      final option = find.text('rife.cpp');
      expect(option, supported ? findsOneWidget : findsNothing);
      if (supported) {
        await t.ensureVisible(option);
        await t.pumpAndSettle();
        await t.tap(option);
        await t.pumpAndSettle();
        expect(api.prefs['rife'], 2);
        expect(api.prefs['quality'], 0);
        expect(find.text('半分辨率光流'), findsNothing);
        expect(snapshot(1, api.prefs, defaults, [])['spec']['RifeModel'], 2);
      }
      await t.pumpWidget(const SizedBox.shrink());
    });
  }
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
        expect(find.text('推理设备'), findsOneWidget);
        expect(find.text('NPU'), findsOneWidget);
        await tester.tap(find.text('NPU'));
        await tester.pumpAndSettle();
        expect(api.last['backend'], 3);
        await tester.tap(find.text('图片放大').last);
        await tester.pumpAndSettle();
        expect(find.text('测试'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  }

  testWidgets('running status shows NPU device badge cleanly', (tester) async {
    tester.view.physicalSize = const Size(393, 960);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    await tester.pumpWidget(Studio(engine: _HintEngine(page: 2, device: 'NPU')));
    await tester.pumpAndSettle();
    await tester.scrollUntilVisible(
      find.byKey(const ValueKey('job-device-2')),
      200,
      scrollable: find.byType(Scrollable).first,
    );
    expect(find.text('NPU'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox());
  });

  testWidgets('设备摘要保留探测状态，窄屏按设备换行', (tester) async {
    // The test font uses a full em for Latin characters as well as CJK.
    for (final width in [352.0, 156.0]) {
      await tester.pumpWidget(MaterialApp(
        home: Center(
          child: SizedBox(
            width: width,
            child: const HardwareSummary({
              'npuReady': false,
              'gpuReady': false,
              'cpuCores': 4,
              'cpu': '核 4(全核同频,未分出大核) · 默认 4 线程',
            }),
          ),
        ),
      ));
      final row = find.byType(HardwareSummary);
      final npu = find.text('NPU: 不可用');
      final gpu = find.text('GPU: 不可用');
      final cpu = find.text('CPU: 4 核');
      for (final label in [npu, gpu, cpu]) {
        expect(tester.getRect(row).contains(tester.getCenter(label)), isTrue);
      }
      expect(find.textContaining('全核同频'), findsNothing);
      expect(tester.getCenter(cpu).dy == tester.getCenter(npu).dy, width > 200);
      expect(tester.takeException(), isNull);
    }
    await tester.pumpWidget(const MaterialApp(
      home: HardwareSummary({'gpuPending': true, 'npuPending': true}),
    ));
    expect(find.text('NPU: 检测中'), findsOneWidget);
    expect(find.text('GPU: 检测中'), findsOneWidget);
    expect(find.text('CPU: 未知'), findsOneWidget);
    await tester.pumpWidget(const MaterialApp(
      home: HardwareSummary({'gpuReady': null}),
    ));
    expect(find.text('GPU: 检测失败'), findsOneWidget);
    await tester.pumpWidget(const MaterialApp(
      home: HardwareSummary({'gpuTimedOut': true, 'npuTimedOut': true}),
    ));
    expect(find.text('GPU: 检测超时'), findsOneWidget);
    expect(find.text('NPU: 检测超时'), findsOneWidget);
  });

  testWidgets('settings shows hardware summary, NPU fallback hint and reprobe action', (tester) async {
    tester.view.physicalSize = const Size(393, 960);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    final api = _HardwareEngine();
    await tester.pumpWidget(Studio(engine: api));
    await tester.pumpAndSettle();
    await tester.tap(find.text('设置').last);
    await tester.pumpAndSettle();
    expect(find.text('NPU: 不可用'), findsOneWidget);
    expect(find.text('GPU: 可用'), findsOneWidget);
    expect(find.text('CPU: 8 核'), findsOneWidget);
    expect(find.byTooltip('核 8(全大核) · 默认 6 线程'), findsOneWidget);
    await tester.tap(find.text('NPU'));
    await tester.pumpAndSettle();
    expect(find.text('当前设备未检测到可用硬件 NPU，处理时将自动回退 GPU/CPU'), findsOneWidget);
    final reprobe = find.text('重置推理测速缓存');
    await tester.ensureVisible(reprobe);
    await tester.tap(reprobe);
    await tester.pumpAndSettle();
    expect(find.text('重置'), findsOneWidget);
    await tester.tap(find.text('重置'));
    await tester.pumpAndSettle();
    expect(api.reprobed, isTrue);
    expect(find.text('NPU: 可用'), findsOneWidget);
    expect(find.byTooltip('天玑 LiteRT-NPU FP16'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox());
  });
}

class _HardwareEngine extends FakeEngine {
  bool reprobed = false;
  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'init') {
      return {
        'prefs': prefs,
        'terms': [],
        'agreement': false,
        'alh': true,
        'npu': false,
        'npuInfo': '初始未检测到',
        'hardware': {
          'soc': 'Mediatek MT6993',
          'cpuCores': 8,
          'gpuReady': true,
          'cpu': '核 8(全大核) · 默认 6 线程',
          'gpu': 'Vulkan 可用',
          'npuReady': false,
          'npuLabel': '',
        },
        'extra': '{}',
        'status': {'busy': false},
      };
    }
    if (action == 'reprobeBackend') {
      reprobed = true;
      return {
        'cleared': 3,
        'npu': true,
        'npuInfo': '可用',
        'hardware': {
          'soc': 'Mediatek MT6993',
          'cpuCores': 8,
          'gpuReady': true,
          'cpu': '核 8(全大核) · 默认 6 线程',
          'gpu': 'Vulkan 可用',
          'npuReady': true,
          'npuLabel': '天玑 LiteRT-NPU FP16',
        },
      };
    }
    return super.call(action, data);
  }
}
