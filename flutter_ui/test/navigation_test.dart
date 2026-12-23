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

void main() {
  test(
    'four export levels persist per tool and old options migrate to high',
    () {
      final api = Device();
      for (final page in [1, 2]) {
        for (final level in [null, -1, 0, 1, 2, 3, 4, 'bad']) {
          final values = restoreOptions({
            'high$page': 0,
            'vfr$page': false,
            'export$page': level,
          });
          final job = snapshot(page, api.prefs, values, [])['spec'];
          final expected = level is int && level >= 0 && level <= 3 ? level : 2;
          expect(job['ExportQuality'], expected);
          expect(job['HighQuality'], expected >= 2);
          expect(job['VfrMode'], 1);
          expect(values.containsKey('vfr$page'), isFalse);
          expect(values['export${3 - page}'], 2);
        }
      }
    },
  );

  Future<Device> start(WidgetTester t, {double height = 820}) async {
    t.view.physicalSize = Size(378, height);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    final api = Device();
    await t.pumpWidget(Studio(engine: api));
    await t.pumpAndSettle();
    return api;
  }

  Future<void> tap(WidgetTester t, String name) async {
    await t.tap(find.text(name).last);
    await t.pumpAndSettle();
    expect(t.takeException(), isNull);
  }

  testWidgets('rapid dock taps select the actual body on the very next frame', (
    t,
  ) async {
    await start(t);
    for (final i in [1, 2, 3, 1, 0, 3, 0, 2, 1]) {
      await t.tap(find.text(['图片放大', '视频补帧', '视频超分', '设置'][i]).last);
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
      await t.drag(find.text('处理设置'), const Offset(0, -750));
      await t.pumpAndSettle();
      expect(find.text('支持开发者'), findsOneWidget);
      await tap(t, '前往爱发电');
      await tap(t, '保存赞赏码');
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
      expect(find.text('原片混合'), findsOneWidget);
      final slider = find.byType(Slider);
      final drag = await t.startGesture(t.getCenter(slider));
      await t.pump();
      await drag.moveBy(const Offset(40, 0));
      await t.pump();
      expect(t.widget<Slider>(slider).value, greaterThan(40));
      await drag.up();
      await t.pumpAndSettle();
      await tap(t, '极高');
      await t.pump(const Duration(milliseconds: 260));
      expect(api.last['extra']['export2'], 3);
      expect(api.last['extra']['sourceMixPercent'], greaterThan(40));
      await tap(t, '视频补帧');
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
