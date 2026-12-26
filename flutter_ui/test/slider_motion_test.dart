import 'package:alh_mobile/widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  Widget fixture(Widget child, {bool elastic = true, bool reduced = false}) =>
      MaterialApp(
        home: MediaQuery(
          data: MediaQueryData(disableAnimations: reduced),
          child: BounceMotion(
            enabled: elastic,
            child: Material(
              child: Center(child: SizedBox(width: 370, child: child)),
            ),
          ),
        ),
      );

  Widget adjustment(ValueChanged<double> save) => Adjustment(
    label: '转场阈值',
    v: 40,
    min: 0,
    max: 100,
    steps: 100,
    places: 0,
    onChanged: save,
  );

  final slider = find.byType(Slider);
  RoundSliderThumbShape thumb(WidgetTester t) =>
      SliderTheme.of(t.element(slider)).thumbShape! as RoundSliderThumbShape;

  testWidgets('非有限滑块值回到下限，无效范围停用且不写回', (t) async {
    final changes = <double>[];
    Widget control(double max, int steps) => fixture(
      Adjustment(
        label: '阈值',
        v: double.nan,
        min: 2,
        max: max,
        steps: steps,
        places: 1,
        onChanged: changes.add,
      ),
    );
    await t.pumpWidget(control(10, 8));
    expect(t.widget<Slider>(slider).value, 2);
    expect(find.text('2.0'), findsOneWidget);
    for (final config in [
      control(2, 8),
      control(1, 8),
      control(10, 0),
      control(double.infinity, 8),
    ]) {
      await t.pumpWidget(config);
      expect(t.widget<Slider>(slider).onChanged, isNull);
      expect(t.widget<Slider>(slider).value, 2);
    }
    expect(changes, isEmpty);
    await t.pumpWidget(control(10, 8));
    await t.tap(slider);
    await t.pumpAndSettle();
    expect(changes, [6]);
  });

  testWidgets('刷新选项期间隐藏越界指示器并拒绝旧弹窗下标', (t) async {
    final changes = <int>[];
    Widget choice(List<String> items, int index, {bool sheet = false}) =>
        fixture(
          Choice(
            label: '参数',
            items: items,
            index: index,
            sheet: sheet,
            onChanged: changes.add,
          ),
        );
    await t.pumpWidget(choice(const ['甲', '乙'], 2));
    final clip = t.widget<ClipRRect>(find.byKey(const ValueKey('segment-ink')));
    expect(clip.clipper!.getClip(const Size(300, 40)), RRect.zero);
    await t.pumpWidget(choice(const ['甲', '乙'], 2, sheet: true));
    await t.tap(find.text('参数'));
    await t.pumpAndSettle();
    await t.pumpWidget(choice(const ['甲'], 0, sheet: true));
    await t.tap(find.text('乙'));
    await t.pumpAndSettle();
    expect(changes, isEmpty);
    expect(find.byType(BottomSheet), findsNothing);
  });

  testWidgets('spring only changes the painted thumb and never the value', (
    t,
  ) async {
    final saved = <double>[];
    await t.pumpWidget(fixture(adjustment(saved.add)));
    final bounds = t.getRect(slider);
    final g = await t.startGesture(bounds.center);
    await g.moveBy(const Offset(38, 0));
    await t.pump();
    await t.pump(const Duration(milliseconds: 105));
    expect(thumb(t).enabledThumbRadius, greaterThan(11));
    expect(thumb(t).getPreferredSize(true, false), const Size.square(16));
    expect(t.getRect(slider), bounds);
    expect(saved.last, greaterThan(40));
    await g.up();
    await t.pump();
    final result = List<double>.of(saved);
    await t.pump(const Duration(milliseconds: 138));
    expect(thumb(t).enabledThumbRadius, lessThan(8));
    await t.pumpAndSettle();
    expect(thumb(t).enabledThumbRadius, 8);
    expect(saved, result);
    expect(t.widget<Slider>(slider).value, result.last);
  });

  testWidgets(
    'short taps, interrupted gestures and motion limits do not leave a stretched thumb',
    (t) async {
      final values = <double>[];
      final control = adjustment(values.add);
      await t.pumpWidget(fixture(control));
      await t.tap(slider);
      await t.pump();
      await t.pump(const Duration(milliseconds: 48));
      expect(thumb(t).enabledThumbRadius, greaterThan(8));
      final g = await t.startGesture(t.getCenter(slider));
      await t.pump();
      await t.pump(const Duration(milliseconds: 90));
      await t.pumpWidget(fixture(control, elastic: false));
      expect(thumb(t).enabledThumbRadius, 8);
      await g.cancel();
      for (final reduced in [false, true]) {
        await t.pumpWidget(
          fixture(control, elastic: reduced, reduced: reduced),
        );
        values.clear();
        final pointer = await t.startGesture(t.getCenter(slider));
        await pointer.moveBy(const Offset(-60, 0));
        await t.pump();
        await t.pump(const Duration(milliseconds: 95));
        expect(thumb(t).enabledThumbRadius, 8);
        await pointer.up();
        await t.pumpAndSettle();
        expect(thumb(t).enabledThumbRadius, 8);
        expect(values.last, lessThan(40));
      }
    },
  );

  testWidgets(
    'inline panels settle from their top edge, retarget and obey both motion limits',
    (t) async {
      const key = ValueKey('inline');
      Widget opening(bool show, {bool bounce = true, bool reduced = false}) =>
          fixture(
            Column(
              children: [
                const SizedBox(height: 50),
                Reveal(
                  key: key,
                  show: show,
                  child: const SizedBox(height: 240, width: 320),
                ),
              ],
            ),
            elastic: bounce,
            reduced: reduced,
          );
      double height() => t.getSize(find.byKey(key)).height;
      await t.pumpWidget(opening(false));
      expect(height(), 0);
      await t.pumpWidget(opening(true));
      await t.pump(const Duration(milliseconds: 245));
      expect(height(), inInclusiveRange(241.0, 244.0));
      expect(t.getTopLeft(find.byKey(key)).dy, 50);
      final before = height();
      await t.pumpWidget(opening(false));
      expect(height(), closeTo(before, .01));
      await t.pump(const Duration(milliseconds: 96));
      final midway = height();
      expect(midway, inExclusiveRange(0.0, 240.0));
      await t.pumpWidget(opening(true));
      expect(height(), closeTo(midway, .01));
      await t.pumpAndSettle();
      expect(height(), 240);
      await t.pumpWidget(opening(false, bounce: false));
      await t.pumpAndSettle();
      await t.pumpWidget(opening(true, bounce: false));
      await t.pump(const Duration(milliseconds: 245));
      expect(height(), inExclusiveRange(0.0, 240.0));
      await t.pumpWidget(opening(false, reduced: true));
      expect(height(), 0);
      await t.pumpWidget(opening(true, reduced: true));
      expect(height(), 240);
    },
  );

  testWidgets(
    'enhancement reveals the first item directly below the fixed button',
    (t) async {
      await t.pumpWidget(
        fixture(
          const Column(
            children: [
              ExpandableSettings(
                key: PageStorageKey('photo-enhance'),
                title: '画面增强',
                children: [
                  SizedBox(height: 48, child: Text('降噪')),
                  SizedBox(height: 310),
                ],
              ),
            ],
          ),
        ),
      );
      final button = find.text('画面增强');
      final before = t.getCenter(button);
      await t.tap(button);
      await t.pump();
      await t.pump(const Duration(milliseconds: 95));
      final first = t.getTopLeft(find.text('降噪'));
      expect(first.dy, greaterThan(t.getBottomLeft(button).dy));
      expect(t.getCenter(button), before);
      await t.pumpAndSettle();
      expect((first.dy - t.getTopLeft(find.text('降噪')).dy).abs(), lessThan(8));
      await t.tap(button);
      await t.pumpAndSettle();
      expect(find.text('降噪'), findsNothing);
    },
  );

  final ink = find.byKey(const ValueKey('segment-ink'));
  Rect indicator(WidgetTester t) {
    final rect = t.getRect(ink);
    return t
        .widget<ClipRRect>(ink)
        .clipper!
        .getClip(rect.size)
        .outerRect
        .shift(rect.topLeft);
  }

  testWidgets('segment feedback stays on the shape and is optional', (t) async {
    Widget options(int index, bool bounce) => fixture(
      Choice(
        label: '质量',
        items: const ['低', '中', '高', '极高'],
        index: index,
        onChanged: (_) {},
      ),
      elastic: bounce,
    );
    for (final bounce in [true, false]) {
      await t.pumpWidget(options(0, bounce));
      await t.pumpAndSettle();
      final width = indicator(t).width;
      final target = t.getCenter(find.text('极高'));
      await t.pumpWidget(options(3, bounce));
      await t.pump(const Duration(milliseconds: 60));
      expect(
        indicator(t).width,
        bounce ? greaterThan(width * 1.10) : closeTo(width, .01),
      );
      expect(t.getCenter(find.text('极高')), target);
      await t.pump(const Duration(milliseconds: 155));
      expect(
        indicator(t).width,
        bounce ? lessThan(width * .98) : closeTo(width, .01),
      );
      await t.pumpAndSettle();
      expect(indicator(t).width, closeTo(width, .01));
      expect((indicator(t).center.dx - target.dx).abs(), lessThan(1));
    }
  });

  for (final labels in [
    const ['保守', '均衡', '全速'],
    const ['自动', 'GPU', 'CPU'],
  ]) {
    testWidgets(
      'rapid reversal stays continuous and keeps hit targets for ${labels.first}',
      (t) async {
        int index = 1;
        final taps = <int>[];
        Widget build(bool reduced) => fixture(
          StatefulBuilder(
            builder: (_, set) => Choice(
              label: '测试',
              items: labels,
              index: index,
              onChanged: (v) => set(() {
                index = v;
                taps.add(v);
              }),
            ),
          ),
          reduced: reduced,
        );
        await t.pumpWidget(build(false));
        final initial = indicator(t);
        final pressed = await t.startGesture(t.getCenter(find.text(labels[1])));
        await t.pump(const Duration(milliseconds: 126));
        await t.pump(const Duration(milliseconds: 86));
        expect(indicator(t).width, lessThan(initial.width));
        await pressed.cancel();
        await t.pumpAndSettle();
        expect(taps, isEmpty);
        await t.tap(find.text(labels[2]));
        await t.pump();
        await t.pump(const Duration(milliseconds: 68));
        final mid = indicator(t);
        expect(mid.center.dx, greaterThan(initial.center.dx));
        expect(mid.width, greaterThan(initial.width));
        await t.tap(find.text(labels[0]));
        await t.pump();
        expect(indicator(t).center.dx, closeTo(mid.center.dx, .02));
        expect(indicator(t).width, closeTo(mid.width, .02));
        final bar = t.getRect(ink);
        for (int i = 0; i < 35; i++) {
          await t.pump(const Duration(milliseconds: 16));
          expect(indicator(t).left, greaterThanOrEqualTo(bar.left + 1.99));
          expect(indicator(t).right, lessThanOrEqualTo(bar.right - 1.99));
        }
        expect(taps, [2, 0]);
        expect(
          indicator(t).center.dx,
          closeTo(t.getCenter(find.text(labels.first)).dx, .1),
        );
        await t.tap(find.text(labels[1]));
        await t.pump();
        await t.pump(const Duration(milliseconds: 56));
        await t.pumpWidget(build(true));
        expect(indicator(t), initial);
        await t.tap(find.text(labels[2]));
        await t.pump();
        expect(
          indicator(t).center.dx,
          closeTo(t.getCenter(find.text(labels.last)).dx, .1),
        );
        expect(indicator(t).width, closeTo(initial.width, .01));
        expect(taps, [2, 0, 1, 2]);
      },
    );
  }
}
