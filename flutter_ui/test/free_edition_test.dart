import 'package:alh_mobile/engine.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('free edition includes motion blur and isolates its export settings', () {
    expect(titles, ['图片放大', '视频补帧', '视频超分', '运动模糊', '设置']);
    expect(motionBlurPage, 3);
    expect(settingsPage, 4);
    for (final page in [-1, settingsPage, 5]) {
      expect(() => snapshot(page, {}, defaults, []), throwsRangeError);
    }
    final restored = restoreOptions({'codec3': 1, 'export3': 0, 'scale0': 2});
    expect(restored['scale0'], 2);
    expect(restored['codec3'], 1);
    expect(restored['export3'], 2);
  });
}
