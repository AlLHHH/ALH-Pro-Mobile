import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'package:flutter/physics.dart'
    show SpringDescription, SpringSimulation, Tolerance;
import 'engine.dart';
import 'dock_metrics.dart';
import 'segment_bar.dart';
import 'panel_sheet.dart';

const settleCurve = Cubic(.22, .74, .2, 1);

// One small overshoot, followed by a flat landing. Keep the maximum movement
// proportional to the exposed height (about 6 dp for a full enhancement panel).
const expandCurve = ThreePointCubic(
  Offset(.145, .21),
  Offset(.22, 1.016),
  Offset(.64, 1.016),
  Offset(.77, 1.016),
  Offset(.8, 1),
);

Duration motion(BuildContext context, int ms) =>
    MediaQuery.disableAnimationsOf(context)
    ? Duration.zero
    : Duration(milliseconds: ms);

AnimationStyle? motionStyle(BuildContext context) =>
    MediaQuery.disableAnimationsOf(context) ? AnimationStyle.noAnimation : null;

/// Keep the header clear of scrolling controls. The first card stays at the
/// original offset, with eight pixels of real separation below the brand.
class PageList extends StatefulWidget {
  const PageList({
    super.key,
    required this.page,
    required this.belowNotice,
    required this.children,
  });

  final int page;
  final bool belowNotice;
  final List<Widget> children;

  @override
  State<PageList> createState() => _PageListState();
}

class _PageListState extends State<PageList>
    with SingleTickerProviderStateMixin {
  final scroll = ScrollController();
  late final activity = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 145),
    reverseDuration: const Duration(milliseconds: 235),
  );
  bool still = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    still = MediaQuery.disableAnimationsOf(context);
    if (still) activity.value = 0;
  }

  bool onScroll(ScrollNotification notice) {
    if (!still && notice.depth == 0 && notice.metrics.axis == Axis.vertical) {
      if (notice is ScrollStartNotification) activity.forward();
      if (notice is ScrollEndNotification) activity.reverse();
    }
    return false;
  }

  @override
  void dispose() {
    activity.dispose();
    scroll.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Stack(
    fit: StackFit.expand,
    children: [
      NotificationListener<ScrollNotification>(
        onNotification: onScroll,
        child: ListView(
          key: PageStorageKey('page-${widget.page}'),
          primary: false,
          controller: scroll,
          padding: EdgeInsets.fromLTRB(
            16,
            widget.belowNotice ? 0 : 7,
            16,
            DockMetrics.height + DockMetrics.bottom + 26,
          ),
          children: widget.children,
        ),
      ),
      Positioned(
        left: 0,
        right: 0,
        top: 0,
        height: 26,
        child: IgnorePointer(
          child: RepaintBoundary(
            child: CustomPaint(
              key: const ValueKey('header-fade'),
              painter: _HeaderFade(
                scroll,
                activity,
                Theme.of(context).scaffoldBackgroundColor,
              ),
            ),
          ),
        ),
      ),
    ],
  );
}

// Read the restored position at paint time. Only this strip repaints and the
// gradient travels in with the scroll, leaving the first card clear at rest.
class _HeaderFade extends CustomPainter {
  _HeaderFade(this.scroll, this.activity, this.color)
    : super(repaint: Listenable.merge([scroll, activity]));

  final ScrollController scroll;
  final Animation<double> activity;
  final Color color;
  late final gradient = LinearGradient(
    begin: Alignment.topCenter,
    end: Alignment.bottomCenter,
    colors: [
      for (final a in const [
        1.0,
        .993,
        .947,
        .844,
        .684,
        .5,
        .316,
        .156,
        .053,
        .007,
        0.0,
      ])
        color.withValues(alpha: a),
    ],
  );

  @override
  void paint(Canvas canvas, Size size) {
    if (scroll.positions.length != 1 || !scroll.position.hasContentDimensions) {
      return;
    }
    // Once scrolling settles, clear the label area. The extra pixel above
    // the viewport covers fractional safe-area offsets on high-density panels.
    final height =
        4 + (size.height - 4) * Curves.easeInOut.transform(activity.value);
    final reach = scroll.position.extentBefore.clamp(0.0, height);
    if (reach <= 0) return;
    final band = Rect.fromLTWH(0, reach - height, size.width, height);
    canvas.drawRect(
      Rect.fromLTRB(0, -1, size.width, reach),
      Paint()
        ..isAntiAlias = false
        ..shader = gradient.createShader(band),
    );
  }

  @override
  bool shouldRepaint(_HeaderFade old) =>
      color != old.color || scroll != old.scroll || activity != old.activity;
}

class Brand extends StatelessWidget {
  const Brand({super.key});
  @override
  Widget build(BuildContext context) => Row(
    children: [
      CustomPaint(
        size: Size.square(
          (17 * MediaQuery.devicePixelRatioOf(context)).round() *
              2 /
              MediaQuery.devicePixelRatioOf(context),
        ),
        painter: const BrandMark(),
      ),
      const SizedBox(width: 11),
      const Text(
        'ALH Pro',
        style: TextStyle(
          fontSize: 23,
          letterSpacing: -.9,
          fontWeight: FontWeight.w800,
        ),
      ),
    ],
  );
}

// The same paths and small optical baseline adjustment as Android's startup mark.
class BrandMark extends CustomPainter {
  const BrandMark();
  @override
  void paint(Canvas canvas, Size size) {
    canvas.scale(size.width / 128, size.height / 128);
    canvas.drawRRect(
      RRect.fromRectAndRadius(
        const Rect.fromLTWH(0, 0, 128, 128),
        const Radius.circular(30),
      ),
      Paint()..color = Colors.black,
    );
    canvas.drawPath(
      letters().shift(const Offset(0, 2)),
      Paint()..color = Colors.white,
    );
  }

  static Path letters() => Path()
    ..fillType = PathFillType.evenOdd
    ..moveTo(24, 87)
    ..lineTo(40.5, 41)
    ..lineTo(50.5, 41)
    ..lineTo(67, 87)
    ..lineTo(56.5, 87)
    ..lineTo(53.5, 78)
    ..lineTo(37.5, 78)
    ..lineTo(34.5, 87)
    ..close()
    ..moveTo(40.4, 69.5)
    ..lineTo(50.6, 69.5)
    ..lineTo(45.5, 54)
    ..close()
    ..moveTo(72, 87)
    ..lineTo(72, 41)
    ..lineTo(88, 41)
    ..cubicTo(98, 41, 104, 47, 104, 56)
    ..cubicTo(104, 65, 98, 71, 88, 71)
    ..lineTo(82, 71)
    ..lineTo(82, 87)
    ..close()
    ..moveTo(82, 62)
    ..lineTo(88, 62)
    ..cubicTo(92, 62, 94, 60, 94, 56)
    ..cubicTo(94, 52, 92, 50, 88, 50)
    ..lineTo(82, 50)
    ..close();

  @override
  bool shouldRepaint(BrandMark oldDelegate) => false;
}

class Heading extends StatelessWidget {
  const Heading(this.label, {super.key});
  final String label;
  @override
  Widget build(BuildContext context) => Text(
    label,
    style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w700),
  );
}

class Hint extends StatelessWidget {
  const Hint(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Text(
    text,
    style: TextStyle(
      color: Theme.of(context).colorScheme.onSurfaceVariant,
      fontSize: 13,
      height: 1.45,
    ),
  );
}

class Panel extends StatelessWidget {
  const Panel({
    super.key,
    this.title,
    this.trailing,
    this.animate = true,
    required this.children,
  });
  final String? title;
  final Widget? trailing;
  final bool animate;
  final List<Widget> children;
  @override
  Widget build(BuildContext context) {
    final content = Padding(
      padding: EdgeInsets.symmetric(
        horizontal: 16,
        vertical: title == null ? 7 : 14,
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (title != null)
            Row(
              children: [
                Expanded(child: Heading(title!)),
                if (trailing != null) trailing!,
              ],
            ),
          if (title != null && children.isNotEmpty) const SizedBox(height: 6),
          ...children,
        ],
      ),
    );
    return Padding(
      padding: const EdgeInsets.only(bottom: 12),
      child: Material(
        color: Theme.of(context).colorScheme.surface,
        borderRadius: BorderRadius.circular(20),
        clipBehavior: Clip.antiAlias,
        child: !animate || MediaQuery.disableAnimationsOf(context)
            ? content
            : AnimatedSize(
                duration: motion(context, 340),
                reverseDuration: motion(context, 275),
                curve: BounceMotion.of(context) ? expandCurve : settleCurve,
                alignment: Alignment.topCenter,
                child: content,
              ),
      ),
    );
  }
}

Widget _choiceLabel(BuildContext context, String label, VoidCallback? onHelp) {
  final s = Theme.of(context).colorScheme;
  final help = HelpHints.visibleOf(context) ? onHelp : null;
  final labelText = Text(label, style: const TextStyle(fontSize: 15));
  final text = help == null
      ? labelText
      : Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Flexible(child: labelText),
            IconButton(
              tooltip: '${label}说明',
              onPressed: help,
              constraints: const BoxConstraints(minWidth: 42, minHeight: 42),
              padding: EdgeInsets.zero,
              icon: Icon(
                Icons.help_outline_rounded,
                size: 19,
                color: s.onSurfaceVariant,
              ),
            ),
          ],
        );
  return text;
}

class _TagBadge extends StatelessWidget {
  const _TagBadge(this.text);
  final String text;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return DecoratedBox(
      decoration: BoxDecoration(
        color: colors.surfaceContainerHighest,
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: colors.outlineVariant.withValues(alpha: .7)),
      ),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
        child: Text(
          text,
          style: TextStyle(
            fontSize: 11,
            fontWeight: FontWeight.w600,
            color: colors.onSurfaceVariant,
          ),
        ),
      ),
    );
  }
}

class Line extends StatelessWidget {
  const Line(this.label, {super.key, this.value, this.badge, this.tap, this.onHelp});
  final VoidCallback? onHelp;
  final String label;
  final String? value;
  final String? badge;
  final VoidCallback? tap;
  @override
  Widget build(BuildContext context) => InkWell(
    onTap: tap,
    borderRadius: BorderRadius.circular(15),
    child: ConstrainedBox(
      constraints: const BoxConstraints(minHeight: 50),
      child: Row(
        children: [
          Expanded(child: _choiceLabel(context, label, onHelp)),
          if (value != null)
            Flexible(
              child: Align(
                alignment: Alignment.centerRight,
                child: badge == null
                    ? Hint(value!)
                    : Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Flexible(child: Hint(value!)),
                          const SizedBox(width: 6),
                          _TagBadge(badge!),
                        ],
                      ),
              ),
            ),
          if (tap != null)
            Icon(
              Icons.chevron_right_rounded,
              size: 21,
              color: Theme.of(context).colorScheme.onSurfaceVariant,
            ),
        ],
      ),
    ),
  );
}

class Toggle extends StatelessWidget {
  const Toggle(
    this.text, {
    super.key,
    required this.value,
    required this.change,
  });
  final String text;
  final bool value;
  final ValueChanged<bool>? change;
  @override
  Widget build(BuildContext context) => MergeSemantics(
    child: InkWell(
      onTap: change == null ? null : () => change!(!value),
      borderRadius: BorderRadius.circular(15),
      child: Row(
        children: [
          Expanded(
            child: Text(
              text,
              style: TextStyle(
                fontSize: 15,
                color: change == null ? Theme.of(context).disabledColor : null,
              ),
            ),
          ),
          Switch(value: value, onChanged: change),
        ],
      ),
    ),
  );
}

class HelpHints extends InheritedWidget {
  const HelpHints({super.key, required this.visible, required super.child});
  final bool visible;

  static bool visibleOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<HelpHints>()?.visible ?? true;

  @override
  bool updateShouldNotify(HelpHints oldWidget) => visible != oldWidget.visible;
}

/// Shared by inline expansions, segment indicators and slider thumbs.
/// Only the stored preference is persisted, never the temporary job override.
class BounceMotion extends InheritedWidget {
  const BounceMotion({super.key, required this.enabled, required super.child});
  final bool enabled;

  static bool of(BuildContext context) =>
      !MediaQuery.disableAnimationsOf(context) &&
      (context.dependOnInheritedWidgetOfExactType<BounceMotion>()?.enabled ??
          true);

  @override
  bool updateShouldNotify(BounceMotion oldWidget) =>
      enabled != oldWidget.enabled;
}

Future<T?> showPanelSheet<T>({
  required BuildContext context,
  required WidgetBuilder builder,
}) {
  final nav = Navigator.of(context);
  return nav.push<T>(
    PanelSheetRoute<T>(
      builder: builder,
      themes: InheritedTheme.capture(from: context, to: nav.context),
      barrierLabel: MaterialLocalizations.of(context).modalBarrierDismissLabel,
      still: MediaQuery.disableAnimationsOf(context),
      spring: BounceMotion.of(context),
    ),
  );
}

class Choice extends StatelessWidget {
  const Choice({
    super.key,
    required this.label,
    required this.items,
    required this.index,
    required this.onChanged,
    this.sheet = false,
    this.details,
    this.badges,
    this.disabled = const {},
    this.onHelp,
  }) : assert(details == null || details.length == items.length),
       assert(badges == null || badges.length == items.length);
  final String label;
  final List<String> items;
  final List<String>? details;
  final List<String?>? badges;
  final Set<int> disabled;
  final int index;
  final bool sheet;
  final VoidCallback? onHelp;
  final ValueChanged<int> onChanged;
  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    if (items.isEmpty) return Line(label, onHelp: onHelp);
    final hasSelection = index >= 0 && index < items.length;
    if (sheet)
      return Line(
        label,
        value: hasSelection ? items[index] : null,
        badge: hasSelection ? (badges?[index]) : null,
        onHelp: onHelp,
        tap: () async {
          final picked = await showPanelSheet<int>(
            context: context,
            builder: (c) => SafeArea(
              top: false,
              child: ListView(
                shrinkWrap: true,
                padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
                children: [
                  Padding(
                    padding: const EdgeInsets.all(12),
                    child: Heading(label),
                  ),
                  for (int i = 0; i < items.length; i++)
                    ListTile(
                      shape: RoundedRectangleBorder(
                        borderRadius: BorderRadius.circular(16),
                      ),
                      selected: i == index,
                      selectedTileColor: s.surfaceContainerHighest,
                      selectedColor: s.onSurface,
                      title: details == null && badges == null
                          ? Text(items[i])
                          : Wrap(
                              spacing: 10,
                              runSpacing: 2,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                SizedBox(
                                  width:
                                      MediaQuery.textScalerOf(c).scale(16) *
                                      4.25,
                                  child: Text(
                                    items[i],
                                    style: const TextStyle(fontSize: 16),
                                  ),
                                ),
                                if (details != null)
                                  Text(
                                    details![i],
                                    style: TextStyle(
                                      fontSize: 12,
                                      color: s.onSurfaceVariant,
                                    ),
                                  ),
                                if (badges?[i] case final String tag)
                                  _TagBadge(tag),
                              ],
                            ),
                      trailing: i == index
                          ? const Icon(Icons.check_rounded)
                          : null,
                      enabled: !disabled.contains(i),
                      onTap: disabled.contains(i)
                          ? null
                          : () => Navigator.pop(c, i),
                    ),
                ],
              ),
            ),
          );
          if (!context.mounted || picked == null) return;
          // 弹窗打开期间选项可能被刷新，不能把旧下标提交到新的选项表。
          final current = context.widget as Choice;
          if (picked >= 0 &&
              picked < items.length &&
              picked < current.items.length &&
              current.items[picked] == items[picked] &&
              !current.disabled.contains(picked) &&
              picked != current.index) {
            current.onChanged(picked);
          }
        },
      );
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 8),
      child: LayoutBuilder(
        builder: (ctx, box) {
          final stack =
              items.length > 3 ||
              box.maxWidth < 305 ||
              items.any((s) => s.length >= 4) ||
              MediaQuery.textScalerOf(ctx).scale(14) > 16;
          final bar = SegmentBar(
            items: items,
            index: index,
            disabled: disabled,
            onChanged: onChanged,
            bounce: BounceMotion.of(ctx),
          );
          final text = _choiceLabel(context, label, onHelp);
          return stack
              ? Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [text, const SizedBox(height: 9), bar],
                )
              : Row(
                  children: [
                    SizedBox(width: 114, child: text),
                    Expanded(child: bar),
                  ],
                );
        },
      ),
    );
  }
}

// Match the photo import mark: the add sign sits independently in the
// open corner, with a clear playback symbol in the rounded video frame.
class _AddVideoMark extends CustomPainter {
  const _AddVideoMark(this.color);
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final line = Paint()
      ..color = color
      ..strokeWidth = 2.15
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round
      ..style = PaintingStyle.stroke;
    canvas.save();
    canvas.scale(size.width / 30, size.height / 30);
    canvas.drawPath(
      Path()
        ..moveTo(16.1, 5.6)
        ..lineTo(6.4, 5.6)
        ..quadraticBezierTo(2, 5.6, 2, 10)
        ..lineTo(2, 22.1)
        ..quadraticBezierTo(2, 26.5, 6.4, 26.5)
        ..lineTo(21.6, 26.5)
        ..quadraticBezierTo(26, 26.5, 26, 22.1)
        ..lineTo(26, 14.4)
        ..moveTo(20.6, 7.2)
        ..lineTo(28, 7.2)
        ..moveTo(24.3, 3.5)
        ..lineTo(24.3, 10.9),
      line,
    );
    canvas.drawPath(
      Path()
        ..moveTo(11, 12.6)
        ..quadraticBezierTo(11, 11.35, 12.1, 12)
        ..lineTo(18.1, 15.45)
        ..quadraticBezierTo(19.2, 16.1, 18.1, 16.75)
        ..lineTo(12.1, 20.2)
        ..quadraticBezierTo(11, 20.85, 11, 19.6)
        ..close(),
      Paint()..color = color,
    );
    canvas.restore();
  }

  @override
  bool shouldRepaint(_AddVideoMark old) => old.color != color;
}

class ImportPanel extends StatelessWidget {
  const ImportPanel({
    super.key,
    required this.image,
    required this.files,
    required this.locked,
    required this.add,
    required this.engine,
    required this.remove,
    required this.clear,
  });
  final bool image, locked;
  final Engine engine;
  final List<MapData> files;
  final VoidCallback add, clear;
  final ValueChanged<int> remove;
  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    final kind = image ? '图片' : '视频';
    if (files.isEmpty)
      return Padding(
        padding: const EdgeInsets.only(bottom: 12),
        child: Material(
          color: s.surface,
          borderRadius: BorderRadius.circular(20),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            borderRadius: BorderRadius.circular(20),
            onTap: locked ? null : add,
            child: Padding(
              padding: const EdgeInsets.fromLTRB(16, 22, 16, 22),
              child: Column(
                children: [
                  DecoratedBox(
                    decoration: BoxDecoration(
                      shape: BoxShape.circle,
                      color: s.surfaceContainerHighest,
                    ),
                    child: Padding(
                      padding: const EdgeInsets.all(14),
                      child: image
                          ? const Icon(
                              Icons.add_photo_alternate_outlined,
                              size: 29,
                            )
                          : CustomPaint(
                              key: const ValueKey('add-video-mark'),
                              size: const Size.square(29),
                              painter: _AddVideoMark(s.onSurface),
                            ),
                    ),
                  ),
                  const SizedBox(height: 12),
                  Heading('选择$kind'),
                  const SizedBox(height: 5),
                  Hint(image ? '支持批量选择图片' : '支持批量选择视频'),
                ],
              ),
            ),
          ),
        ),
      );
    return Panel(
      title: image ? '已选 ${files.length} 张图片' : '已选 ${files.length} 个视频',
      trailing: Row(
        children: [
          IconButton(
            tooltip: '继续添加',
            onPressed: locked ? null : add,
            icon: const Icon(Icons.add_rounded),
          ),
          TextButton(onPressed: locked ? null : clear, child: const Text('清空')),
        ],
      ),
      children: [
        ConstrainedBox(
          constraints: const BoxConstraints(maxHeight: 215),
          child: ListView.builder(
            key: PageStorageKey('imports-$kind'),
            itemExtent: MediaQuery.textScalerOf(context).scale(14) > 18
                ? null
                : 68,
            cacheExtent: 72,
            padding: EdgeInsets.zero,
            shrinkWrap: true,
            primary: false,
            itemCount: files.length,
            itemBuilder: (c, i) {
              final f = files[i];
              return Row(
                children: [
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 5),
                    child: _Thumbnail(
                      key: ObjectKey(f),
                      engine: engine,
                      uri: f['uri'],
                      photo: image,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          f['name'],
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                        if (f['size'] > 0)
                          Hint(
                            f['size'] < 1048576
                                ? '${(f['size'] / 1024).ceil()} KB'
                                : '${(f['size'] / 1048576).toStringAsFixed(2)} MB',
                          ),
                      ],
                    ),
                  ),
                  IconButton(
                    onPressed: locked ? null : () => remove(i),
                    tooltip: '移除',
                    icon: const Icon(Icons.close_rounded, size: 20),
                  ),
                ],
              );
            },
          ),
        ),
      ],
    );
  }
}

class _Thumbnail extends StatefulWidget {
  const _Thumbnail({
    super.key,
    required this.engine,
    required this.uri,
    required this.photo,
  });
  final Engine engine;
  final String uri;
  final bool photo;
  @override
  State<_Thumbnail> createState() => _ThumbnailState();
}

class _ThumbnailState extends State<_Thumbnail> {
  late final Future<Uint8List?> data = load();
  Future<Uint8List?> load() async {
    // Avoid starting decoder work for rows flung off screen in the same frame.
    await WidgetsBinding.instance.endOfFrame;
    if (!mounted) return null;
    final value = await widget.engine.native('thumbnail', {
      'uri': widget.uri,
      'photo': widget.photo,
    });
    return value is Uint8List ? value : null;
  }

  @override
  Widget build(BuildContext context) => ClipRRect(
    borderRadius: BorderRadius.circular(11),
    child: SizedBox.square(
      dimension: 52,
      child: ColoredBox(
        color: Theme.of(context).colorScheme.surfaceContainerHighest,
        child: FutureBuilder<Uint8List?>(
          future: data,
          builder: (context, snapshot) {
            const missing = Center(
              child: Text('无预览', style: TextStyle(fontSize: 11)),
            );
            if (snapshot.connectionState != ConnectionState.done)
              return const SizedBox.shrink();
            if (snapshot.data == null) return missing;
            return Image.memory(
              snapshot.data!,
              fit: BoxFit.cover,
              excludeFromSemantics: true,
              errorBuilder: (c, e, s) => missing,
            );
          },
        ),
      ),
    ),
  );
}

// Keep the continuous thumb under the finger. Quantize the displayed/stored value
// separately so discrete tick animation never competes with a drag.
class Adjustment extends StatefulWidget {
  const Adjustment({
    super.key,
    required this.label,
    required this.v,
    required this.min,
    required this.max,
    required this.steps,
    required this.places,
    required this.onChanged,
    this.suffix = '',
  });
  final String label, suffix;
  final double v, min, max;
  final int steps, places;
  final ValueChanged<double> onChanged;
  @override
  State<Adjustment> createState() => _AdjustmentState();
}

// The painted radius can change, the track geometry and endpoint clamps cannot.
class _SpringThumb extends RoundSliderThumbShape {
  const _SpringThumb(double lift)
    : super(enabledThumbRadius: 8 + 3.2 * lift, pressedElevation: 2);

  @override
  Size getPreferredSize(bool isEnabled, bool isDiscrete) =>
      const Size.square(16);
}

class _AdjustmentState extends State<Adjustment>
    with SingleTickerProviderStateMixin {
  late double value = widget.v;
  bool dragging = false;
  bool elastic = false;
  late final lift = AnimationController.unbounded(vsync: this);

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    elastic = BounceMotion.of(context);
    if (!elastic && (lift.isAnimating || lift.value != 0)) lift.value = 0;
  }

  void press(bool down) {
    dragging = down;
    if (!elastic) return;
    // A quick tap can start and end inside one frame. Give it a small
    // impulse too, and carry velocity through interrupted rebounds.
    final impulse = !down && lift.value < .35 ? 16.0 : lift.velocity;
    lift.animateWith(
      SpringSimulation(
        down
            ? const SpringDescription(mass: 1, stiffness: 920, damping: 32)
            : const SpringDescription(mass: 1, stiffness: 680, damping: 23),
        lift.value,
        down ? 1 : 0,
        impulse,
        tolerance: const Tolerance(distance: .006, velocity: .12),
        snapToEnd: true,
      ),
    );
  }

  @override
  void dispose() {
    lift.dispose();
    super.dispose();
  }

  @override
  void didUpdateWidget(Adjustment oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!dragging) value = widget.v;
  }

  double get _step =>
      widget.steps > 0 ? (widget.max - widget.min) / widget.steps : 0;

  double get _minimum => widget.min.isFinite ? widget.min : 0;

  double snap(double raw) {
    final step = _step;
    if (!raw.isFinite || !step.isFinite || step <= 0) return _minimum;
    final bounded = raw.clamp(widget.min, widget.max);
    return (widget.min + ((bounded - widget.min) / step).round() * step).clamp(
      widget.min,
      widget.max,
    );
  }

  String format(double v) =>
      snap(v).toStringAsFixed(widget.places.clamp(0, 20)) + widget.suffix;
  void update(double v) {
    if (!mounted || !v.isFinite || v == value) return;
    final before = snap(value), next = snap(v);
    setState(() => value = v);
    if (before != next) widget.onChanged(next);
  }

  @override
  Widget build(BuildContext context) {
    final valid = _step.isFinite && _step > 0;
    final min = _minimum;
    final max = valid ? widget.max : min;
    final control = SizedBox(
      height: 48,
      child: AnimatedBuilder(
        animation: lift,
        builder: (ctx, child) => SliderTheme(
          data: SliderTheme.of(ctx).copyWith(
            trackHeight: 5,
            thumbShape: _SpringThumb(lift.value.clamp(-.3, 1.25)),
            overlayShape: const RoundSliderOverlayShape(overlayRadius: 17),
          ),
          child: child!,
        ),
        child: Slider(
          min: min,
          max: max,
          value: value.isFinite ? value.clamp(min, max) : min,
          onChangeStart: (_) => press(true),
          onChanged: valid ? update : null,
          onChangeEnd: (v) {
            press(false);
            update(snap(v));
          },
          semanticFormatterCallback: format,
        ),
      ),
    );
    final label = Text(widget.label);
    final number = Text(
      format(value),
      textAlign: TextAlign.end,
      style: const TextStyle(
        fontFeatures: [FontFeature.tabularFigures()],
        fontWeight: FontWeight.w600,
      ),
    );
    return RepaintBoundary(
      child: Semantics(
        label: widget.label,
        child: LayoutBuilder(
          builder: (ctx, box) {
            if (box.maxWidth < 285 ||
                MediaQuery.textScalerOf(ctx).scale(14) > 16) {
              return Padding(
                padding: const EdgeInsets.only(top: 10),
                child: Column(
                  children: [
                    Row(
                      children: [
                        Expanded(child: label),
                        number,
                      ],
                    ),
                    control,
                  ],
                ),
              );
            }
            return Row(
              children: [
                SizedBox(width: 82, child: label),
                Expanded(child: control),
                SizedBox(width: 50, child: number),
              ],
            );
          },
        ),
      ),
    );
  }
}

// Keep the first row next to its heading during expansion. The default
// ExpansionTile centres the clipped body, revealing the middle rows first.
class ExpandableSettings extends StatefulWidget {
  const ExpandableSettings({
    required super.key,
    required this.title,
    required this.children,
  });

  final String title;
  final List<Widget> children;

  @override
  State<ExpandableSettings> createState() => _ExpandableSettingsState();
}

class _ExpandableSettingsState extends State<ExpandableSettings> {
  late bool open;

  @override
  void initState() {
    super.initState();
    open = PageStorage.maybeOf(context)?.readState(context) == true;
  }

  void toggle() {
    setState(() => open = !open);
    PageStorage.maybeOf(context)?.writeState(context, open);
  }

  @override
  Widget build(BuildContext context) => Column(
    children: [
      Semantics(
        expanded: open,
        button: true,
        child: ListTile(
          contentPadding: EdgeInsets.zero,
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(14),
          ),
          onTap: toggle,
          title: Text(
            widget.title,
            style: const TextStyle(fontWeight: FontWeight.w600),
          ),
          trailing: AnimatedRotation(
            turns: open ? .5 : 0,
            curve: open && BounceMotion.of(context) ? expandCurve : settleCurve,
            duration: motion(context, open ? 390 : 255),
            child: const Icon(Icons.expand_more_rounded),
          ),
        ),
      ),
      Reveal(
        show: open,
        child: Column(children: widget.children),
      ),
    ],
  );
}

// An inline setting grows from its own top edge, without moving controls above it.
class Reveal extends StatefulWidget {
  const Reveal({super.key, required this.show, required this.child});
  final bool show;
  final Widget child;

  @override
  State<Reveal> createState() => _RevealState();
}

class _RevealState extends State<Reveal> with SingleTickerProviderStateMixin {
  late final amount = AnimationController.unbounded(
    vsync: this,
    value: widget.show ? 1 : 0,
  );
  bool bounce = false;
  bool still = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final enabled = BounceMotion.of(context);
    still = MediaQuery.disableAnimationsOf(context);
    if (still || (bounce && !enabled)) amount.value = widget.show ? 1 : 0;
    bounce = enabled;
  }

  @override
  void didUpdateWidget(Reveal old) {
    super.didUpdateWidget(old);
    if (widget.show == old.show) return;
    // Retarget from the visible height, including when interrupted at the peak.
    final target = widget.show ? 1.0 : 0.0;
    if (still) {
      amount.value = target;
      return;
    }
    final remaining = (target - amount.value).abs().clamp(.24, 1.0);
    amount.animateTo(
      target,
      duration: Duration(
        milliseconds: ((widget.show ? 390 : 255) * remaining).round(),
      ),
      curve: !widget.show
          ? const Cubic(.30, .06, .30, 1)
          : bounce
          ? expandCurve
          : settleCurve,
    );
  }

  @override
  void dispose() {
    amount.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: amount,
    child: widget.child,
    builder: (c, content) {
      final t = amount.value;
      if (t <= 0) return const SizedBox.shrink();
      return IgnorePointer(
        ignoring: !widget.show || t < .95,
        child: ClipRect(
          child: Align(
            alignment: Alignment.topCenter,
            heightFactor: t,
            child: Transform.translate(
              offset: Offset(0, -8 * (1 - t)),
              child: Opacity(
                opacity: const Interval(.04, .78).transform(t.clamp(0, 1)),
                child: content,
              ),
            ),
          ),
        ),
      );
    },
  );
}

class Swap extends StatelessWidget {
  const Swap({super.key, required this.contentKey, required this.child});
  final Object contentKey;
  final Widget child;
  static Widget _enter(Widget child, Animation<double> animation) =>
      AnimatedBuilder(
        animation: animation,
        child: child,
        builder: (context, content) {
          final t = animation.value;
          return Transform.translate(
            offset: Offset(0, (Curves.easeOutBack.transform(t) - 1) * 10),
            child: Opacity(
              opacity: const Interval(
                0,
                .72,
                curve: Curves.easeOut,
              ).transform(t),
              child: content,
            ),
          );
        },
      );
  @override
  Widget build(BuildContext context) => ClipRect(
    child: AnimatedSwitcher(
      duration: motion(context, 305),
      reverseDuration: motion(context, 150),
      transitionBuilder: BounceMotion.of(context)
          ? _enter
          : AnimatedSwitcher.defaultTransitionBuilder,
      switchInCurve: BounceMotion.of(context) ? Curves.linear : settleCurve,
      switchOutCurve: Curves.easeInCubic,
      layoutBuilder: (current, previous) => Stack(
        alignment: Alignment.topCenter,
        children: [
          for (final item in previous)
            Positioned(
              top: 0,
              left: 0,
              right: 0,
              child: IgnorePointer(child: ExcludeSemantics(child: item)),
            ),
          if (current != null) current,
        ],
      ),
      child: KeyedSubtree(key: ValueKey(contentKey), child: child),
    ),
  );
}
