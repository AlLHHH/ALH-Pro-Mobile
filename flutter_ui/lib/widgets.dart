import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'engine.dart';

const settleCurve = Cubic(.22, .74, .2, 1);

Duration motion(BuildContext context, int ms) =>
    MediaQuery.disableAnimationsOf(context)
    ? Duration.zero
    : Duration(milliseconds: ms);

AnimationStyle? motionStyle(BuildContext context) =>
    MediaQuery.disableAnimationsOf(context) ? AnimationStyle.noAnimation : null;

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
    final letters = Path()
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
    canvas.drawPath(
      letters.shift(const Offset(0, 2)),
      Paint()..color = Colors.white,
    );
  }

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
                curve: settleCurve,
                alignment: Alignment.topCenter,
                child: content,
              ),
      ),
    );
  }
}

class Line extends StatelessWidget {
  const Line(this.label, {super.key, this.value, this.tap});
  final String label;
  final String? value;
  final VoidCallback? tap;
  @override
  Widget build(BuildContext context) => InkWell(
    onTap: tap,
    borderRadius: BorderRadius.circular(15),
    child: ConstrainedBox(
      constraints: const BoxConstraints(minHeight: 50),
      child: Row(
        children: [
          Expanded(child: Text(label, style: const TextStyle(fontSize: 15))),
          if (value != null)
            Flexible(
              child: Align(
                alignment: Alignment.centerRight,
                child: Hint(value!),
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
  final ValueChanged<bool> change;
  @override
  Widget build(BuildContext context) => MergeSemantics(
    child: InkWell(
      onTap: () => change(!value),
      borderRadius: BorderRadius.circular(15),
      child: Row(
        children: [
          Expanded(child: Text(text, style: const TextStyle(fontSize: 15))),
          Switch(value: value, onChanged: change),
        ],
      ),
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
    this.onHelp,
  });
  final String label;
  final List<String> items;
  final int index;
  final bool sheet;
  final VoidCallback? onHelp;
  final ValueChanged<int> onChanged;
  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    if (sheet)
      return Line(
        label,
        value: items[index],
        tap: () async {
          final picked = await showModalBottomSheet<int>(
            sheetAnimationStyle: motionStyle(context),
            context: context,
            useSafeArea: true,
            showDragHandle: true,
            builder: (c) => SafeArea(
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
                      tileColor: i == index ? s.surfaceContainerHighest : null,
                      title: Text(items[i]),
                      trailing: i == index
                          ? const Icon(Icons.check_rounded)
                          : null,
                      onTap: () => Navigator.pop(c, i),
                    ),
                ],
              ),
            ),
          );
          if (picked != null && picked != index && context.mounted)
            onChanged(picked);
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
          final bar = Material(
            color: s.surfaceContainerHighest,
            clipBehavior: Clip.antiAlias,
            borderRadius: BorderRadius.circular(16),
            child: Padding(
              padding: const EdgeInsets.all(4),
              child: Stack(
                children: [
                  Positioned.fill(
                    child: AnimatedAlign(
                      alignment: Alignment(
                        -1 + 2 * index / (items.length - 1),
                        0,
                      ),
                      curve: Curves.easeOutCubic,
                      duration: motion(context, 300),
                      child: FractionallySizedBox(
                        widthFactor: 1 / items.length,
                        heightFactor: 1,
                        child: DecoratedBox(
                          decoration: BoxDecoration(
                            color: s.primary,
                            borderRadius: BorderRadius.circular(13),
                          ),
                        ),
                      ),
                    ),
                  ),
                  Row(
                    children: [
                      for (int i = 0; i < items.length; i++)
                        Expanded(
                          child: Semantics(
                            button: true,
                            selected: i == index,
                            child: InkWell(
                              borderRadius: BorderRadius.circular(13),
                              onTap: () => onChanged(i),
                              child: ConstrainedBox(
                                constraints: const BoxConstraints(
                                  minHeight: 40,
                                ),
                                child: Center(
                                  child: AnimatedDefaultTextStyle(
                                    duration: motion(context, 175),
                                    style: TextStyle(
                                      color: index == i
                                          ? s.onPrimary
                                          : s.onSurfaceVariant,
                                      fontWeight: FontWeight.w600,
                                      fontSize: 14,
                                    ),
                                    child: Text(
                                      items[i],
                                      textAlign: TextAlign.center,
                                    ),
                                  ),
                                ),
                              ),
                            ),
                          ),
                        ),
                    ],
                  ),
                ],
              ),
            ),
          );
          final labelText = Text(label, style: const TextStyle(fontSize: 15));
          final text = onHelp == null
              ? labelText
              : Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Flexible(child: labelText),
                    IconButton(
                      tooltip: '${label}说明',
                      onPressed: onHelp,
                      constraints: const BoxConstraints(
                        minWidth: 42,
                        minHeight: 42,
                      ),
                      padding: EdgeInsets.zero,
                      icon: Icon(
                        Icons.help_outline_rounded,
                        size: 19,
                        color: s.onSurfaceVariant,
                      ),
                    ),
                  ],
                );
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
                      child: Icon(
                        image
                            ? Icons.add_photo_alternate_outlined
                            : Icons.video_call_outlined,
                        size: 29,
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

class _AdjustmentState extends State<Adjustment> {
  late double value = widget.v;
  bool dragging = false;
  @override
  void didUpdateWidget(Adjustment oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!dragging) value = widget.v;
  }

  double snap(double raw) {
    final step = (widget.max - widget.min) / widget.steps;
    return (widget.min + ((raw - widget.min) / step).round() * step).clamp(
      widget.min,
      widget.max,
    );
  }

  String format(double v) =>
      snap(v).toStringAsFixed(widget.places) + widget.suffix;
  void update(double v) {
    final before = snap(value), next = snap(v);
    setState(() => value = v);
    if (before != next) widget.onChanged(next);
  }

  @override
  Widget build(BuildContext context) {
    final control = SizedBox(
      height: 48,
      child: SliderTheme(
        data: SliderTheme.of(context).copyWith(
          trackHeight: 5,
          thumbShape: const RoundSliderThumbShape(
            enabledThumbRadius: 8,
            pressedElevation: 2,
          ),
          overlayShape: const RoundSliderOverlayShape(overlayRadius: 17),
        ),
        child: Slider(
          min: widget.min,
          max: widget.max,
          value: value.clamp(widget.min, widget.max),
          onChangeStart: (_) => dragging = true,
          onChanged: update,
          onChangeEnd: (v) {
            dragging = false;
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

// An inline setting grows from its own top edge, without moving controls above it.
class Reveal extends StatelessWidget {
  const Reveal({super.key, required this.show, required this.child});
  final bool show;
  final Widget child;
  @override
  Widget build(BuildContext context) => TweenAnimationBuilder<double>(
    tween: Tween(end: show ? 1.0 : 0.0),
    duration: motion(context, show ? 365 : 280),
    curve: show ? settleCurve : const Cubic(.28, .08, .32, 1),
    child: child,
    builder: (c, t, content) {
      if (t == 0) return const SizedBox.shrink();
      return IgnorePointer(
        ignoring: t < .95,
        child: ClipRect(
          child: Align(
            alignment: Alignment.topCenter,
            heightFactor: t,
            child: Transform.translate(
              offset: Offset(0, -6 * (1 - t)),
              child: Opacity(
                opacity: const Interval(.08, .92).transform(t),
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
  @override
  Widget build(BuildContext context) => ClipRect(
    child: AnimatedSwitcher(
      duration: motion(context, 305),
      reverseDuration: motion(context, 150),
      switchInCurve: settleCurve,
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
