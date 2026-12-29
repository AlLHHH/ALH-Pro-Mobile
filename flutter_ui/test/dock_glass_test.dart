import 'dart:ui' as ui;
import 'package:alh_mobile/dock.dart';
import 'package:alh_mobile/dock_glass.dart';
import 'package:alh_mobile/dock_lens.dart';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/widgets.dart' show BounceMotion;
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart' show RenderRepaintBoundary;
import 'package:flutter_test/flutter_test.dart';

void main() {
  testWidgets('只压低边缘白线，保留玻璃面反光和回落末段亮度连续性', (t) async {
    await t.runAsync(() async {
      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_surface.frag',
      );
      final material = program.fragmentShader();
      const size = Size(120, 56);
      const w = 360, h = 168;
      try {
        for (final surface in [null, material]) {
          for (final dark in [false, true]) {
            for (final tray in [true, false]) {
              int? previousPeak;
              for (final depth in [0.0, .01, .02, .5, 1.0]) {
                final recorder = ui.PictureRecorder();
                final canvas = Canvas(recorder)..scale(3);
                DockReflection(
                  dark,
                  depth,
                  tray ? 0 : depth,
                  surface,
                  tray: tray,
                ).paint(canvas, size);
                final picture = recorder.endRecording();
                final frame = await picture.toImage(w, h);
                picture.dispose();
                try {
                  final data = (await frame.toByteData())!;
                  int alpha(int x, int y) => data.getUint8((y * w + x) * 4 + 3);
                  int peak = 0;
                  for (int y = 0; y < 9; y++) {
                    for (int x = 0; x < w; x++) {
                      if (alpha(x, y) > peak) peak = alpha(x, y);
                    }
                  }
                  final detail =
                      'tray=$tray dark=$dark shader=${surface != null} depth=$depth';
                  expect(
                    peak,
                    inInclusiveRange(5, dark ? 132 : 202),
                    reason: detail,
                  );
                  if (depth == .01 || depth == .02) {
                    expect(
                      (peak - previousPeak!).abs(),
                      lessThanOrEqualTo(2),
                      reason: detail,
                    );
                  }
                  previousPeak = peak;
                  if (depth == 0 && tray) {
                    // The narrow line is dimmed independently of the old wash.
                    final expectedRim = surface == null
                        ? (dark ? 73 : 136)
                        : (dark ? 97 : 171);
                    final expectedBody = surface == null
                        ? (dark ? 15 : 36)
                        : (dark ? 6 : 11);
                    expect(peak, closeTo(expectedRim, 6), reason: detail);
                    expect(
                      alpha(180, 30),
                      closeTo(expectedBody, 2),
                      reason: detail,
                    );
                  }
                  // The original soft wash is still present 10 dp inside.
                  expect(alpha(180, 30), greaterThan(0), reason: detail);
                } finally {
                  frame.dispose();
                }
              }
            }
          }
        }
      } finally {
        material.dispose();
      }
    });
  });

  testWidgets('背景经过静息与拖动透镜时，整行文字区域保持对比度', (t) async {
    await t.runAsync(() async {
      const size = Size(162, 56);
      Future<ui.Image> render(void Function(Canvas canvas) paint) async {
        final recorder = ui.PictureRecorder();
        paint(Canvas(recorder));
        final picture = recorder.endRecording();
        try {
          return await picture.toImage(162, 56);
        } finally {
          picture.dispose();
        }
      }

      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_surface.frag',
      );
      final material = program.fragmentShader();
      try {
        for (final surface in [null, material]) {
          for (final background in [
            Colors.white,
            Colors.black,
            Colors.tealAccent,
            Colors.deepOrange,
          ]) {
            for (final dark in [false, true]) {
              final inks = [
                DockSurface.secondaryInk(dark).computeLuminance(),
                DockSurface.accentLabel(dark).computeLuminance(),
              ];
              for (final (depth, bend) in const [
                (0.0, 0.0),
                (1.0, 0.0),
                (1.0, .74),
                (1.0, -.74),
                (1.0, 1.0),
                (1.0, -1.0),
                (.5, -.4),
              ]) {
                final rect = Rect.fromCenter(
                  center: Offset(58.25 + 23.5 * depth, 28),
                  width: 88.5 * (1 + .25 * depth + .13 * bend.abs()),
                  height: 48 + 12 * depth - 7 * bend.abs(),
                );
                // 实际顺序：页面、磨砂底座、玻璃底色和反射。文字不经过图标滤镜。
                final frame = await render((canvas) {
                  canvas.drawColor(background, BlendMode.src);
                  DockVeil(dark, depth).paint(canvas, size);
                  DockReflection(
                    dark,
                    depth,
                    0,
                    surface,
                    tray: true,
                  ).paint(canvas, size);
                  canvas.drawRRect(
                    liquidContour(rect.size, bend).toRRect(rect),
                    Paint()..color = DockCapsule.tint(dark, depth),
                  );
                  canvas.translate(rect.left, rect.top);
                  DockReflection(
                    dark,
                    depth,
                    bend,
                    surface,
                  ).paint(canvas, rect.size);
                });
                try {
                  final pixels = (await frame.toByteData())!;
                  var worst = double.infinity;
                  var point = Offset.zero;
                  for (var y = 33; y <= 46; y++) {
                    for (var x = 0; x < 162; x++) {
                      final i = (y * 162 + x) * 4;
                      final luma = Color.fromARGB(
                        255,
                        pixels.getUint8(i),
                        pixels.getUint8(i + 1),
                        pixels.getUint8(i + 2),
                      ).computeLuminance();
                      for (final ink in inks) {
                        final ratio = (ink + .05) / (luma + .05);
                        final contrast = ratio > 1 ? ratio : 1 / ratio;
                        if (contrast < worst) {
                          worst = contrast;
                          point = Offset(x.toDouble(), y.toDouble());
                        }
                      }
                    }
                  }

                  expect(
                    worst,
                    greaterThanOrEqualTo(4.5),
                    reason:
                        '背景 $background，深色 $dark，镜面 ${surface != null}，按压 $depth，形变 $bend，位置 $point',
                  );
                } finally {
                  frame.dispose();
                }
              }
            }
          }
        }
      } finally {
        material.dispose();
      }
    });
  });
  testWidgets('真实着色器保留平面、边缘色散、轮廓抗锯齿和预乘透明度', (t) async {
    await t.runAsync(() async {
      // 测试引擎不支持滤镜时，以画笔绑定相同纹理和尺寸，直接检验着色器输出。
      const width = 161, height = 101;
      Future<ui.Image> draw(void Function(Canvas) paint) async {
        final recorder = ui.PictureRecorder();
        paint(Canvas(recorder));
        final picture = recorder.endRecording();
        try {
          return await picture.toImage(width, height);
        } finally {
          picture.dispose();
        }
      }

      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_glass.frag',
      );
      final source = await draw((canvas) {
        final paint = Paint()..color = Colors.white;
        for (final x in [80.0, 111.0, 115.0, 120.5, 141.0]) {
          canvas.drawRect(Rect.fromLTWH(x, 46, 3, 9), paint);
        }
      });
      final shader = program.fragmentShader();
      try {
        shader.setImageSampler(0, source);
        shader
          ..setFloat(0, 161)
          ..setFloat(1, 101);
        for (final bend in [-.4, .4]) {
          configureDockGlass(
            shader,
            const Rect.fromLTWH(37.5, 22.5, 86, 56),
            const Size(161, 101),
            1,
            bend,
          );
          final result = await draw((canvas) {
            canvas.drawPaint(Paint()..shader = shader);
          });
          try {
            final data = (await result.toByteData())!;
            int channel(int x, int c) =>
                data.getUint8((50 * width + x) * 4 + c);
            expect(channel(81, 3), 255);
            expect(channel(142, 3), 255);
            // 115..117 的线条随曲面向外折射，临近轮廓的细线不被扯断。
            expect(channel(118, 3), greaterThan(0));
            // 同一张图只关闭色散，平面不变，曲面内的笔画会出现通道差异。
            shader.setFloat(11, 0);
            final neutral = await draw((canvas) {
              canvas.drawPaint(Paint()..shader = shader);
            });
            try {
              final plain = (await neutral.toByteData())!;
              final line = 50 * width * 4;
              expect(
                plain.getUint32(line + 81 * 4),
                data.getUint32(line + 81 * 4),
              );
              expect(
                [for (int x = 112; x <= 123; ++x) x].any(
                  (x) =>
                      plain.getUint8(line + x * 4) != channel(x, 0) ||
                      plain.getUint8(line + x * 4 + 2) != channel(x, 2),
                ),
                isTrue,
              );
            } finally {
              neutral.dispose();
            }
            expect(channel(123, 3), inInclusiveRange(100, 154));
            expect(channel(122, 3), 255);
            expect(channel(124, 3), 0);
            for (var i = 0; i < data.lengthInBytes; i += 4) {
              final a = data.getUint8(i + 3);
              if (data.getUint8(i) > a ||
                  data.getUint8(i + 1) > a ||
                  data.getUint8(i + 2) > a) {
                fail('像素 ${i ~/ 4} 超出预乘透明度范围');
              }
            }
          } finally {
            result.dispose();
          }
        }
      } finally {
        shader.dispose();
        source.dispose();
      }
    });
  });

  testWidgets('底座静止时两侧对称折射页面，中心不偏移且不发生色散', (t) async {
    await t.runAsync(() async {
      const width = 161, height = 101;
      const box = Rect.fromLTWH(0, 0, 161, 101);
      Future<ui.Image> render(Paint paint) {
        final recorder = ui.PictureRecorder();
        Canvas(recorder).drawRect(box, paint);
        final picture = recorder.endRecording();
        return picture.toImage(width, height).whenComplete(picture.dispose);
      }

      final program = await ui.FragmentProgram.fromAsset(
        'shaders/dock_glass.frag',
      );
      final source = await render(
        Paint()
          ..shader = const LinearGradient(
            colors: [Colors.black, Colors.white],
          ).createShader(box),
      );
      final shader = program.fragmentShader();
      try {
        shader
          ..setImageSampler(0, source)
          ..setFloat(0, box.width)
          ..setFloat(1, box.height);
        configureDockGlass(shader, box, box.size, 1, 0, backdrop: true);
        final result = await render(Paint()..shader = shader);
        try {
          final before = (await source.toByteData())!;
          final after = (await result.toByteData())!;
          int shift(int x) {
            final offset = (50 * width + x) * 4;
            final red = after.getUint8(offset);
            expect(after.getUint8(offset + 1), red);
            expect(after.getUint8(offset + 2), red);
            return red - before.getUint8(offset);
          }

          expect(shift(80), 0);
          expect(shift(0).abs(), lessThanOrEqualTo(1));
          expect(shift(160).abs(), lessThanOrEqualTo(1));
          expect(shift(20), greaterThan(12));
          expect(shift(140), closeTo(-shift(20), 1));
        } finally {
          result.dispose();
        }
        // 实机传入整屏纹理。底栏移到下方后，屏幕中部原来的焦点必须消失。
        configureDockGlass(
          shader,
          const Rect.fromLTWH(8, 56, 145, 36),
          box.size,
          1,
          0,
          backdrop: true,
        );
        final moved = await render(Paint()..shader = shader);
        try {
          final before = (await source.toByteData())!;
          final after = (await moved.toByteData())!;
          for (final y in [20, 50, 55, 93]) {
            for (var x = 0; x < width; x++) {
              final offset = (y * width + x) * 4;
              expect(after.getUint32(offset), before.getUint32(offset));
            }
          }
          final left = (74 * width + 15) * 4;
          expect(after.getUint8(left) - before.getUint8(left), greaterThan(4));
        } finally {
          moved.dispose();
        }
      } finally {
        shader.dispose();
        source.dispose();
      }
    });
  });

  testWidgets('背景先模糊后折射，滚动到字行下的高对比细线不能透出', (t) async {
    final key = GlobalKey();
    // 测试引擎不能将着色器作为滤镜。用单位矩阵模拟第二次读取，
    // 单独验证两次读取间的模糊没有丢失。真实折射另由像素测试覆盖。
    final lens = ui.ImageFilter.matrix(Matrix4.identity().storage);
    Rect? target;
    Size? viewport;
    await t.pumpWidget(
      Directionality(
        textDirection: TextDirection.ltr,
        child: Center(
          child: RepaintBoundary(
            key: key,
            child: SizedBox(
              width: 160,
              height: 64,
              child: Stack(
                fit: StackFit.expand,
                children: [
                  Row(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (var i = 0; i < 40; i++)
                        Expanded(
                          child: ColoredBox(
                            color: i.isEven ? Colors.white : Colors.black,
                          ),
                        ),
                    ],
                  ),
                  DockSurface(
                    dark: false,
                    depth: 0,
                    refraction: (bounds, screen) {
                      target = bounds;
                      viewport = screen;
                      return lens;
                    },
                    child: const SizedBox.expand(),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
    await t.pumpAndSettle();
    expect(find.byType(BackdropFilter), findsOneWidget);
    expect(viewport, const Size(800, 600));
    expect(target, const Rect.fromLTWH(320, 268, 160, 64));
    final area =
        key.currentContext!.findRenderObject() as RenderRepaintBoundary;
    await t.runAsync(() async {
      final frame = await area.toImage();
      try {
        final data = (await frame.toByteData())!;
        int channel(int x, int y) => data.getUint8((160 * y + x) * 4);
        for (final y in [18, 44]) {
          expect((channel(78, y) - channel(82, y)).abs(), lessThan(8));
        }
        expect(channel(78, 18), inInclusiveRange(150, 240));
      } finally {
        frame.dispose();
      }
    });
  });

  final pill = find.byKey(const ValueKey('selection-capsule'));
  final slotWidth = (316 - 8) / titles.length;
  Widget fixture({
    bool glass = true,
    bool reduce = false,
    bool contrast = false,
    bool dark = false,
    double width = 316,
    int selected = 1,
    ValueChanged<int>? select,
  }) => MaterialApp(
    theme: dark ? ThemeData.dark() : ThemeData.light(),
    home: MediaQuery(
      data: MediaQueryData(disableAnimations: reduce, highContrast: contrast),
      child: Center(
        child: SizedBox(
          width: width,
          child: Dock(
            selected: selected,
            glass: glass,
            onSelect: select ?? (_) {},
          ),
        ),
      ),
    ),
  );

  testWidgets('compact icons and labels keep the existing tap and lens sizes', (
    t,
  ) async {
    final tabs = <int>[];
    await t.pumpWidget(fixture(width: 320, select: tabs.add));
    await t.pumpAndSettle();
    final dock = t.getRect(find.byType(Dock));
    expect(dock.height, 56);
    expect(t.getSize(pill).height, 48);
    expect(find.byType(DockLens), findsOneWidget);
    for (int i = 0; i < titles.length; ++i) {
      final label = find.text(titles[i]);
      expect(t.widget<Text>(label).style!.fontSize, 10.5);
      final x = dock.left + 4 + (i + .5) * (dock.width - 8) / titles.length;
      await t.tapAt(Offset(x, dock.top + 3));
      await t.pumpAndSettle();
      expect(tabs.last, i);
    }
  });

  test(
    'wider rim reaches the inner strokes while the optical centre stays flat',
    () {
      const size = Size(86, 56);
      for (final sign in [-1.0, 1.0]) {
        final icon = Offset(10 * sign, -9);
        final rim = Offset(37 * sign, 0);
        final top = const Offset(0, -19);
        final edge = Offset(43 * sign, 0);
        Offset shift(Offset p) => refractDockPoint(p, size, 1, 0) - p;
        expect(shift(icon).distance, inInclusiveRange(.6, 1.1));
        expect(shift(top).distance, inInclusiveRange(1.3, 1.8));
        expect(shift(rim).dx * sign, inInclusiveRange(.4, 1.6));
        expect(shift(Offset(33 * sign, 0)).dx * sign, greaterThan(1.5));
        expect(shift(Offset(28 * sign, 0)).dx * sign, greaterThan(.5));
        expect(shift(Offset(24 * sign, 0)).dx * sign, greaterThan(0));
        expect(shift(Offset(23 * sign, 0)).dx * sign, greaterThan(.4));
        expect(shift(const Offset(0, 8)).dy, greaterThan(.4));
        expect(shift(Offset(19 * sign, 0)), Offset.zero);
        expect(shift(const Offset(0, 4)), Offset.zero);
        expect(shift(const Offset(0, 9)).dy, greaterThan(0));
        expect(shift(edge), Offset.zero);
        double previous = 0;
        for (int i = 1; i <= 440; i++) {
          final p = Offset(sign * i / 10, 0);
          final projected = refractDockPoint(p, size, 1, 0).dx * sign;
          expect(projected - previous, inInclusiveRange(.07, .15));
          previous = projected;
        }
        expect(shift(Offset(sign * 43.01, 0)), Offset.zero);
        expect(shift(const Offset(0, -28)).dy, 0);
        expect(shift(const Offset(0, 28)).dy, 0);
      }
    },
  );

  testWidgets('偏心按下后慢拖与急转逐帧跟手，抬起才提交和吸附', (t) async {
    for (final ms in [8, 16]) {
      final selected = <int>[];
      await t.pumpWidget(fixture(select: selected.add));
      await t.pumpAndSettle();
      final center = t.getCenter(pill);
      final down = center + const Offset(14, 5);
      final g = await t.startGesture(down);
      for (final x in [1.0, 1.25, 1.5, 2.0, 1.75, 26.0, 95.0, -23.0, 43.0]) {
        await g.moveTo(down + Offset(x, 0));
        await t.pump(Duration(milliseconds: ms));
        expect(t.getCenter(pill).dx, closeTo(center.dx + x, .001));
        expect(selected, isEmpty);
      }
      await g.up();
      expect(selected, [2]);
      await t.pump();
      await t.pump(const Duration(milliseconds: 145));
      expect(t.getCenter(pill).dx, closeTo(center.dx + slotWidth, .001));
      await t.pumpAndSettle();
      await t.pumpWidget(const SizedBox());
    }
  });

  testWidgets('急转只换方向，不收腰或错位，停住后恢复按压形态', (t) async {
    for (final hz in [60.0, 90.0, 120.0]) {
      t.view.display.refreshRate = hz;
      addTearDown(t.view.display.resetRefreshRate);
      final frame = Duration(microseconds: (1e6 / hz).round());
      await t.pumpWidget(fixture());
      final center = t.getCenter(pill);
      final finger = await t.startGesture(center);
      await t.pumpAndSettle();
      final held = t.getRect(pill);
      final n = (hz / 10).round();
      double bend() =>
          t.widget<GlassSelection>(find.byType(GlassSelection)).bend;
      for (var i = 1; i <= n; i++) {
        await finger.moveTo(center + Offset(60 * i / n, 0));
        await t.pump(frame);
        if (i == 1) expect(bend(), greaterThan(0));
      }
      final fast = t.getRect(pill);
      expect(
        (fast.width - held.width) / slotWidth,
        inInclusiveRange(10 / 77, 14 / 77),
      );
      expect(bend(), greaterThan(.7));
      for (var i = 1; i <= n; i++) {
        final next = center + Offset(60 * (n - i) / n, 0);
        await finger.moveTo(next);
        await t.pump(frame);
        final shape = t.getRect(pill);
        expect(shape.center.dx, closeTo(next.dx, .001));
        expect(shape.width, greaterThanOrEqualTo(fast.width - .01));
        expect(shape.height, lessThanOrEqualTo(fast.height + .01));
      }
      expect(bend(), lessThan(-.6));
      await t.pumpAndSettle(frame);
      expect(t.getRect(pill), held);
      expect(bend(), 0);
      expect(t.binding.hasScheduledFrame, isFalse);
      await finger.up();
      await t.pumpAndSettle();
      await t.pumpWidget(const SizedBox());
    }
  });

  testWidgets('松手回到身后的格子时柔和起步，顺势吸附保留滑动速度', (t) async {
    for (final ms in [8, 11, 16]) {
      final firstStep = <double>[];
      for (final dx in [slotWidth / 2 - 2.5, slotWidth / 2 + 2.5]) {
        await t.pumpWidget(fixture());
        final center = t.getCenter(pill);
        final finger = await t.startGesture(center);
        await t.pumpAndSettle();
        for (var i = 1; i <= 5; i++) {
          await finger.moveTo(center + Offset(dx * i / 5, 0));
          await t.pump(Duration(milliseconds: ms));
        }
        await finger.up();
        await t.pump();
        final end = center.dx + (dx > slotWidth / 2 ? slotWidth : 0);
        var remaining = slotWidth / 2 - 2.5;
        for (var elapsed = 0; elapsed < 150; elapsed += ms) {
          await t.pump(Duration(milliseconds: ms));
          final gap = (end - t.getCenter(pill).dx).abs();
          if (elapsed == 0) firstStep.add(remaining - gap);
          expect(gap, lessThanOrEqualTo(remaining + .001));
          remaining = gap;
        }
        expect(remaining, closeTo(0, .001));
        await t.pumpWidget(const SizedBox());
      }
      expect(firstStep.first, lessThan(firstStep.last));
    }
  });

  testWidgets('吸附途中重新按下立即抓住当前位置，反向移动不跳格', (t) async {
    final selected = <int>[];
    await t.pumpWidget(fixture(select: selected.add));
    final center = t.getCenter(pill);
    final first = await t.startGesture(center);
    await first.moveBy(const Offset(42, 0));
    await first.up();
    await t.pump();
    await t.pump(const Duration(milliseconds: 22));
    final caught = t.getCenter(pill);
    expect(caught.dx, inExclusiveRange(center.dx + 42, center.dx + slotWidth));
    final next = await t.startGesture(caught - const Offset(9, 0));
    await t.pump();
    await t.pump(const Duration(milliseconds: 250));
    expect(t.getCenter(pill).dx, closeTo(caught.dx, .001));
    await next.moveBy(const Offset(-2, 0));
    await t.pump();
    expect(t.getCenter(pill).dx, closeTo(caught.dx - 2, .001));
    await next.moveBy(const Offset(-55, 0));
    await next.up();
    await t.pumpAndSettle();
    expect(selected, [2, 1]);
    expect(t.getCenter(pill), center);
  });

  testWidgets('轻微横移后转为竖滑仍可取消，快速抬起以最后坐标为准', (t) async {
    final selected = <int>[];
    await t.pumpWidget(fixture(select: selected.add));
    final center = t.getCenter(pill);
    final g = await t.startGesture(center);
    await g.moveBy(const Offset(2, 0));
    await t.pump();
    await g.moveBy(const Offset(0, -20));
    await g.up();
    await t.pumpAndSettle();
    expect(selected, isEmpty);
    expect(t.getCenter(pill), center);

    final finger = TestPointer(55);
    await t.sendEventToBinding(finger.down(center));
    await t.sendEventToBinding(finger.move(center + const Offset(37, 0)));
    await t.sendEventToBinding(
      finger.up().copyWith(position: center + const Offset(40, 0)),
    );
    await t.pumpAndSettle();
    expect(selected, [2]);
  });

  testWidgets('轻点高度只有一个波峰，松手与再次按下都从当前尺寸继续', (t) async {
    for (final ms in [8, 16]) {
      final frame = Duration(milliseconds: ms);
      await t.pumpWidget(fixture());
      await t.pumpAndSettle();
      final rest = t.getRect(pill);
      double height() => t.getSize(pill).height;
      await t.tapAt(rest.center);
      await t.pump();
      var previous = height(), peak = previous;
      var shrinking = false;
      var previousWidth = rest.width, settling = false;
      for (int elapsed = 0; elapsed < 520; elapsed += ms) {
        await t.pump(frame);
        final h = height();
        final width = t.getSize(pill).width;
        expect(width, inInclusiveRange(rest.width - .001, rest.width * 1.32));
        if (width < previousWidth) settling = true;
        if (settling) {
          expect(width, lessThanOrEqualTo(previousWidth + .001));
          expect(previousWidth - width, lessThan(ms * .22));
        }
        previousWidth = width;
        expect(h, inInclusiveRange(48, 60));
        expect((h - previous).abs(), lessThan(ms * .17));
        if (h < previous) shrinking = true;
        if (shrinking) expect(h, lessThanOrEqualTo(previous));
        if (h > peak) peak = h;
        previous = h;
      }
      expect(peak, inExclusiveRange(54, 59));
      expect(settling, isTrue);
      expect(t.getRect(pill), rest);
      expect(t.binding.hasScheduledFrame, isFalse);

      final down = await t.startGesture(rest.center);
      await t.pump();
      await t.pump(const Duration(milliseconds: 270));
      await down.up();
      await t.pump();
      await t.pump(frame);
      expect(height(), greaterThan(59));
      await t.pump(const Duration(milliseconds: 55));
      final inFlight = height();
      final rim = t.getSize(pill).width;
      expect(inFlight, inExclusiveRange(48, 59));
      final again = await t.startGesture(rest.center);
      await t.pump();
      expect(height(), closeTo(inFlight, .001));
      expect(t.getSize(pill).width, closeTo(rim, .001));
      await t.pump(frame);
      expect((height() - inFlight).abs(), lessThan(1));
      await t.pump(const Duration(milliseconds: 270));
      expect(height(), 60);
      await again.cancel();
      await t.pumpAndSettle();
      expect(t.getRect(pill), rest);
      expect(t.binding.hasScheduledFrame, isFalse);
    }
  });

  testWidgets('按住后镜面浮出底座，保留原中心与触摸位置', (t) async {
    await t.pumpWidget(fixture());
    final before = t.getRect(pill);
    final g = await t.startGesture(before.center);
    await t.pump();
    await t.pump(const Duration(milliseconds: 290));
    final held = t.getRect(pill);
    expect((held.center - before.center).distance, lessThan(.001));
    expect(before.width, closeTo(slotWidth, .001));
    expect(before.height, 48);
    expect(held.height, closeTo(60, .01));
    expect(held.width / before.width, closeTo(1.25, .01));
    expect(t.getSize(find.byType(Dock)), const Size(316, 56));
    expect(
      t.getTopLeft(find.byKey(const ValueKey('dock-tray'))).dx,
      closeTo(t.getTopLeft(find.byType(Dock)).dx - 4, .01),
    );
    expect(
      find.ancestor(of: pill, matching: find.byType(ClipRRect)),
      findsNothing,
    );
    await g.up();
    await t.pumpAndSettle();
    expect(t.getRect(pill), before);
  });

  testWidgets(
    'press opens the surface while keeping one small stable blur behind labels',
    (t) async {
      for (final dark in [false, true]) {
        await t.pumpWidget(fixture(dark: dark));
        await t.pumpAndSettle();
        final layer = find.byType(BackdropFilter);
        final filter = t.widget<BackdropFilter>(layer).filter;
        List<Color> colors() {
          final veil = t.widget<CustomPaint>(
            find.byKey(const ValueKey('dock-veil')),
          );
          return (veil.painter as DockVeil).gradient.colors;
        }

        final rest = colors();
        final g = await t.startGesture(t.getCenter(pill));
        await t.pump();
        await t.pump(const Duration(milliseconds: 300));
        final held = colors();
        for (int i = 0; i < rest.length; i++) {
          expect(rest[i].a, lessThan(.90));
          expect(held[i].a, lessThan(rest[i].a - .08));
        }
        expect(t.widget<BackdropFilter>(layer).filter, same(filter));
        expect(t.getSize(layer).height, 56);
        await g.up();
        await t.pumpAndSettle();
        expect(colors(), rest);
      }
    },
  );

  test('unselected labels keep contrast over black and white content', () {
    for (final dark in [false, true]) {
      final ink = DockSurface.secondaryInk(dark).computeLuminance();
      final veil = DockSurface.labelVeil(dark);
      expect(veil.a, lessThan(1));
      for (final color in [Colors.white, Colors.black]) {
        final bg = Color.alphaBlend(veil, color).computeLuminance();
        final ratio = (ink + .05) / (bg + .05);
        expect(ratio > 1 ? ratio : 1 / ratio, greaterThanOrEqualTo(4.5));
      }
    }
  });

  test('contour follows drag direction without crossing the optical axis', () {
    for (final size in const [Size(49, 60), Size(62, 60), Size(94, 57)]) {
      final rest = liquidContour(size, 0);
      expect(rest.topLeft, rest.topRight);
      for (final v in [.001, .25, .5, .875, 1.0]) {
        final right = liquidContour(size, v);
        final left = liquidContour(size, -v);
        expect(right.topLeft, left.topRight);
        expect(right.topRight, left.topLeft);
        expect(right.topLeft.x, greaterThanOrEqualTo(right.topRight.x));
        expect(right.topLeft.x, lessThanOrEqualTo(size.width / 2));
        expect(right.topRight.x, greaterThan(0));
        expect(right.topLeft.y, rest.topLeft.y);
        expect(
          right.topLeft.x + right.topRight.x,
          closeTo(size.shortestSide, .001),
        );
      }
    }
  });

  testWidgets('reversals return the optical axis to rest without moving text', (
    t,
  ) async {
    await t.pumpWidget(fixture());
    final symbols = t.getCenter(find.text(titles[1]));
    final g = await t.startGesture(symbols);
    await t.pump();
    await t.pump(const Duration(milliseconds: 280));
    Future<double> move(double distance) async {
      for (int i = 0; i < 10; i++) {
        await g.moveBy(Offset(distance, 0));
        await t.pump(const Duration(milliseconds: 10));
        expect(t.getCenter(find.text(titles[1])), symbols);
      }
      return t.widget<GlassSelection>(find.byType(GlassSelection)).bend;
    }

    expect(await move(6), greaterThan(0));
    expect(await move(-6), lessThan(0));
    await g.cancel();
    await t.pumpAndSettle();
    final glass = t.widget<GlassSelection>(find.byType(GlassSelection));
    expect(glass.bend, 0);
    expect(glass.depth, 0);
    expect(t.getCenter(pill).dx, closeTo(symbols.dx, .1));
  });

  testWidgets('从页面滑动切换时抬起透镜，反向切换后回到静息玻璃', (t) async {
    await t.pumpWidget(fixture());
    await t.pumpAndSettle();
    final rest = t.getSize(pill);
    await t.pumpWidget(fixture(selected: 3));
    await t.pump();
    await t.pump(const Duration(milliseconds: 100));
    expect(
      t.widget<DockCapsule>(find.byType(DockCapsule)).depth,
      greaterThan(.35),
    );
    await t.pumpWidget(fixture(selected: 0));
    await t.pumpAndSettle();
    expect(t.getSize(pill), rest);
    expect(
      t.getCenter(pill).dx,
      closeTo(t.getCenter(find.text(titles[0])).dx, .01),
    );
    expect(find.byKey(const ValueKey('rest-lens')), findsOneWidget);
    expect(t.binding.hasScheduledFrame, isFalse);
  });

  testWidgets('削弱动画保留同一块静态玻璃，高对比度使用纯色', (t) async {
    for (final dark in [false, true]) {
      await t.pumpWidget(fixture(dark: dark));
      await t.pumpAndSettle();
      final rest = t.getRect(pill);
      final color =
          (t.widget<DecoratedBox>(pill).decoration as BoxDecoration).color;
      expect(find.byType(ImageFiltered), findsNothing);
      await t.pumpWidget(fixture(dark: dark, reduce: true));
      await t.pumpAndSettle();
      expect(t.getRect(pill), rest);
      expect(
        (t.widget<DecoratedBox>(pill).decoration as BoxDecoration).color,
        color,
      );
      expect(find.byKey(const ValueKey('rest-lens')), findsOneWidget);
      expect(find.byType(BackdropFilter), findsNothing);
      expect(find.byType(ImageFiltered), findsNothing);
      expect(t.binding.hasScheduledFrame, isFalse);
      await t.pumpWidget(fixture(dark: dark, contrast: true, reduce: true));
      expect(find.byType(DockCapsule), findsNothing);
      expect(
        (t.widget<DecoratedBox>(pill).decoration as BoxDecoration).color!.a,
        1,
      );
    }
  });

  testWidgets('静息胶囊透亮、无外阴影，关闭玻璃才恢复纯色', (t) async {
    for (final dark in [false, true]) {
      await t.pumpWidget(fixture(dark: dark));
      await t.pumpAndSettle();
      expect(find.byType(DockSurface), findsOneWidget);
      expect(t.getRect(find.byType(DockSurface)), t.getRect(find.byType(Dock)));
      expect(t.widget<DockSurface>(find.byType(DockSurface)).dark, dark);
      expect(find.byType(BackdropFilter), findsOneWidget);
      expect(find.byKey(const ValueKey('interaction-lens')), findsNothing);
      expect(t.widget<DockSurface>(find.byType(DockSurface)).depth, 0);
      final decoration =
          t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
      expect(decoration.color!.a, closeTo(.10, .01));
      expect(
        t.widget<Text>(find.text(titles[1])).style!.color,
        DockSurface.accentLabel(dark),
      );
      final glyphs = t
          .widgetList<CustomPaint>(find.byType(CustomPaint))
          .map((p) => p.painter)
          .whereType<DockGlyph>();
      expect(
        glyphs.singleWhere((glyph) => glyph.index == 1).color,
        DockSurface.accent(dark),
      );
      expect(glyphs.first.color, DockSurface.secondaryInk(dark));
      expect(find.byKey(const ValueKey('rest-lens')), findsOneWidget);
      expect(decoration.boxShadow, isNull);
      expect(decoration.gradient, isNull);
      expect(decoration.border, isNull);
      final glass = t.widget<GlassSelection>(find.byType(GlassSelection));
      expect(glass.depth, 0);
      expect(t.getCenter(pill).dx, t.getCenter(find.text(titles[1])).dx);
      expect(t.getSize(pill), glass.rect.size);
      await t.pumpWidget(fixture(dark: dark, glass: false));
      await t.pumpAndSettle();
      final plain = t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
      expect(plain.color!.a, 1);
      expect(find.byKey(const ValueKey('rest-lens')), findsNothing);
      expect(t.getSize(pill), glass.rect.size);
    }
  });

  testWidgets(
    'lens covers symbols and the label row until release or cancellation',
    (t) async {
      const key = ValueKey('interaction-lens');
      for (final cancel in [false, true]) {
        await t.pumpWidget(fixture());
        final target = find.text(titles[1]);
        final original = t.getCenter(target);
        final g = await t.startGesture(original);
        await t.pump();
        await t.pump(const Duration(milliseconds: 190));
        final lens = find.byKey(key);
        expect(lens, findsOneWidget);
        expect(find.byType(BackdropFilter), findsOneWidget);
        expect(t.getRect(lens).contains(original), isTrue);
        expect(
          find.descendant(
            of: find.byType(GlassSelection),
            matching: find.byType(Text),
          ),
          findsNWidgets(titles.length),
        );
        final stack = t.widget<Stack>(
          find.ancestor(of: lens, matching: find.byType(Stack)).first,
        );
        final textIndex = stack.children.indexOf(
          t.widget<GlassSelection>(find.byType(GlassSelection)).labels,
        );
        final iconIndex = stack.children.indexWhere((w) => w is DockLens);
        expect(iconIndex, greaterThanOrEqualTo(0));
        expect(textIndex, greaterThan(iconIndex));
        expect(textIndex, stack.children.length - 1);
        await g.moveBy(const Offset(26, 0));
        await t.pump(const Duration(milliseconds: 16));
        expect(t.getCenter(target), original);
        if (cancel) {
          await g.cancel();
        } else {
          await g.up();
        }
        await t.pumpAndSettle();
        expect(lens, findsNothing);
        expect(find.byType(BackdropFilter), findsOneWidget);
        expect(
          (t.widget<DecoratedBox>(pill).decoration as BoxDecoration).boxShadow,
          isNull,
        );
      }
    },
  );

  testWidgets(
    'disabling the effect even during a press avoids any live filter',
    (t) async {
      int? selected;
      await t.pumpWidget(fixture());
      final gesture = await t.startGesture(t.getCenter(find.text(titles[2])));
      await t.pump();
      await t.pump(const Duration(milliseconds: 250));
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).depth, 1);
      for (final config in [
        fixture(contrast: true),
        fixture(reduce: true),
        fixture(glass: false, select: (index) => selected = index),
      ]) {
        await t.pumpWidget(config);
        expect(find.byType(GlassSelection), findsNothing);
        expect(find.byType(BackdropFilter), findsNothing);
        expect(t.widget<DockLens>(find.byType(DockLens)).depth, 0);
      }
      await gesture.up();
      await t.pumpAndSettle();
      expect(selected, 2);
      await t.pumpWidget(fixture());
      expect(find.byType(DockSurface), findsOneWidget);
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).depth, 0);
    },
  );

  testWidgets('弹性只在按下时出现，松手保持连续减速并停在原宽度', (t) async {
    for (final enabled in [true, false]) {
      await t.pumpWidget(BounceMotion(enabled: enabled, child: fixture()));
      final rest = t.getRect(pill);
      final finger = await t.startGesture(rest.center);
      await t.pump();
      await t.pump(const Duration(milliseconds: 80));
      if (enabled) {
        expect(
          t.getSize(pill).width / rest.width,
          inInclusiveRange(1.29, 1.32),
        );
      }
      await t.pumpAndSettle();
      expect(t.getSize(pill).width, closeTo(rest.width * 1.25, .01));
      await finger.up();
      await t.pump();
      var previous = t.getSize(pill).width;
      var previousStep = double.infinity;
      for (var i = 0; i < 65; i++) {
        await t.pump(const Duration(milliseconds: 8));
        final r = t.getRect(pill);
        expect(r.center.dx, closeTo(rest.center.dx, .001));
        expect(r.width, inInclusiveRange(rest.width, previous + .001));
        final delta = previous - r.width;
        if (i >= 7) expect(delta, lessThanOrEqualTo(previousStep + .04));
        if (i == 11) {
          expect(r.width / rest.width, inInclusiveRange(1.08, 1.11));
        }
        if (i == 23) {
          expect(r.width / rest.width, inInclusiveRange(1.015, 1.025));
        }
        previousStep = delta;
        previous = r.width;
      }
      expect(t.getRect(pill), rest);
      expect(t.binding.hasScheduledFrame, isFalse);
    }
  });

  testWidgets(
    'a flick settles monotonically without a second stretch or shadow pulse',
    (t) async {
      var commits = 0;
      await t.pumpWidget(fixture(select: (_) => commits++));
      final rest = t.getRect(pill);
      final start = t.getCenter(find.text(titles[1]));
      final end = t.getCenter(find.text(titles[2]));
      final g = await t.startGesture(start);
      await t.pump();
      await t.pump(const Duration(milliseconds: 200));
      final decoration =
          t.widget<DecoratedBox>(pill).decoration as BoxDecoration;
      expect(decoration.boxShadow!.single.offset, Offset.zero);
      final held = t.getSize(pill);
      for (int i = 1; i <= 10; i++) {
        await g.moveTo(Offset.lerp(start, end, i / 10)!);
        await t.pump(const Duration(milliseconds: 14));
      }
      expect(t.getSize(pill).width, greaterThan(held.width + 6));
      expect(t.getSize(pill).height, lessThan(held.height - 4));
      await g.up();
      await t.pump();
      var width = t.getSize(pill).width;
      var height = t.getSize(pill).height;
      var previousOpacity = 1.0;
      for (int i = 0; i < 34; i++) {
        await t.pump(const Duration(milliseconds: 16));
        final rect = t.getRect(pill);
        expect(rect.width, inInclusiveRange(rest.width, width + .001));
        expect(width - rect.width, lessThan(rest.width * .055));
        if (i == 5)
          expect(rect.width / rest.width, inInclusiveRange(1.10, 1.16));
        if (i == 11)
          expect(rect.width / rest.width, inInclusiveRange(1.015, 1.04));
        width = rect.width;
        expect(rect.center.dx, closeTo(end.dx, .01));
        expect(rect.center.dy, closeTo(rest.center.dy, .01));
        expect(rect.height, inInclusiveRange(48, height + .001));
        height = rect.height;
        final pressure = t.widget<DockCapsule>(find.byType(DockCapsule)).depth;
        final opacity = DockCapsule.shadowOpacity(pressure);
        expect(opacity, inInclusiveRange(0, previousOpacity));
        expect(previousOpacity - opacity, lessThan(.19));
        previousOpacity = opacity;
        if (i == 5) expect(pressure, inExclusiveRange(.35, .5));
      }
      expect(width, rest.width);
      expect(height, rest.height);
      expect(previousOpacity, 0);
      await t.pumpAndSettle();
      expect(t.getSize(pill).width, closeTo(rest.width, .001));
      expect(t.getSize(pill).height, rest.height);
      expect(commits, 1);
    },
  );
  testWidgets(
    'another gesture and disabling animations stop a rebound cleanly',
    (t) async {
      await t.pumpWidget(fixture());
      final start = t.getCenter(pill);
      final size = t.getSize(pill);
      final g = await t.startGesture(start);
      await t.pump();
      await g.moveBy(const Offset(56, 0));
      await t.pump(const Duration(milliseconds: 33));
      await g.up();
      await t.pump();
      await t.pump(const Duration(milliseconds: 65));
      final next = await t.startGesture(start);
      await t.pumpWidget(fixture(reduce: true));
      await next.cancel();
      await t.pumpAndSettle();
      expect(t.getRect(pill).center, start);
      expect(t.getSize(pill), size);
      expect(find.byType(BackdropFilter), findsNothing);
    },
  );
  testWidgets('快速滑动允许浮出底座，窄屏两端仍保留安全边距', (t) async {
    for (final width in [244.0, 316.0, 420.0]) {
      await t.pumpWidget(fixture(width: width));
      final dock = t.getRect(find.byType(Dock));
      final g = await t.startGesture(t.getCenter(find.text(titles[1])));
      await t.pump();
      await t.pump(const Duration(milliseconds: 230));
      for (final x in [
        -40.0,
        .29 * width,
        .56 * width,
        width + 30,
        .7 * width,
        .2 * width,
      ]) {
        await g.moveTo(Offset(dock.left + x, dock.center.dy));
        await t.pump(const Duration(milliseconds: 9));
        final r = t.getRect(pill);
        expect(
          dock.inflate(10.01).contains(r.topLeft) &&
              dock.inflate(10.01).contains(r.bottomRight),
          isTrue,
        );
        expect(r.center.dy, dock.center.dy);
      }
      await g.cancel();
      await t.pumpAndSettle();
      expect(
        t.getCenter(pill).dx,
        closeTo(t.getCenter(find.text(titles[1])).dx, .01),
      );
      expect(t.widget<GlassSelection>(find.byType(GlassSelection)).bend, 0);
    }
  });

  test('dock optical dispersion and blur constants stay restrained', () {
    expect(dockBlurSigma, 8.0);
    expect(dockDispersion, inInclusiveRange(0.05, 0.25));
    expect(dockLensBlur, inInclusiveRange(0.02, 0.10));
  });

  testWidgets('底栏缩到零宽时取消本次选择，恢复后可点击', (t) async {
    final selected = <int>[];
    await t.pumpWidget(fixture(select: selected.add));
    final finger = await t.startGesture(t.getCenter(find.text(titles[2])));
    await t.pump();
    await t.pump(const Duration(milliseconds: 40));
    await t.pumpWidget(fixture(width: 0, select: selected.add));
    await finger.up();
    await t.pumpAndSettle();
    expect(selected, isEmpty);
    await t.pumpWidget(fixture(select: selected.add));
    expect(
      t.getCenter(pill).dx,
      closeTo(t.getCenter(find.text(titles[1])).dx, .1),
    );
    await t.tap(find.text(titles[3]));
    await t.pumpAndSettle();
    expect(selected, [3]);
  });

  testWidgets('关闭玻璃后立即重开不会复活上次按压', (t) async {
    await t.pumpWidget(fixture());
    await t.tapAt(t.getCenter(pill));
    await t.pump();
    await t.pump(const Duration(milliseconds: 50));
    await t.pumpWidget(fixture(glass: false));
    await t.pumpWidget(fixture());
    expect(find.byKey(const ValueKey('interaction-lens')), findsNothing);
    await t.pumpAndSettle();
    expect(t.widget<GlassSelection>(find.byType(GlassSelection)).depth, 0);
  });

  testWidgets('dock keeps frosted blur and label contrast in both themes', (
    t,
  ) async {
    for (final dark in [false, true]) {
      await t.pumpWidget(fixture(dark: dark));
      await t.pumpAndSettle();
      final filter = t.widget<BackdropFilter>(find.byType(BackdropFilter));
      expect(filter.filter, isNotNull);
      final ink = DockSurface.secondaryInk(dark).computeLuminance();
      final veil = DockSurface.labelVeil(dark);
      for (final bg in [Colors.white, Colors.black]) {
        final composite = Color.alphaBlend(veil, bg).computeLuminance();
        final ratio = (ink + .05) / (composite + .05);
        expect(ratio > 1 ? ratio : 1 / ratio, greaterThanOrEqualTo(4.5));
      }
    }
  });
}
