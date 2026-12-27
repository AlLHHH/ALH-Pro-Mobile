import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/support_dialog.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'regression_test.dart' show RegressionDevice, open, tick;

class _Device extends RegressionDevice {
  bool offer = true, saveOk = true;
  bool? browserOk = true;
  int browserRequests = 0;
  final claims = <Object?>[];
  final snoozes = <Object?>[];

  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'claimSupport') {
      claims.add(data);
      return offer;
    }
    if (action == 'snoozeSupport') {
      snoozes.add(data);
      return true;
    }
    return super.call(action, data);
  }

  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'sponsor') {
      browserRequests++;
      if (browserOk == null) {
        throw PlatformException(code: 'browser', message: '未找到可用的浏览器');
      }
      return browserOk;
    }
    if (action == 'saveSponsor') return saveOk;
    return super.native(action, data);
  }
}

Future<void> _finish(
  WidgetTester t,
  _Device api, {
  String action = '知道了',
  int id = 81,
}) async {
  api.status = {
    'busy': true,
    'page': motionBlurPage,
    'pct': 90,
    'message': '处理中',
    'log': '',
  };
  await open(t, api);
  api.status = {
    'busy': false,
    'page': motionBlurPage,
    'message': '已保存到手机相册',
    'supportId': id,
    'outputs': [
      {'uri': 'content://out/1', 'mime': 'video/mp4'},
    ],
  };
  await tick(t);
  expect(find.text('处理结果'), findsOneWidget);
  expect(api.claims, isEmpty);
  await t.tap(find.text(action));
  await t.pumpAndSettle();
}

Future<void> _details(WidgetTester t, _Device api) async {
  await _finish(t, api);
  await t.tap(find.text('支持开发者'));
  await t.pumpAndSettle();
  expect(find.text('前往爱发电'), findsOneWidget);
  expect(find.text('保存赞赏码'), findsOneWidget);
  expect(api.snoozes, isEmpty);
}

Future<void> _openQr(WidgetTester t) async {
  await t.tap(find.bySemanticsLabel('查看完整赞赏码'));
  await t.pumpAndSettle();
  expect(find.byType(Dialog), findsNWidgets(2));
}

void main() {
  for (final action in ['分享', '打开查看', '未到次数', '本次未抽中']) {
    testWidgets('完成后不打断 $action', (t) async {
      final api = _Device()..offer = action != '本次未抽中';
      await _finish(
        t,
        api,
        action: ['分享', '打开查看'].contains(action) ? action : '知道了',
        id: action == '未到次数' ? 0 : 81,
      );
      expect(api.claims, action == '本次未抽中' ? [81] : isEmpty);
      expect(find.byType(SupportDialog), findsNothing);
    });
  }
  testWidgets('左侧下次再说只延后一天，取消后不重放', (t) async {
    final api = _Device();
    await _finish(t, api);
    expect(api.claims, [81]);
    expect(find.textContaining('不再提醒'), findsNothing);
    expect(find.byType(FilledButton), findsNWidgets(2));
    expect(
      t.getCenter(find.text('下次再说')).dx,
      lessThan(t.getCenter(find.text('支持开发者')).dx),
    );
    await t.tap(find.text('下次再说'));
    await t.pumpAndSettle();
    await tick(t);
    expect(api.snoozes, [false]);
    expect(api.claims, [81]);
    expect(find.byType(SupportDialog), findsNothing);
  });
  for (final success in <bool?>[true, false, null]) {
    testWidgets('爱发电跳转成功才延后七天，浏览器返回 $success', (t) async {
      final api = _Device()..browserOk = success;
      await _details(t, api);
      await t.tap(find.text('前往爱发电'));
      await t.pumpAndSettle();
      expect(api.browserRequests, 1);
      expect(api.snoozes, success == true ? [true] : isEmpty);
      if (success == null) {
        expect(find.textContaining('未找到可用的浏览器'), findsOneWidget);
      }
    });
  }
  for (final success in [true, false]) {
    testWidgets('仅保存赞赏码成功时延后七天，返回 $success', (t) async {
      final api = _Device()..saveOk = success;
      await _details(t, api);
      await t.pump(const Duration(seconds: 6));
      expect(api.snoozes, isEmpty);
      await t.tap(find.text('保存赞赏码'));
      await t.pumpAndSettle();
      expect(api.snoozes, success ? [true] : isEmpty);
    });
  }
  testWidgets('只打开支持选项或短暂看图不延长提醒', (t) async {
    final api = _Device();
    await _details(t, api);
    await _openQr(t);
    await t.pump(const Duration(seconds: 3));
    await t.tap(find.byTooltip('关闭').last);
    await t.pumpAndSettle();
    expect(find.byType(Dialog), findsOneWidget);
    expect(find.text('前往爱发电'), findsOneWidget);
    await t.tap(find.byTooltip('关闭'));
    await t.pumpAndSettle();
    expect(find.byType(Dialog), findsNothing);
    expect(find.text('运动模糊'), findsWidgets);
    await t.pump(const Duration(seconds: 5));
    expect(api.snoozes, isEmpty);
  });
  testWidgets('系统返回依次关掉大图和支持面板，不会退出应用或再次弹窗', (t) async {
    final api = _Device();
    await _details(t, api);
    await _openQr(t);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(find.byType(Dialog), findsOneWidget);
    expect(find.bySemanticsLabel('查看完整赞赏码'), findsOneWidget);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(find.byType(Dialog), findsNothing);
    expect(find.text('设置'), findsWidgets);
    expect(api.claims, [81]);
    expect(api.snoozes, isEmpty);
  });
  testWidgets('大图中的保存按钮也只在实际写入相册时延后七天', (t) async {
    final api = _Device();
    await _details(t, api);
    await _openQr(t);
    await t.tap(find.text('保存赞赏码').last);
    await t.pumpAndSettle();
    expect(api.snoozes, [true]);
    expect(find.byType(Dialog), findsOneWidget);
    await t.pump(const Duration(seconds: 6));
    expect(api.snoozes, [true]);
  });
  testWidgets('赞赏码大图连续前台五秒只记一次，后台时间不计入', (t) async {
    final api = _Device();
    await _details(t, api);
    await t.runAsync(
      () => precacheImage(
        const AssetImage('assets/zanshang.jpg'),
        t.element(find.byType(SupportDialog)),
      ),
    );
    await _openQr(t);
    await t.pump(const Duration(seconds: 2));
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    await t.pump(const Duration(seconds: 9));
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pump(const Duration(milliseconds: 4999));
    expect(api.snoozes, isEmpty);
    await t.pump(const Duration(milliseconds: 1));
    expect(api.snoozes, [true]);
    await t.pump(const Duration(seconds: 7));
    expect(api.snoozes, [true]);
  });
  for (final size in [
    const Size(320, 680),
    const Size(720, 320),
    const Size(768, 1024),
  ]) {
    testWidgets('赞助邀请在大字和小屏仍可左右操作 $size', (t) async {
      t.view.devicePixelRatio = 1;
      t.view.physicalSize = size;
      addTearDown(t.view.resetPhysicalSize);
      addTearDown(t.view.resetDevicePixelRatio);
      await t.pumpWidget(
        MaterialApp(
          theme: ThemeData.dark(),
          builder: (context, child) => MediaQuery(
            data: MediaQuery.of(
              context,
            ).copyWith(textScaler: const TextScaler.linear(1.8)),
            child: child!,
          ),
          home: SupportDialog(
            safeGraphics: true,
            onSponsor: () {},
            onSave: () {},
            onQrViewed: () {},
          ),
        ),
      );
      await t.pumpAndSettle();
      await t.ensureVisible(find.text('支持开发者'));
      await t.pumpAndSettle();
      expect(find.text('下次再说').hitTestable(), findsOneWidget);
      expect(find.text('支持开发者').hitTestable(), findsOneWidget);
      expect(t.takeException(), isNull);
    });
  }
}
