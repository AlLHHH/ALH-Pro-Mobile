import 'dart:convert';
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'interaction_recovery_test.dart'
    show FaultDevice, tab, moveToStart, closeStudio;
import 'regression_test.dart' show open;

void main() {
  test('运动模糊参数按页存储，导出快照隔离补帧与超分', () {
    for (int algorithm in [0, 1]) {
      for (int direction in [0, 1, 2]) {
        final x = readOptions(
          jsonEncode({
            'blurAlgorithm': algorithm,
            'blurDirection': direction,
            'blurRate': 71,
            'blurBlend': 32,
            'blurKeepAudio': false,
            'dedup': true,
            'codec3': 1,
            'bitrateKbps3': 14750,
            'gop3': 4,
          }),
        );
        MapData spec(int page) => snapshot(page, {}, x, [])['spec'];
        expect(spec(motionBlurPage), {
          'BlurAlgorithm': algorithm,
          'BlurDirection': direction,
          'BlurRate': 71,
          'BlurBlend': 32,
          'KeepAudio': false,
          'VfrMode': 1,
          'VideoCodec': 1,
          'VideoBitrateKbps': 14750,
          'VideoBitrateMode': 0,
          'VideoKeyFrameSec': 10,
          'ExportQuality': 2,
          'HighQuality': true,
        });
        for (final i in [0, 1, 2]) {
          expect(spec(i).keys.where((key) => key.startsWith('Blur')), isEmpty);
        }
        expect(spec(2)['KeepAudio'], true);
        expect(spec(2)['VideoBitrateKbps'], 0);
      }
    }
  });
  test('运动模糊无效参数单独恢复，零值有效', () {
    expect(
      readOptions(
        '{"blurAlgorithm":2,"blurDirection":-1,"blurRate":101,"blurBlend":-5,"blurKeepAudio":"true"}',
      ),
      defaults,
    );
    expect(readOptions('{"blurRate":0,"blurBlend":0}')['blurRate'], 0);
    expect(readOptions('{"blurRate":0,"blurBlend":0}')['blurBlend'], 0);
  });
  testWidgets('独立页仅提供两种算法，调整融合与方向后启动，保留批次参数', (t) async {
    final api = FaultDevice();
    await open(t, api);
    await t.tap(tab(motionBlurPage));
    await t.pumpAndSettle();
    expect(find.text('放大倍率'), findsNothing);
    expect(find.text('补帧倍率'), findsNothing);
    expect(find.text('超分模型'), findsNothing);
    expect(find.text('模糊率控制拖影长度，融合效果控制拖影浓淡。'), findsOneWidget);
    expect(
      t.widget<Choice>(find.byKey(const ValueKey('blurAlgorithm'))).items,
      ['快速', '高质量 (ALH)'],
    );
    for (final key in ['blurRate', 'blurBlend']) {
      final slider = t.widget<Adjustment>(find.byKey(ValueKey(key)));
      expect(slider.suffix, '%');
      slider.onChanged(key == 'blurRate' ? 72 : 35);
    }
    await t.tap(find.text('高质量 (ALH)'));
    await t.pumpAndSettle();
    await t.tap(find.text('向后'));
    await t.pumpAndSettle();
    await t.tap(find.text('选择视频'));
    await t.pumpAndSettle();
    await moveToStart(t, motionBlurPage);
    await t.tap(find.text('开始处理'));
    await t.pump();
    await t.pump(const Duration(milliseconds: 100));
    final spec = api.started.single['spec'];
    expect(spec['BlurAlgorithm'], 1);
    expect(spec['BlurRate'], 72);
    expect(spec['BlurBlend'], 35);
    expect(spec['BlurDirection'], 1);
    await closeStudio(t);
  });
  testWidgets('恢复正在运行的运动模糊任务时不跳到超分或设置', (t) async {
    final api = FaultDevice()
      ..status = {
        'busy': true,
        'page': motionBlurPage,
        'pct': 20,
        'message': '处理中',
        'log': '',
      };
    await open(t, api);
    expect(t.widget<Dock>(find.byType(Dock)).selected, motionBlurPage);
    await t.tap(tab(2));
    await t.pumpAndSettle();
    await t.tap(find.text('运动模糊处理中'));
    await t.pumpAndSettle();
    expect(t.widget<Dock>(find.byType(Dock)).selected, motionBlurPage);
    await closeStudio(t);
  });
}
