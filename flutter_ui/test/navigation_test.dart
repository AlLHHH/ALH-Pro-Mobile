import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'studio_test.dart' show FakeEngine;

class Device extends FakeEngine {
  bool battery = false, notifications = false;
  final calls = <String>[];
  @override
  Future<dynamic> native(String action, [Object? data]) async {
    calls.add(action);
    switch (action) {
      case 'backgroundStatus':
        return {'battery': battery, 'notifications': notifications};
      case 'openBattery':
        battery = true;
        return true;
      case 'openNotifications':
        notifications = true;
        return true;
      case 'pick':
        return super.native(action, data);
      case 'thumbnail':
        return null;
      default:
        return true;
    }
  }
}

class _PickerDevice extends Device {
  final pickerRequests = <MapData>[];

  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action != 'pick') return super.native(action, data);
    pickerRequests.add(data as MapData);
    return [
      {
        'uri': 'content://test/${pickerRequests.length}',
        'name': '测试',
        'size': 1024,
      },
    ];
  }
}

void main() {
  test(
    'all video tools migrate legacy export levels and keep stable IDs',
    () {
      final api = Device();
      for (final page in [1, 2, motionBlurPage]) {
        for (final level in [null, -1, 0, 1, 2, 3, 4, 'bad']) {
          final values = restoreOptions({
            'high$page': 0,
            'vfr$page': false,
            'export$page': level,
          });
          final job = snapshot(page, api.prefs, values, [])['spec'];
          final expected = level == 3 ? 3 : 2;
          final raw = snapshot(page, api.prefs, {
            ...values,
            'export$page': level,
          }, [])['spec'];
          expect(raw['ExportQuality'], expected);
          expect(values['export$page'], expected);
          expect(job['ExportQuality'], expected);
          expect(job['HighQuality'], expected >= 2);
          expect(job['VfrMode'], 1);
          expect(values.containsKey('vfr$page'), isFalse);
          for (final other in [1, 2, motionBlurPage]) {
            if (other != page) expect(values['export$other'], 2);
          }
        }
      }
    },
  );

  Future<Device> start(
    WidgetTester t, {
    double height = 820,
    Device? device,
  }) async {
    t.view.physicalSize = Size(378, height);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = device ?? Device();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    return api;
  }

  Future<void> tap(WidgetTester t, String name) async {
    await t.tap(find.text(name).last);
    await t.pumpAndSettle();
    expect(t.takeException(), isNull);
  }

  testWidgets('追加素材保护其他页的选择，清空后只保留仍在用的授权', (t) async {
    final api = _PickerDevice();
    await start(t, device: api);
    await tap(t, '选择图片');
    expect(api.pickerRequests.single['images'], isTrue);
    expect(api.pickerRequests.single['keep'], isEmpty);
    await tap(t, '视频补帧');
    await tap(t, '选择视频');
    expect(api.pickerRequests.last['images'], isFalse);
    expect(api.pickerRequests.last['keep'], ['content://test/1']);
    await t.tap(find.byTooltip('继续添加').last);
    await t.pumpAndSettle();
    expect(api.pickerRequests.last['keep'], [
      'content://test/1',
      'content://test/2',
    ]);
    await tap(t, '清空');
    await tap(t, '选择视频');
    expect(api.pickerRequests.last['keep'], ['content://test/1']);
  });

  for (final page in [1, 2, motionBlurPage]) {
    testWidgets('视频页 $page 只显示高、极高和自定义，切换不串档', (t) async {
      final api = await start(t, height: 1400);
      await tap(t, titles[page]);
      final row = find.byKey(ValueKey('export$page'));
      expect(row, findsOneWidget);
      for (final name in ['低', '中']) {
        expect(find.descendant(of: row, matching: find.text(name)), findsNothing);
      }
      for (final (label, level, kbps) in [
        ('极高', 3, 0),
        ('自定义', 3, 20000),
        ('高', 2, 0),
      ]) {
        final option = find.descendant(of: row, matching: find.text(label));
        await t.ensureVisible(option);
        await t.pumpAndSettle();
        await t.tap(option);
        await t.pumpAndSettle();
        await t.pump(const Duration(milliseconds: 300));
        final saved = restoreOptions(api.last['extra']);
        final job = snapshot(page, api.prefs, saved, [])['spec'];
        expect(job['ExportQuality'], level);
        expect(job['VideoBitrateKbps'], kbps);
        expect(job['HighQuality'], isTrue);
        for (final other in [1, 2, motionBlurPage]) {
          if (other == page) continue;
          expect(saved['export$other'], 2);
          expect(resolvedVideoBitrateKbps(saved, other), 0);
        }
      }
    });
  }

  testWidgets('去重复帧开关有独立的无障碍名称，开关状态传入补帧任务', (t) async {
    final api = await start(t, height: 1100);
    await tap(t, '视频补帧');
    final toggle = find.bySemanticsLabel('去重复帧');
    expect(toggle, findsOneWidget);
    for (final enabled in [true, false]) {
      await t.tap(toggle);
      await t.pumpAndSettle();
      await t.pump(const Duration(milliseconds: 300));
      expect(find.text('智能检测'), enabled ? findsOneWidget : findsNothing);
      final saved = restoreOptions(api.last['extra']);
      expect(snapshot(1, api.prefs, saved, [])['spec']['Dedup'], enabled);
    }
  });

  testWidgets(
    '超分独立保存增强强度，画质切换与补帧互不影响',
    (t) async {
      final api = await start(t, height: 960);
      await tap(t, '视频超分');
      expect(find.text('视频码率'), findsOneWidget);
      expect(t.getSize(find.text('视频码率')).height, lessThan(32));
      expect(find.text('低'), findsNothing);
      expect(find.text('中'), findsNothing);
      expect(find.text('高'), findsOneWidget);
      expect(find.text('极高'), findsOneWidget);
      expect(find.text('自定义'), findsOneWidget);
      await tap(t, '极高');
      await tap(t, '高');
      await tap(t, '画面增强');
      expect(find.text('降噪'), findsNothing);
      expect(find.text('轻度'), findsNothing);
      expect(find.byKey(const ValueKey('videoDenoise')), findsNothing);
      expect(find.text('自适应锐化'), findsOneWidget);
      expect(find.text('锐化'), findsNothing);
      expect(find.textContaining('40% 起'), findsNothing);
      expect(find.textContaining('超过 70%'), findsNothing);
      final sharpen = find.byKey(const ValueKey('videoSharpen'));
      final slider = find.descendant(of: sharpen, matching: find.byType(Slider));
      expect(t.widget<Slider>(slider).value, 0);
      await t.tap(slider);
      await t.pumpAndSettle();
      await t.pump(const Duration(milliseconds: 300));
      final saved = restoreOptions(api.last['extra']);
      expect(saved['videoSharpen'], greaterThan(0));
      expect(saved.containsKey('videoDenoise'), isFalse);
      expect(saved['export2'], 2);
      expect(saved['sharpen'], 0);
      expect(saved['denoise'], 0);
      final spec = snapshot(2, api.prefs, saved, [])['spec'];
      expect(spec['Sharpen'], saved['videoSharpen']);
      expect(spec.containsKey('Denoise'), isFalse);
      await tap(t, '视频补帧');
      expect(find.byKey(const ValueKey('videoSharpen')), findsNothing);
      expect(find.text('低'), findsNothing);
      expect(find.text('中'), findsNothing);
    },
  );
  testWidgets(
    'appearance opens its own page, updates immediately and preserves return navigation',
    (t) async {
      final api = await start(t);
      await tap(t, '设置');
      expect(find.text('液态玻璃'), findsNothing);
      expect(
        t.getTopLeft(find.text('支持开发者')).dy,
        lessThan(t.getTopLeft(find.text('后台保活')).dy),
      );
      expect(find.byKey(const ValueKey('header-fade')), findsOneWidget);
      await tap(t, '主题和样式');
      expect(find.byType(BackButton), findsOneWidget);
      expect(find.text('处理设置'), findsNothing);
      await tap(t, '深色');
      expect(api.last['theme'], 2);
      expect(Theme.of(t.element(find.text('主题'))).brightness, Brightness.dark);
      await tap(t, '界面动画');
      expect(api.last['extra']['animations'], false);
      await t.tap(find.byType(BackButton));
      await t.pumpAndSettle();
      expect(find.text('处理设置'), findsOneWidget);
      expect(find.text('深色'), findsOneWidget);
      await tap(t, '主题和样式');
      await tap(t, '跟随系统');
      expect(api.last['theme'], 0);
      await t.binding.handlePopRoute();
      await t.pumpAndSettle();
      expect(find.text('处理设置'), findsOneWidget);
    },
  );
  testWidgets(
    'Plus can be selected on a narrow screen and remains exclusive to photos',
    (t) async {
      final api = await start(t);
      t.view.physicalSize = const Size(320, 760);
      await t.pumpAndSettle();
      expect(find.text('超高清'), findsNothing);
      expect(find.text('通用'), findsOneWidget);
      await tap(t, '超分模型');
      expect(find.byType(BottomSheet), findsOneWidget);
      expect(
        find.descendant(
          of: find.byType(BottomSheet),
          matching: find.byType(ListTile),
        ),
        findsNWidgets(8),
      );
      expect(
        t.widget<ListTile>(find.widgetWithText(ListTile, '通用')).selected,
        isTrue,
      );
      for (final entry in const {
        '动漫轻量': 'ArtCNN C4F32_DS',
        '写实': 'NomosUni SPAN',
        '实拍': '2xNomosUni Compact',
        '动漫': 'realesr-animevideov3',
        '通用': 'realesr-general-x4v3',
        '细节': '4xLSDIRCompactR3',
        '降噪修复': 'Real-CUGAN denoise3x',
        '超高清': 'Real-ESRGAN x4plus',
      }.entries) {
        final row = find.widgetWithText(ListTile, entry.key);
        final detail = find.descendant(
          of: row,
          matching: find.text(entry.value),
        );
        expect(t.widget<Text>(detail).style!.fontSize, lessThan(16));
        final name = find.descendant(of: row, matching: find.text(entry.key));
        expect(t.getSize(name).height, lessThan(32), reason: entry.key);
      }
      final tiles = find.descendant(
        of: find.byType(BottomSheet),
        matching: find.byType(ListTile),
      );
      final listOrder = [
        for (var i = 0; i < t.widgetList(tiles).length; i++)
          t
              .widget<Text>(
                find
                    .descendant(of: tiles.at(i), matching: find.byType(Text))
                    .first,
              )
              .data,
      ];
      expect(listOrder, photoModelOptions);
      await tap(t, 'Real-ESRGAN x4plus');
      expect(find.byType(BottomSheet), findsNothing);
      expect(find.text('超高清'), findsOneWidget);
      expect(find.text('通用'), findsNothing);
      expect(api.last['photoModel'], 4);
      await tap(t, '视频超分');
      expect(find.text('超高清'), findsNothing);
      expect(find.text('原片混合'), findsNothing);
      await tap(t, '图片放大');
      expect(api.prefs['photoModel'], 4);
      await tap(t, '超高清');
      expect(
        t.widget<ListTile>(find.widgetWithText(ListTile, '超高清')).selected,
        isTrue,
      );
      expect(find.byIcon(Icons.check_rounded), findsOneWidget);
      await t.binding.handlePopRoute();
      await t.pumpAndSettle();
      expect(api.prefs['photoModel'], 4);
      await tap(t, '切换通用');
      expect(api.last['photoModel'], 0);
      expect(find.text('切换通用'), findsNothing);
      await tap(t, '超分模型');
      await tap(t, '降噪修复');
      expect(api.last['photoModel'], 3);
    },
  );
  testWidgets(
    'photo model menu scrolls on short screens and leaves video independent',
    (t) async {
      final api = await start(t, height: 460);
      await tap(t, '超分模型');
      for (final label in ['动漫轻量', '写实', '实拍', '细节', '动漫', '通用', '超高清']) {
        final option = find.widgetWithText(ListTile, label);
        final list = find
            .descendant(
              of: find.byType(BottomSheet),
              matching: find.byType(Scrollable),
            )
            .first;
        await t.scrollUntilVisible(option, 95, scrollable: list);
        await t.ensureVisible(option);
        await t.pumpAndSettle();
        await t.tap(option);
        await t.pumpAndSettle();
        expect(
          api.prefs['photoModel'],
          ['通用', '动漫', '细节', '降噪修复', '超高清', '动漫轻量', '写实', '实拍'].indexOf(label),
        );
        expect(api.prefs['videoModel'], 1);
        if (label != '超高清') {
          final trigger = find.text('超分模型').last;
          await t.ensureVisible(trigger);
          await t.pumpAndSettle();
          await tap(t, '超分模型');
        }
      }
    },
  );
  testWidgets('rapid dock taps select the actual body on the very next frame', (
    t,
  ) async {
    await start(t);
    for (final i in [
      for (int i = 1; i < titles.length; i++) i,
      1,
      0,
      settingsPage,
      if (settingsPage > 3) 3,
      0,
      2,
      1,
    ]) {
      await t.tap(find.text(titles[i]).last);
      await t.pump(const Duration(milliseconds: 8));
      expect(find.byKey(PageStorageKey('page-$i')), findsOneWidget);
      expect(t.takeException(), isNull);
    }
    await t.pumpAndSettle();
    expect(find.text('选择视频'), findsOneWidget);
  });

  testWidgets(
    'expanded enhancement, imported list and page offset never share storage',
    (t) async {
      final api = await start(t);
      await tap(t, '选择图片');
      expect(find.text('已选 1 张图片'), findsOneWidget);
      expect(api.calls, contains('thumbnail'));
      await tap(t, '画面增强');
      await t.drag(find.text('画面增强'), const Offset(0, -330));
      await t.pumpAndSettle();
      final top = t.getTopLeft(find.text('画面增强')).dy;
      for (final dest in ['设置', '视频超分', '视频补帧']) {
        await tap(t, dest);
        await tap(t, '图片放大');
        expect(find.text('锐化'), findsOneWidget);
        expect(t.getTopLeft(find.text('画面增强')).dy, closeTo(top, .1));
      }
    },
  );
  testWidgets(
    'permissions hide after verification and lock is manually acknowledged',
    (t) async {
      final api = await start(t, height: 950);
      await tap(t, '设置');
      await tap(t, '允许后台高耗电');
      expect(find.text('允许后台高耗电'), findsNothing);
      await tap(t, '开启通知权限');
      expect(find.text('开启通知权限'), findsNothing);
      await tap(t, '后台锁定');
      await tap(t, '已了解，不再提示');
      expect(find.text('后台保活'), findsNothing);
      expect(api.last['extra']['lockConfirmed'], isTrue);
      await t.tap(find.byTooltip('性能模式说明'));
      await t.pumpAndSettle();
      expect(find.text('设备与系统限制'), findsOneWidget);
      await tap(t, '知道了');
      expect(find.text('经典界面'), findsNothing);
      expect(find.text('支持开发者'), findsOneWidget);
      await tap(t, '前往爱发电');
      await tap(t, '保存赞赏码');
      await t.drag(find.text('处理设置'), const Offset(0, -750));
      await t.pumpAndSettle();
      await tap(t, '官方网站');
      expect(
        api.calls,
        containsAllInOrder(['sponsor', 'saveSponsor', 'website']),
      );
    },
  );
  testWidgets(
    'slider immediately changes locally, commits value and keeps the page',
    (t) async {
      final api = await start(t, height: 950);
      await tap(t, '视频超分');
      expect(find.text('自动适配可变帧率'), findsNothing);
      expect(find.text('内存管线'), findsNothing);
      expect(find.text('原片混合'), findsNothing);
      expect(find.byType(Slider), findsNothing);
      await tap(t, '极高');
      await t.pump(const Duration(milliseconds: 260));
      expect(api.last['extra']['export2'], 3);
      expect(api.last['extra'].containsKey('sourceMixPercent'), isFalse);
      await tap(t, '视频补帧');
      final slider = find.byType(Slider);
      final drag = await t.startGesture(t.getCenter(slider));
      await t.pump();
      await drag.moveBy(const Offset(40, 0));
      await t.pump();
      expect(t.widget<Slider>(slider).value, greaterThan(40));
      await drag.up();
      await t.pumpAndSettle();
      await t.pump(const Duration(milliseconds: 260));
      expect(api.last['extra']['sceneCut'], greaterThan(40));
      expect(find.text('质量'), findsOneWidget);
      expect(find.text('质量档'), findsNothing);
      expect(find.text('内存管线'), findsNothing);
      expect(find.text('半分辨率光流'), findsOneWidget);
      await tap(t, '半分辨率光流');
      await tap(t, '高质量');
      expect(api.prefs['quality'], 0);
      expect(find.text('半分辨率光流'), findsNothing);
      await t.pumpWidget(const SizedBox.shrink());
    },
  );
}
