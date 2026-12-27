import 'dart:convert';

import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import 'regression_test.dart' show RegressionDevice, open, tick;

void main() {
  test('旧配置和损坏的 JPG 质量恢复为 92，保留其他参数', () {
    expect(readOptions('{"jpeg":1}')['jpegQuality'], 92);
    for (final bad in [null, -1, 0, 101, 1.5, '99', true, [], {}]) {
      final x = readOptions(
        jsonEncode({'jpeg': 1, 'jpegQuality': bad, 'detail': 64}),
      );
      expect(x['jpegQuality'], 92);
      expect(x['detail'], 64);
      expect(snapshot(0, RegressionDevice().prefs, x, [])['jpegQuality'], 92);
    }
    expect(defaults['jpeg'], 0);
    expect(defaults['jpegQuality'], 92);
  });

  test('所有 JPG 档位保存后可还原，批次固定质量且不影响 PNG 和视频', () {
    final prefs = RegressionDevice().prefs;
    for (int q = 1; q <= 100; q++) {
      final x = readOptions(jsonEncode({'jpeg': 1, 'jpegQuality': q}));
      final job = snapshot(0, prefs, x, [
        {'uri': 'content://image/1'},
        {'uri': 'content://image/2'},
      ]);
      for (int page in [1, 2]) {
        final video = snapshot(page, prefs, x, []);
        expect(video.containsKey('jpegQuality'), isFalse);
        expect(video.containsKey('jpeg'), isFalse);
      }
      x['jpeg'] = 0;
      x['jpegQuality'] = 101 - q;
      final png = snapshot(0, prefs, x, []);
      expect(png['jpeg'], isFalse);
      expect(png.containsKey('jpegQuality'), isFalse);
      expect(job['files'], hasLength(2));
      expect(job['jpeg'], true);
      expect(job['jpegQuality'], q);
    }
  });

  final control = find.byKey(const ValueKey('jpegQuality'));
  final slider = find.descendant(of: control, matching: find.byType(Slider));
  Future<void> reveal(WidgetTester t, Finder target) async {
    await Scrollable.ensureVisible(t.element(target), alignment: .45);
    await t.pumpAndSettle();
  }

  testWidgets('PNG 隐藏滑杆，JPG 可调到两端，切换与重启保留选项', (t) async {
    final api = RegressionDevice();
    await open(t, api);
    expect(control, findsNothing);
    await reveal(t, find.text('JPG'));
    final position = Scrollable.of(t.element(find.text('JPG'))).position;
    final offset = position.pixels;
    await t.tap(find.text('JPG'));
    await tick(t);
    expect(position.pixels, offset, reason: '空间够用时保持滚动位置');
    await reveal(t, slider);
    expect(t.widget<Slider>(slider).value, 92);
    for (final q in [1, 100]) {
      final rect = t.getRect(slider);
      await t.tapAt(
        Offset(q == 1 ? rect.left + 2 : rect.right - 2, rect.center.dy),
      );
      await tick(t);
      expect(
        find.descendant(of: control, matching: find.text('$q')),
        findsOneWidget,
      );
      expect(api.last['extra']['jpegQuality'], q);
    }
    await t.tap(find.text('PNG'));
    await tick(t);
    expect(control, findsNothing);
    expect(api.last['extra']['jpeg'], 0);
    expect(api.last['extra']['jpegQuality'], 100);
    await t.tap(find.text('JPG'));
    await tick(t);
    expect(t.widget<Slider>(slider).value, 100);
    final saved = jsonEncode(api.last['extra']);
    await t.pumpWidget(const SizedBox.shrink());
    await t.pumpWidget(Studio(engine: RegressionDevice()..extra = saved));
    await tick(t);
    expect(t.widget<Slider>(slider).value, 100);
    expect(t.takeException(), isNull);
  });

  for (final animate in [true, false]) {
    testWidgets('JPG 滑杆展开后完整显示在底栏上方，动画 $animate', (t) async {
      final api = RegressionDevice()
        ..extra = jsonEncode({'animations': animate});
      await open(t, api);
      t.view.physicalSize = const Size(390, 745);
      await t.pumpAndSettle();
      final jpg = find.text('JPG');
      final dock = find.byType(Dock);
      final position = Scrollable.of(t.element(jpg)).position;
      final delta = t.getBottomLeft(jpg).dy - t.getTopLeft(dock).dy + 20;
      position.jumpTo(position.pixels + delta);
      await t.pumpAndSettle();
      final before = position.pixels;
      await t.tap(jpg);
      await tick(t);
      expect(position.pixels, greaterThan(before));
      expect(t.getBottomLeft(slider).dy, lessThan(t.getTopLeft(dock).dy));
      expect(t.getTopLeft(jpg).dy, greaterThan(0));
      expect(t.takeException(), isNull);
    });
  }

  testWidgets('窄屏拖动后立即转后台，最后一次质量写入设置', (t) async {
    final api = RegressionDevice()..extra = '{"jpeg":1,"jpegQuality":77}';
    await open(t, api);
    t.view.physicalSize = const Size(320, 620);
    await t.pumpAndSettle();
    await reveal(t, slider);
    expect(t.widget<Slider>(slider).value, 77);
    final rect = t.getRect(slider);
    await t.dragFrom(rect.center, Offset(-rect.width, 0));
    await t.pump();
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    await t.pump();
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await tick(t);
    expect(api.last['extra']['jpegQuality'], 1);
    expect(t.takeException(), isNull);
  });
}
