import 'dart:async';
import 'dart:io' show Platform;
import 'dart:typed_data';
import 'dart:ui' as ui;
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'dock_lens.dart';
import 'dock_metrics.dart';
import 'engine.dart' show titles;

/// This boundary contains only the page. Reading the window instead would
/// re-sample the dock, navigation overlays and dialogs into its own backdrop.
class DockSource extends ChangeNotifier {
  final key = GlobalKey();
  void invalidate() => notifyListeners();
}

class DockPage extends SingleChildRenderObjectWidget {
  DockPage({required this.source, required super.child})
    : super(key: source.key);
  final DockSource source;
  @override
  RenderRepaintBoundary createRenderObject(BuildContext context) =>
      _PageBoundary(source);
}

class _PageBoundary extends RenderRepaintBoundary {
  _PageBoundary(this.source);
  final DockSource source;

  @override
  void paint(PaintingContext context, Offset offset) {
    super.paint(context, offset);
    source.invalidate();
  }

  Future<ui.Image> read(Rect bounds) =>
      (layer! as OffsetLayer).toImage(bounds, pixelRatio: 1);
}

class KyantDock extends StatefulWidget {
  const KyantDock({
    super.key,
    required this.source,
    required this.extent,
    required this.pixelRatio,
    required this.rect,
    required this.pressure,
    this.bend = 0,
    required this.dark,
    required this.fallback,
  });

  final DockSource source;
  final Size extent;
  final Rect rect;
  final double pressure, pixelRatio, bend;
  final bool dark;
  final Widget fallback;

  static bool get supportedPlatform => Platform.isAndroid;
  @override
  State<KyantDock> createState() => _KyantDockState();
}

class _KyantDockState extends State<KyantDock> with WidgetsBindingObserver {
  static const _channel = MethodChannel('alh/kyant');
  static const _pad = 14.0;
  static final _live = <int, _KyantDockState>{};

  int? _id;
  bool _busy = false, _queued = false, _ready = false, _failed = false;
  bool _pageDirty = true, _poseDirty = true, _inkDirty = true, _paused = false;
  bool _reading = false, _waitingSurface = false;
  bool _sentInBuild = false;
  int _generation = 0;
  ({Uint8List pixels, int width, int height})? _lastPage;
  Map<String, Object>? _pending;
  late final int _width, _height;
  late final double _scaleX, _scaleY;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    widget.source.addListener(_refresh);
    final width = widget.extent.width + 2 * _pad;
    final height = widget.extent.height + 2 * _pad;
    // Limit the native RGBA mask and surface queues on high-density screens.
    final ratio = widget.pixelRatio.clamp(1.0, 3.25);
    _width = (width * ratio).round();
    _height = (height * ratio).round();
    // Flutter fits the texture back to its logical bounds on each axis.
    _scaleX = _width / width;
    _scaleY = _height / height;
    _open();
  }

  Future<void> _open() async {
    try {
      final id = await _channel.invokeMethod<int>('open', {
        'width': _width,
        'height': _height,
      });
      if (id == null) return;
      if (!mounted) {
        await _close(id);
        return;
      }
      if (_live.isEmpty) {
        _channel.setMethodCallHandler((call) async {
          if (call.method == 'refresh') _live[call.arguments]?._restore();
        });
      }
      _live[id] = this;
      _id = id;
      _schedule();
    } on MissingPluginException {
      // Android 12 and older have no android.graphics.RuntimeShader.
    } catch (e) {
      _fallback(e);
    }
  }

  Future<void> _close(int id) async {
    try {
      await _channel.invokeMethod<void>('close', {'id': id});
    } on PlatformException catch (_) {
      // Activity teardown can race Flutter disposal.
    } on MissingPluginException catch (_) {}
  }

  void _release() {
    final id = _id;
    if (id == null) return;
    _id = null;
    _live.remove(id);
    if (_live.isEmpty) _channel.setMethodCallHandler(null);
    unawaited(_close(id));
  }

  void _fallback(Object e) {
    if (!mounted) return;
    debugPrint('Kyant Backdrop unavailable: $e');
    _failed = true;
    _pending = null;
    _lastPage = null;
    _release();
    if (_ready) setState(() => _ready = false);
  }

  @override
  void didUpdateWidget(KyantDock old) {
    super.didUpdateWidget(old);
    if (old.source != widget.source) {
      old.source.removeListener(_refresh);
      widget.source.addListener(_refresh);
      _refresh();
    }
    if (widget.dark != old.dark) _pageDirty = true;
    if (widget.dark != old.dark ||
        old.rect != widget.rect ||
        old.bend != widget.bend ||
        old.pressure != widget.pressure) {
      _poseDirty = true;
      _schedule();
      // Include lift and return frames even when the centre is stationary.
      // The post-frame callback still handles page capture and back pressure.
      if (_ready && !_inkDirty && !_sentInBuild && _canDraw && _canSend) {
        _sentInBuild = true;
        unawaited(_send());
      }
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    _paused = state != AppLifecycleState.resumed;
    if (!_paused) _restore();
  }

  void _restore() {
    ++_generation;
    _waitingSurface = false;
    _pending = null;
    _lastPage = null;
    _inkDirty = true;
    _refresh();
  }

  void _refresh() {
    _pageDirty = true;
    _schedule();
  }

  // One capture and one native draw may overlap. A dragging finger never
  // waits for the GPU to read back the changing page behind it.
  bool get _canDraw =>
      mounted && _id != null && !_failed && !_paused && !_waitingSurface;
  bool get _canRead =>
      !_reading && _pending == null && _pageDirty && !(_busy && _inkDirty);
  bool get _canSend =>
      !_busy && (_pending != null || (_ready && !_inkDirty && _poseDirty));

  void _schedule() {
    if (_queued || !_canDraw || (!_canRead && !_canSend)) return;
    _queued = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final sent = _sentInBuild;
      _sentInBuild = false;
      _queued = false;
      if (!_canDraw) return;
      if (!sent && _canSend) unawaited(_send());
      if (_canRead) unawaited(_capture());
      if (sent && _canSend) _schedule();
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  Future<Uint8List> _rgba(ui.Image image) async {
    try {
      final bytes = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
      return bytes!.buffer.asUint8List(
        bytes.offsetInBytes,
        bytes.lengthInBytes,
      );
    } finally {
      image.dispose();
    }
  }

  // Cache the actual app glyphs and Chinese labels as one alpha mask. Android
  // uses this twice, once on the tray and once inside Kyant's moving lens.
  Future<Uint8List> _symbols() async {
    final recorder = ui.PictureRecorder();
    final canvas = Canvas(recorder)..scale(_scaleX, _scaleY);
    final step = (widget.extent.width - 2 * DockMetrics.inset) / titles.length;
    for (var i = 0; i < titles.length; i++) {
      final center = Offset(
        _pad + DockMetrics.inset + (i + .5) * step,
        _pad + widget.extent.height / 2,
      );
      canvas.save();
      canvas.translate(
        center.dx - DockMetrics.iconSize / 2,
        center.dy + DockMetrics.iconY - DockMetrics.iconSize / 2,
      );
      canvas.scale(DockMetrics.iconSize / 24);
      DockGlyph(
        i,
        Colors.white,
        Size.zero,
        Offset.zero,
        0,
        0,
      ).paint(canvas, const Size.square(24));
      canvas.restore();
      final text = TextPainter(
        text: TextSpan(
          text: titles[i],
          style: const TextStyle(
            fontSize: DockMetrics.fontSize,
            fontWeight: FontWeight.w500,
            color: Colors.white,
          ),
        ),
        textDirection: TextDirection.ltr,
        maxLines: 1,
        locale: const Locale('zh', 'CN'),
      )..layout();
      canvas.save();
      canvas.translate(center.dx, center.dy + DockMetrics.labelY);
      canvas.scale(((step - 4) / text.width).clamp(.1, 1.0));
      text.paint(canvas, Offset(-text.width / 2, -text.height / 2));
      text.dispose();
      canvas.restore();
    }
    final picture = recorder.endRecording();
    try {
      return _rgba(await picture.toImage(_width, _height));
    } finally {
      picture.dispose();
    }
  }

  // Exact comparison, including the last pixel. A changing progress label
  // above the tray can invalidate the page without changing this strip.
  static bool _samePixels(Uint8List a, Uint8List b) {
    if (a.length != b.length) return false;
    if ((a.offsetInBytes | b.offsetInBytes) & 3 != 0) return false;
    final n = a.length ~/ 4;
    final x = Uint32List.view(a.buffer, a.offsetInBytes, n);
    final y = Uint32List.view(b.buffer, b.offsetInBytes, n);
    for (var i = 0; i < n; ++i) {
      if (x[i] != y[i]) return false;
    }
    return true;
  }

  Future<void> _capture() async {
    _reading = true;
    _pageDirty = false;
    final generation = _generation;
    try {
      final page = widget.source.key.currentContext?.findRenderObject();
      final dock = context.findRenderObject();
      if (page is! _PageBoundary ||
          dock is! RenderBox ||
          !page.hasSize ||
          !dock.hasSize ||
          !page.attached ||
          !dock.attached) {
        throw StateError('Dock page detached');
      }
      final origin = page.globalToLocal(dock.localToGlobal(Offset.zero));
      final region = (origin & widget.extent).inflate(_pad);
      final image = await page.read(region);
      final width = image.width, height = image.height;
      final pixels = await _rgba(image);
      if (!_canDraw || generation != _generation) return;
      final last = _lastPage;
      if (!_inkDirty &&
          last != null &&
          last.width == width &&
          last.height == height &&
          _samePixels(last.pixels, pixels))
        return;
      final symbols = _inkDirty ? await _symbols() : null;
      if (!_canDraw || generation != _generation) return;
      _lastPage = (pixels: pixels, width: width, height: height);
      _pending = {
        'pageWidth': width,
        'pageHeight': height,
        'page': pixels,
        if (symbols != null) 'symbols': symbols,
      };
    } catch (e) {
      if (_canDraw && generation == _generation) _fallback(e);
    } finally {
      _reading = false;
      _schedule();
    }
  }

  Future<void> _send() async {
    _busy = true;
    final generation = _generation;
    try {
      final data = _pending ?? <String, Object>{};
      _pending = null;
      _poseDirty = false;
      data.addAll({
        'id': _id!,
        'scaleX': _scaleX,
        'slots': titles.length,
        'scaleY': _scaleY,
        'trayScale': DockMetrics.trayScale(
          widget.extent.width,
          widget.pressure,
        ),
        'symbolScale': 1 + DockMetrics.symbolLift * widget.pressure,
        'x': widget.rect.center.dx,
        'w': widget.rect.width,
        'h': widget.rect.height,
        'pressure': widget.pressure,
        'bend': widget.bend,
        'dark': widget.dark,
      });
      final drawn = await _channel
          .invokeMethod<bool>('frame', data)
          .timeout(const Duration(seconds: 3));
      if (!_canDraw || generation != _generation) return;
      if (drawn == true) {
        _inkDirty = false;
        if (!_ready) setState(() => _ready = true);
      } else {
        _waitingSurface = true;
        _lastPage = null;
        _pending = null;
        _inkDirty = true;
        if (_ready) setState(() => _ready = false);
      }
    } catch (e) {
      if (_canDraw && generation == _generation) _fallback(e);
    } finally {
      _busy = false;
      _schedule();
    }
  }

  @override
  void dispose() {
    widget.source.removeListener(_refresh);
    WidgetsBinding.instance.removeObserver(this);
    _release();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (!_ready) return widget.fallback;
    return DecoratedBox(
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(widget.extent.height / 2),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: widget.dark ? .17 : .085),
            blurRadius: 18,
            offset: const Offset(0, 3),
          ),
        ],
      ),
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          Positioned(
            top: -_pad,
            bottom: -_pad,
            left: -_pad,
            right: -_pad,
            child: Texture(textureId: _id!),
          ),
        ],
      ),
    );
  }
}
