import 'dart:ui' show SemanticsAction;
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/support_panel.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'regression_test.dart' show RegressionDevice, open;

class OutputDevice extends RegressionDevice {
  final destinations = <(String, Object?)>[];
  bool missingViewer = false;
  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'openOutput' || action == 'shareOutput') {
      destinations.add((action, data));
      if (missingViewer)
        throw PlatformException(code: 'no_viewer', message: '没有可用应用');
      return true;
    }
    return super.native(action, data);
  }
}

void main() {
  for (final action in ['打开查看', '分享 (2)', '知道了', '缺少查看器', '无有效结果']) {
    testWidgets('完成对话框 $action 只使用本批有效输出', (t) async {
      final api = OutputDevice()..missingViewer = action == '缺少查看器';
      api.status = {
        'busy': true,
        'page': 2,
        'paused': true,
        'pct': 99,
        'message': '等待',
        'log': '',
      };
      await open(t, api);
      final outputs = <Object?>[
        null,
        {},
        {'uri': 17, 'mime': 'video/mp4'},
        {'uri': '', 'mime': 'video/mp4'},
        {'uri': 'content://bad', 'mime': ''},
      ];
      if (action != '无有效结果') {
        outputs.addAll([
          for (final i in [1, 2])
            {
              'uri': 'content://out/$i',
              'mime': 'video/mp4',
              'extra': 'private',
            },
        ]);
      }
      api.status = {
        'busy': false,
        'page': 2,
        'message': '已完成',
        'outputs': outputs,
      };
      await t.pump(const Duration(milliseconds: 500));
      await t.pumpAndSettle();
      expect(find.text('处理结果'), findsOneWidget);
      if (action == '无有效结果') {
        expect(find.text('打开查看'), findsNothing);
        expect(find.textContaining('分享'), findsNothing);
      }
      final label = switch (action) {
        '缺少查看器' => '打开查看',
        '无有效结果' => '知道了',
        _ => action,
      };
      await t.tap(
        find.descendant(
          of: find.byType(AlertDialog),
          matching: find.text(label),
        ),
      );
      await t.pumpAndSettle();
      expect(find.text('处理结果'), findsNothing);
      if (label == '知道了') {
        expect(api.destinations, isEmpty);
      } else {
        final (method, data) = api.destinations.single;
        if (label == '打开查看') {
          expect(method, 'openOutput');
          expect(data, {'uri': 'content://out/1', 'mime': 'video/mp4'});
        } else {
          expect(method, 'shareOutput');
          expect(data, {
            'uris': ['content://out/1', 'content://out/2'],
            'mime': 'video/mp4',
          });
        }
        if (api.missingViewer)
          expect(find.textContaining('没有可用应用'), findsOneWidget);
      }
      await t.pumpWidget(const SizedBox());
    });
  }

  for (final width in [320.0, 390.0, 768.0]) {
    testWidgets('宽度 $width 支持页预览、关闭、保存、跳转独立回调', (t) async {
      t.view.devicePixelRatio = 1;
      t.view.physicalSize = Size(width, 720);
      addTearDown(t.view.resetPhysicalSize);
      addTearDown(t.view.resetDevicePixelRatio);
      var save = 0, visit = 0;
      await t.pumpWidget(
        MaterialApp(
          theme: width == 390 ? ThemeData.dark() : ThemeData.light(),
          builder: (context, child) => MediaQuery(
            data: MediaQuery.of(
              context,
            ).copyWith(textScaler: TextScaler.linear(width == 320 ? 1.6 : 1)),
            child: child!,
          ),
          home: Scaffold(
            body: SingleChildScrollView(
              child: SupportPanel(
                onSave: () => save++,
                onSponsor: () => visit++,
              ),
            ),
          ),
        ),
      );
      await t.pumpAndSettle();
      await t.tap(find.bySemanticsLabel('查看完整赞赏码'));
      await t.pumpAndSettle();
      expect(find.byType(Dialog), findsOneWidget);
      await t.tap(find.byTooltip('关闭'));
      await t.pumpAndSettle();
      expect([save, visit], [0, 0]);
      await t.tap(find.bySemanticsLabel('查看完整赞赏码'));
      await t.pumpAndSettle();
      final button = find.descendant(
        of: find.byType(Dialog),
        matching: find.text('保存赞赏码'),
      );
      await t.ensureVisible(button);
      await t.pumpAndSettle();
      await t.tap(button);
      await t.pumpAndSettle();
      expect(find.byType(Dialog), findsNothing);
      expect([save, visit], [1, 0]);
      await t.tap(find.text('前往爱发电'));
      await t.pumpAndSettle();
      expect([save, visit], [1, 1]);
    });
  }

  for (final mode in ['portrait', 'tablet', 'landscape', 'narrow']) {
    testWidgets('全部页面切换适配 $mode 的安全区、字体和底栏', (t) async {
      final size = switch (mode) {
        'portrait' => const Size(390, 844),
        'tablet' => const Size(1024, 1366),
        'landscape' => const Size(812, 375),
        _ => const Size(320, 640),
      };
      t.view.devicePixelRatio = 1;
      t.view.physicalSize = size;
      t.view.padding = const FakeViewPadding(top: 34, bottom: 21);
      t.platformDispatcher.textScaleFactorTestValue = mode == 'narrow'
          ? 1.5
          : 1;
      addTearDown(t.platformDispatcher.clearTextScaleFactorTestValue);
      addTearDown(t.view.resetPadding);
      addTearDown(t.view.resetPhysicalSize);
      addTearDown(t.view.resetDevicePixelRatio);
      final api = RegressionDevice();
      api.prefs['theme'] = mode == 'landscape' ? 2 : 1;
      await t.pumpWidget(Studio(engine: api));
      await t.pumpAndSettle();
      for (final slot in [for (int i = 1; i < titles.length; i++) i, 0]) {
        final dock = find.byType(Dock);
        final rect = t.getRect(dock);
        expect(rect.width, lessThanOrEqualTo(380));
        expect(rect.bottom, lessThanOrEqualTo(size.height - 21));
        expect(rect.center.dx, closeTo(size.width / 2, .01));
        await t.tap(
          find.descendant(of: dock, matching: find.text(titles[slot])),
        );
        await t.pumpAndSettle();
        expect(t.widget<Dock>(dock).selected, slot);
        expect(t.takeException(), isNull);
      }
      await t.pumpWidget(const SizedBox());
    });
  }

  for (final glass in [true, false]) {
    testWidgets('玻璃 $glass 下读屏选择每个标签只触发一次', (t) async {
      final calls = <int>[];
      await t.pumpWidget(
        MaterialApp(
          home: Center(
            child: SizedBox(
              width: 324,
              child: Dock(glass: glass, selected: 0, onSelect: calls.add),
            ),
          ),
        ),
      );
      final order = [2, 1, for (int i = 3; i < titles.length; i++) i, 0];
      for (final slot in order) {
        final target = find.bySemanticsLabel(titles[slot]);
        final node = t.getSemantics(target);
        t.binding.renderViews.single.owner!.semanticsOwner!.performAction(
          node.id,
          SemanticsAction.tap,
        );
        await t.pumpAndSettle();
      }
      expect(calls, order);
    });
  }
}
