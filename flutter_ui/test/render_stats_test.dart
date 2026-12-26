import 'dart:ui' show FrameTiming;
import 'package:alh_mobile/render_stats.dart';
import 'package:flutter_test/flutter_test.dart';

FrameTiming frame(int start, int build, int raster, [int wait = 0]) {
  final begin = start + wait;
  final finish = begin + build + raster;
  return FrameTiming(
    vsyncStart: start,
    buildStart: begin,
    buildFinish: begin + build,
    rasterStart: begin + build,
    rasterFinish: finish,
    rasterFinishWallTime: finish,
  );
}

void main() {
  test('count actual work once per frame across refresh rate changes', () {
    final stats = RenderStats();
    expect(stats.take(), isNull);
    stats.record([frame(0, 9000, 12000)], 60);
    stats.record([
      frame(3000000, 9000, 12000, 4000),
      frame(4000000, 50000, 60000),
    ], 120);
    expect(stats.take(), {
      'minHz': 60,
      'maxHz': 120,
      'frames': 3,
      'over': 2,
      'slow': 1,
      'buildUs': 50000,
      'rasterUs': 60000,
      'vsyncUs': 4000,
    });
    expect(stats.take(), isNull);
    stats.record([frame(0, 1, 1)], double.nan);
    final next = stats.take()!;
    expect(next['minHz'], 60);
    expect(next['maxHz'], 60);
    expect(next['slow'], 0);
    expect(next['buildUs'], 1);
  });
}
