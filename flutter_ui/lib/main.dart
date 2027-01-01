import 'dart:async';
import 'dart:ui' show FrameTiming;
import 'package:flutter/foundation.dart'
    show LicenseEntryWithLineBreaks, LicenseRegistry, mapEquals;
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart' show RenderAbstractViewport;
import 'package:flutter/services.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'engine.dart';
import 'updates.dart';
import 'update_dialog.dart';
import 'launch.dart';
import 'widgets.dart';
import 'dock.dart';
import 'dock_metrics.dart';
import 'kyant_dock.dart';
import 'page_slide.dart';
import 'support_panel.dart';
import 'support_dialog.dart';
import 'settings_help.dart';
import 'render_stats.dart';

const fallbackVersion = '1.2.6';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  LicenseRegistry.addLicense(() async* {
    const notices = {
      'ALH Pro 手机版': 'LICENSE',
      '第三方组件与模型': 'THIRD_PARTY_NOTICES.md',
      '4xLSDIRCompactR3': 'CC-BY-4.0.txt',
      'ArtCNN C4F32_DS': 'ArtCNN.txt',
      'ReLinker': 'ReLinker.txt',
      'Kyant Backdrop': 'Kyant-Backdrop.txt',
      'ONNX Runtime': 'ONNXRuntime.txt',
      'ONNX Runtime QNN EP': 'ONNXRuntime-QNN.txt',
      'Flutter SDK': 'Flutter.txt',
      'Kvazaar': 'Kvazaar-LICENSE.txt',
    };
    for (final notice in notices.entries) {
      final text = await rootBundle.loadString('assets/legal/${notice.value}');
      yield LicenseEntryWithLineBreaks([notice.key], text);
    }
  });
  SystemChrome.setEnabledSystemUIMode(SystemUiMode.edgeToEdge);
  runApp(Studio(engine: Engine()));
}

class _UpdateRouteObserver extends NavigatorObserver {
  _UpdateRouteObserver(this.onReturned);
  final VoidCallback onReturned;

  @override
  void didPop(Route<dynamic> route, Route<dynamic>? previousRoute) =>
      onReturned();

  @override
  void didRemove(Route<dynamic> route, Route<dynamic>? previousRoute) =>
      onReturned();
}

class Studio extends StatefulWidget {
  const Studio({
    super.key,
    required this.engine,
    this.fetchRelease,
    this.fetchReleaseForVersion,
    this.retryDelays = const [
      Duration(seconds: 10),
      Duration(seconds: 30),
      Duration(seconds: 90),
    ],
  });
  final Future<AppRelease?> Function()? fetchRelease;
  final Future<AppRelease?> Function(String currentVersion)?
  fetchReleaseForVersion;
  final List<Duration> retryDelays;
  final Engine engine;
  @override
  State<Studio> createState() => _StudioState();
}

class _StudioState extends State<Studio> with WidgetsBindingObserver {
  final nav = GlobalKey<NavigatorState>();
  final messenger = GlobalKey<ScaffoldMessengerState>();
  final files = List.generate(settingsPage, (_) => <MapData>[]);
  MapData prefs = {}, x = {...defaults}, info = {}, job = {};
  int tab = 0;
  String? failure, cache;
  int? _pickingPage;
  bool _controlling = false;
  int _controlEpoch = 0;
  final _progressTick = ValueNotifier<int>(0);
  final _logTick = ValueNotifier<int>(0);
  int _cacheReads = 0;
  int _cacheTicket = 0;
  int _cachePolls = 0;
  Timer? timer, save, _nextUpdate, _retryUpdate;
  bool _updateDue = true;
  bool _updateSettled = false;
  int _updateRetryCount = 0;
  bool _showingUpdate = false;
  String? _announcedVersion;
  int _runs = 0;
  late final _UpdateRouteObserver _routeObserver = _UpdateRouteObserver(
    _schedulePendingUpdateCheck,
  );
  bool get _hasPendingUpdate =>
      available != null &&
      x['muteUpdates'] != true &&
      available!.version != _announcedVersion;
  bool locked = false, paused = false, reading = false;
  bool? screenOn;
  int? approvalId;
  DialogRoute<bool>? approvalRoute;
  bool? battery, notifications;
  int statusToken = 0;
  bool get running => job['busy'] == true;
  // Job completion restores the user's choices without writing over them.
  bool get reduceMotion =>
      x['animations'] == false ||
      (running && x['reduceMotionWhileProcessing'] == true);
  final lastJobs = List.generate(settingsPage, (_) => <String, dynamic>{});
  bool processing(int page) => running && job['page'] == page;
  bool get busy => running || locked;
  void acceptStatus(MapData state) {
    if (!running && state['busy'] == true) _runs++;
    final owner = state['page'];
    if (owner is int && owner >= 0 && owner < lastJobs.length) {
      lastJobs[owner] = state;
    }
    final history = state['history'];
    if (history is List && prefs['logs'] == true) {
      for (var i = 0; i < lastJobs.length && i < history.length; i++) {
        if (i == owner && state['busy'] == true) continue;
        if (history[i] is String)
          lastJobs[i] = {...lastJobs[i], 'log': history[i]};
      }
    }
    job = state;
    _watchFrames(running && !paused && job['paused'] != true);
  }

  final _frames = RenderStats();
  final _frameWindow = Stopwatch();

  void _watchFrames(bool enable) {
    if (_frameWindow.isRunning == enable) return;
    if (enable) {
      _frameWindow.reset();
      _frameWindow.start();
      WidgetsBinding.instance.addTimingsCallback(_onTimings);
    } else {
      WidgetsBinding.instance.removeTimingsCallback(_onTimings);
      _frameWindow.stop();
      _flushFrames();
    }
  }

  void _onTimings(List<FrameTiming> batch) {
    if (!mounted || !_frameWindow.isRunning) return;
    final view = WidgetsBinding.instance.platformDispatcher.implicitView;
    _frames.record(batch, view?.display.refreshRate ?? 60);
    if (_frameWindow.elapsedMilliseconds >= 15000) {
      _frameWindow.reset();
      _flushFrames();
    }
  }

  void _flushFrames() {
    final stats = _frames.take();
    if (stats != null) unawaited(_writeFrames(stats));
  }

  Future<void> _writeFrames(Map<String, int> stats) async {
    try {
      await api.call('renderStats', stats);
    } catch (_) {
      // Diagnostics must not block completion or surface a teardown error.
    }
  }

  final _dockSource = DockSource();
  final _jpegControl = GlobalKey();
  bool _safeGraphics = false;
  bool get _showGlass => !_safeGraphics && x['liquidGlass'] == true;
  Timer? _hardwareTimer;
  int _hardwareGeneration = 0;
  bool get _hardwarePending {
    final hw = info['hardware'];
    return hw is Map && (hw['npuPending'] == true || hw['gpuPending'] == true);
  }

  // 探测和任务状态分开读取，慢回包不能覆盖进度、暂停状态或结果弹窗。
  void _refreshHardwareWhenReady({int attempt = 0}) {
    _hardwareTimer?.cancel();
    final generation = ++_hardwareGeneration;
    if (paused || tab != settingsPage || info['hardware'] is! Map) return;
    // A settings visit reads cached results once. Only an active job's
    // in-flight probe needs polling. An untested device can stay idle.
    if (attempt > 0 && !_hardwarePending) return;
    // 慢驱动只在设置页继续低频刷新，离开页面或切后台即停止。
    final delay = Duration(
      milliseconds: attempt < 4 ? 500 : (attempt < 8 ? 2000 : 5000),
    );
    _hardwareTimer = Timer(delay, () async {
      if (tab != settingsPage || paused || !mounted) return;
      try {
        final hw = await api.call('hardware');
        if (!mounted || paused || generation != _hardwareGeneration) return;
        // Driver discovery may return the same pending state for several
        // seconds. Only repaint the page and its glass backdrop on a change.
        if (hw is Map && !mapEquals(info['hardware'] as Map?, hw)) {
          setState(() => info = {...info, 'hardware': hw});
        }
      } catch (_) {
        // 硬件信息暂时不可用，不影响本地任务。
      }
      if (mounted && generation == _hardwareGeneration) {
        _refreshHardwareWhenReady(attempt: attempt + 1);
      }
    });
  }

  bool get agreement => info['agreement'] == true;
  Engine get api => widget.engine;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    init();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _watchFrames(false);
    _dockSource.dispose();
    _bootNotice?.cancel();
    _hardwareTimer?.cancel();
    _nextUpdate?.cancel();
    _retryUpdate?.cancel();
    releases.dispose();
    _progressTick.dispose();
    _logTick.dispose();
    timer?.cancel();
    save?.cancel();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    paused = state != AppLifecycleState.resumed;
    _watchFrames(running && !paused && job['paused'] != true);
    _refreshHardwareWhenReady();
    if (paused) {
      timer?.cancel();
      _retryUpdate?.cancel();
      flush();
    } else {
      if (running) poll();
      // 从任务卡片打开系统电池设置后，会直接返回处理页。
      if (running || tab == settingsPage) readBackground();
      if (tab == settingsPage) readCache();
      if (!_updateSettled && x['muteUpdates'] != true && !agreement) {
        _updateDue = true;
        _updateRetryCount = 0;
      }
      if (_updateDue || info['showChanges'] == true || _hasPendingUpdate) {
        _queueStartupCheck();
      }
    }
  }

  int _bootAttempt = 0;
  Timer? _bootNotice;

  Future<void> init() async {
    final attempt = ++_bootAttempt;
    if (failure != null) setState(() => failure = null);
    // Keep accepting a slow response until the user explicitly retries.
    _bootNotice?.cancel();
    final notice = Timer(const Duration(seconds: 12), () {
      if (mounted && attempt == _bootAttempt) {
        setState(() => failure = '启动时间较长，正在读取本机设置。可以继续等待或重试。');
      }
    });
    _bootNotice = notice;
    try {
      final value = await api.call('init');
      if (!mounted || attempt != _bootAttempt) return;
      setState(() {
        failure = null;
        info = value;
        _safeGraphics = info['safeGraphics'] == true;
        final saved = AppRelease.fromCache(info['announcement']);
        releases.value = (
          release: saved,
          loading: false,
          offline: false,
          cached: saved != null,
        );
        prefs = info['prefs'];
        prefs['videoModel'] = videoModel(prefs['videoModel']);
        prefs['engine'] = interpolationEngine(
          prefs['engine'],
          hasAlh: info['alh'] == true,
        );
        acceptStatus(MapData.from(info['status']));
        x = readOptions(info['extra']);
        if (info['alh'] == false) x['blurAlgorithm'] = 0;
        if (running && job['page'] is int)
          tab = (job['page'] as int).clamp(0, settingsPage - 1);
      });
      _queueStartupCheck();
      if (running) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) poll();
        });
      }
      _refreshHardwareWhenReady();
      readBackground();
      if (tab == settingsPage) {
        readCache();
      }
    } catch (e) {
      if (mounted && attempt == _bootAttempt) {
        setState(() => failure = errorText(e));
      }
    } finally {
      notice.cancel();
    }
  }

  bool _checking = false, _manualRequested = false;

  AppRelease? available;
  final releases = ValueNotifier<ReleaseStatus>((
    release: null,
    loading: false,
    offline: false,
    cached: false,
  ));

  void openUpdateDetails() {
    detail(
      '更新详情',
      UpdateDetails(
        current: info['version'] ?? fallbackVersion,
        status: releases,
        refresh: () => _checkUpdates(manual: true, details: true),
        openPage: _openReleaseUrl,
      ),
    );
  }

  Future<void> _openReleaseUrl(String url) async {
    try {
      await api.native('openUpdate', url);
    } catch (e) {
      if (mounted) toast(e);
    }
  }

  Future<void> _cacheNotes(AppRelease item) async {
    try {
      await api.call('cacheAnnouncement', {
        'tag_name': item.tag,
        'body': item.notes,
      });
    } catch (_) {
      // Storage pressure should not interrupt a version check or a download.
    }
  }

  // Only one timer per session. A long stay in the background can leave
  // one check due, never a queue of missed requests.
  void _scheduleUpdate() {
    _nextUpdate?.cancel();
    _retryUpdate?.cancel();
    _updateDue = false;
    if (x['muteUpdates'] == true || agreement || info['version'] is! String)
      return;
    _nextUpdate = Timer(const Duration(hours: 2), () {
      _updateDue = true;
      if (mounted && !paused) unawaited(_checkUpdates());
    });
  }

  void _scheduleRetry() {
    if (x['muteUpdates'] == true ||
        agreement ||
        paused ||
        info['version'] is! String)
      return;
    if (_updateRetryCount >= widget.retryDelays.length) return;
    final delay = widget.retryDelays[_updateRetryCount++];
    _retryUpdate?.cancel();
    _retryUpdate = Timer(delay, () {
      if (mounted && !paused && x['muteUpdates'] != true && !agreement) {
        unawaited(_checkUpdates());
      }
    });
  }

  void _schedulePendingUpdateCheck() {
    if (!_hasPendingUpdate || agreement || paused) return;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) unawaited(_tryShowPendingUpdate());
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  Future<void> _tryShowPendingUpdate() async {
    if (!mounted ||
        paused ||
        agreement ||
        _showingChanges ||
        _showingUpdate ||
        running ||
        locked ||
        _pickingPage != null ||
        !_hasPendingUpdate) {
      return;
    }
    final navigator = nav.currentState;
    if (navigator == null || navigator.canPop()) return;
    final pending = available!;
    _announcedVersion = pending.version;
    await _showUpdate(pending);
  }

  bool _showingChanges = false;
  void _queueStartupCheck() {
    if (agreement || _showingChanges) return;
    WidgetsBinding.instance.addPostFrameCallback((_) async {
      if (!mounted || paused || agreement || _showingChanges) return;
      if (info['showChanges'] == true &&
          !running &&
          !locked &&
          nav.currentState?.canPop() == false) {
        _showingChanges = true;
        try {
          final saved = releases.value.release;
          await nav.currentState!.push(
            DialogRoute<void>(
              context: nav.currentState!.context,
              builder: (_) => ChangesDialog(
                version: info['version'],
                notes: saved?.version == info['version'] ? saved?.notes : null,
                onDetails: openUpdateDetails,
              ),
            ),
          );
          if (!mounted) return;
          info['showChanges'] = false;
          await api.call('changesSeen');
        } catch (e) {
          if (mounted) toast(e);
        } finally {
          _showingChanges = false;
        }
      }
      if (mounted && _updateDue) {
        unawaited(_checkUpdates());
      } else if (mounted && _hasPendingUpdate) {
        unawaited(_tryShowPendingUpdate());
      }
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  Future<void> _checkUpdates({
    bool manual = false,
    bool details = false,
  }) async {
    final current = info['version'];
    if (current is! String ||
        agreement ||
        (locked && manual) ||
        paused ||
        (!manual && x['muteUpdates'] == true))
      return;
    if (_checking) {
      if (manual && !details) setState(() => _manualRequested = true);
      return;
    }
    final runsAtRequest = _runs;
    _scheduleUpdate();
    setState(() {
      _checking = true;
      _manualRequested = manual;
    });
    final previous = releases.value;
    releases.value = (
      release: previous.release,
      loading: true,
      offline: false,
      cached: previous.cached,
    );
    AppRelease? release;
    bool newer = false;
    try {
      release = await (widget.fetchRelease != null
          ? widget.fetchRelease!()
          : (widget.fetchReleaseForVersion ??
                (v) => latestRelease(currentVersion: v))(current));
      newer = release?.newerThan(current) ?? false;
    } catch (_) {
      // An offline launch must never block local processing.
      release = null;
    }
    if (!mounted) return;
    final requested = _manualRequested;
    final cached = previous.release;
    final remote = release;
    final reuseNotes =
        remote != null &&
        remote.notes.isEmpty &&
        cached != null &&
        remote.version == cached.version &&
        cached.notes.isNotEmpty;
    if (reuseNotes) release = remote.withNotes(cached.notes);
    if (remote != null &&
        remote.notes.isNotEmpty &&
        (remote.notes != cached?.notes || remote.version != cached?.version)) {
      unawaited(_cacheNotes(remote));
    }
    releases.value = (
      release: release ?? cached,
      loading: false,
      offline: release == null,
      cached: reuseNotes || release == null && cached != null,
    );
    if (release != null) {
      _updateSettled = true;
      _updateRetryCount = 0;
      _retryUpdate?.cancel();
    }
    setState(() {
      if (release != null) available = newer ? release : null;
      _checking = false;
      _manualRequested = false;
    });
    if (release == null && !requested && !details) {
      _scheduleRetry();
    }
    if (details) return;
    if (!requested) {
      if (x['muteUpdates'] == true || !newer) return;
      await _tryShowPendingUpdate();
      return;
    }
    final navigator = nav.currentState;
    if (paused ||
        locked ||
        _runs != runsAtRequest ||
        agreement ||
        navigator == null ||
        navigator.canPop())
      return;
    if (release != null && !newer) {
      toast('当前已是最新版本 $current');
      return;
    }
    if (newer) _announcedVersion = release?.version;
    await _showUpdate(release);
  }

  Future<void> _showUpdate(AppRelease? release) async {
    if (_showingUpdate) return;
    final navigator = nav.currentState;
    if (navigator == null || navigator.canPop()) return;
    final current = info['version'] as String;
    _showingUpdate = true;
    String? url;
    try {
      url = await navigator.push(
        DialogRoute<String>(
          context: navigator.context,
          animationStyle: motionStyle(navigator.context),
          builder: (_) => UpdateDialog(
            current: current,
            release: release,
            onDetails: openUpdateDetails,
          ),
        ),
      );
    } finally {
      _showingUpdate = false;
    }
    if (url != null && mounted) await _openReleaseUrl(url);
  }

  String errorText(Object e) =>
      e is PlatformException ? e.message ?? e.code : e.toString();
  void toast(Object msg) {
    if (!mounted) return;
    messenger.currentState
      ?..hideCurrentSnackBar()
      ..showSnackBar(
        SnackBar(
          content: Text(
            errorText(msg),
            maxLines: 4,
            overflow: TextOverflow.ellipsis,
          ),
          margin: const EdgeInsets.fromLTRB(22, 8, 22, 88),
          behavior: SnackBarBehavior.floating,
        ),
      );
  }

  Future<void> guard(Future<void> Function() fn) async {
    if (locked) return;
    setState(() => locked = true);
    try {
      await fn();
    } catch (e) {
      toast(e);
    } finally {
      if (mounted) {
        setState(() => locked = false);
        _schedulePendingUpdateCheck();
      }
    }
  }

  Future<void> showCommunity(String group) => guard(() async {
    final copy = await nav.currentState!.push(
      DialogRoute<bool>(
        context: nav.currentContext!,
        animationStyle: motionStyle(nav.currentContext!),
        builder: (c) => AlertDialog(
          scrollable: true,
          title: const Text('官方Q群'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              ClipRRect(
                borderRadius: BorderRadius.circular(16),
                child: Image.asset(
                  'assets/qrcode_qq.png',
                  width: 232,
                  fit: BoxFit.contain,
                  semanticLabel: 'ALH Pro 官方Q群二维码，群号 $group',
                ),
              ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(c, false),
              child: const Text('关闭'),
            ),
            FilledButton.icon(
              onPressed: () => Navigator.pop(c, true),
              icon: const Icon(Icons.copy_rounded, size: 18),
              label: const Text('复制群号'),
            ),
          ],
        ),
      ),
    );
    if (copy == true && mounted) {
      await Clipboard.setData(ClipboardData(text: group));
      toast('群号 $group 已复制');
    }
  });

  DialogRoute<bool> confirmation(
    String title,
    String text,
    String label, {
    bool dismiss = true,
    VoidCallback? onCompatible,
  }) => DialogRoute<bool>(
    animationStyle: motionStyle(nav.currentContext!),
    context: nav.currentContext!,
    builder: (c) => AlertDialog(
      title: Text(title),
      content: SingleChildScrollView(
        child: Text(text, style: const TextStyle(height: 1.55)),
      ),
      actions: [
        if (dismiss)
          TextButton(
            onPressed: () => Navigator.pop(c, false),
            child: const Text('取消'),
          ),
        if (onCompatible != null)
          TextButton(
            onPressed: () {
              onCompatible();
              Navigator.pop(c, true);
            },
            child: const Text('本机兼容'),
          ),
        FilledButton(
          onPressed: () => Navigator.pop(c, true),
          child: Text(label),
        ),
      ],
    ),
  );

  List<MapData> _outputsOf(MapData state) {
    final raw = state['outputs'];
    if (raw is! List) return const [];
    final items = <MapData>[];
    for (final item in raw) {
      if (item is! Map) continue;
      final uri = item['uri'];
      final mime = item['mime'];
      if (uri is String &&
          uri.isNotEmpty &&
          mime is String &&
          mime.isNotEmpty) {
        items.add({'uri': uri, 'mime': mime});
      }
    }
    return items;
  }

  bool _sameOutputs(Object? a, Object? b) {
    final la = a is List ? a : const [];
    final lb = b is List ? b : const [];
    if (la.length != lb.length) return false;
    for (var i = 0; i < la.length; i++) {
      final ma = la[i];
      final mb = lb[i];
      if (ma is! Map || mb is! Map) return false;
      if (ma['uri'] != mb['uri'] || ma['mime'] != mb['mime']) return false;
    }
    return true;
  }

  Future<void> openOutput(List<MapData> outputs) async {
    if (outputs.isEmpty) return;
    try {
      await api.native('openOutput', {
        'uri': outputs.first['uri'],
        'mime': outputs.first['mime'],
      });
    } catch (e) {
      if (mounted) toast(e);
    }
  }

  Future<void> shareOutputs(List<MapData> outputs) async {
    if (outputs.isEmpty) return;
    try {
      await api.native('shareOutput', {
        'uris': [for (final o in outputs) o['uri']],
        'mime': outputs.first['mime'],
      });
    } catch (e) {
      if (mounted) toast(e);
    }
  }

  Future<void> _snoozeSupport(bool engaged) async {
    try {
      await api.call('snoozeSupport', engaged);
    } catch (_) {
      // Optional reminders must not interrupt viewing or saving the result.
    }
  }

  Future<void> _sponsor() => guard(() async {
    if (await api.native('sponsor') == true) await _snoozeSupport(true);
  });

  Future<void> _saveSponsor() => guard(() async {
    if (await api.native('saveSponsor') == true) {
      if (mounted) toast('赞赏码已保存到相册');
      await _snoozeSupport(true);
    }
  });

  Future<void> _offerSupport(int id, int page) async {
    bool ready() => mounted && !paused && !running && !locked && tab == page &&
        _pickingPage == null && nav.currentState?.canPop() == false;
    if (!ready()) return;
    try {
      if (await api.call('claimSupport', id) != true || !ready()) return;
    } catch (_) {
      return;
    }
    final later = await nav.currentState!.push(
      DialogRoute<bool>(
        context: nav.currentContext!,
        animationStyle: motionStyle(nav.currentContext!),
        barrierColor: const Color(0x660d0e15),
        builder: (_) => SupportDialog(
          safeGraphics: _safeGraphics,
          onSponsor: _sponsor,
          onSave: _saveSponsor,
          onQrViewed: () => unawaited(_snoozeSupport(true)),
        ),
      ),
    );
    if (later == true && mounted) await _snoozeSupport(false);
  }

  Future<void> _showResultDialog(String message, List<MapData> outputs) async {
    final page = tab;
    final supportId = job['supportId'];
    final route = DialogRoute<String>(
        animationStyle: motionStyle(nav.currentContext!),
        context: nav.currentContext!,
        builder: (c) => AlertDialog(
          title: const Text('处理结果'),
          content: SingleChildScrollView(
            child: Text(message, style: const TextStyle(height: 1.55)),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(c, 'share'),
              child: Text(outputs.length > 1 ? '分享 (${outputs.length})' : '分享'),
            ),
            OutlinedButton(
              onPressed: () => Navigator.pop(c, 'open'),
              style: OutlinedButton.styleFrom(
                minimumSize: const Size(0, 40),
                padding: const EdgeInsets.symmetric(horizontal: 14),
                textStyle: const TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.w600,
                ),
              ),
              child: const Text('打开查看'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(c, 'ok'),
              style: FilledButton.styleFrom(
                minimumSize: const Size(0, 40),
                padding: const EdgeInsets.symmetric(horizontal: 16),
                textStyle: const TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.w600,
                ),
              ),
              child: const Text('知道了'),
            ),
          ],
        ),
    );
    final action = await nav.currentState!.push(route);
    if (!mounted) return;
    if (action == 'open') {
      await openOutput(outputs);
    } else if (action == 'share') {
      await shareOutputs(outputs);
    } else if (action == 'ok' && supportId is int && supportId > 0) {
      await route.completed;
      await _offerSupport(supportId, page);
    }
  }

  Future<bool> confirm(
    String title,
    String text,
    String label, {
    bool dismiss = true,
  }) async =>
      await nav.currentState!.push(
        confirmation(title, text, label, dismiss: dismiss),
      ) ??
      false;

  // A foreground-service stop or a native timeout can invalidate a prompt
  // while it is on screen. Never hold the status loop open on user input.
  void updateApproval() {
    final id = running && (job['pending'] ?? '').isNotEmpty
        ? job['approvalId'] as int?
        : null;
    if (id == approvalId) return;
    approvalId = id;
    final stale = approvalRoute;
    approvalRoute = null;
    if (stale != null && stale.isActive) stale.navigator?.removeRoute(stale);
    if (id != null) unawaited(askApproval(id, job['pending']));
  }

  Future<void> askApproval(int id, String question) async {
    bool compatible = false;
    final route = confirmation(
      '确认超分尺寸',
      question,
      '按此尺寸处理',
      onCompatible: job['hasCompatibleSize'] == true
          ? () => compatible = true
          : null,
    );
    approvalRoute = route;
    try {
      final answer = await nav.currentState!.push(route);
      if (!mounted || approvalRoute != route) return;
      approvalRoute = null;
      await api.call('answer', {
        'id': id,
        'accepted': answer ?? false,
        if (compatible && answer == true) 'compatible': true,
      });
    } catch (e) {
      if (mounted && approvalId == id) {
        approvalId = null;
        approvalRoute = null;
        toast(e);
      }
    }
  }

  Future<void> reloadLog() async {
    final state = await api.call('status', true);
    if (!mounted || prefs['logs'] != true || state is! Map) return;
    // The job may have finished or changed during this read. Only the regular
    // status loop owns progress, completion dialogs and pause controls.
    if (running != (state['busy'] == true) || job['page'] != state['page'])
      return;
    setState(
      () => acceptStatus({
        ...job,
        'history': state['history'],
        'log': state['log'] ?? '',
      }),
    );
  }

  void change(String key, dynamic value, {bool rebuild = true}) {
    if (locked) return;
    final isExtra = defaults.containsKey(key);
    void update() {
      if (isExtra) {
        if (key == 'liquidGlass') _safeGraphics = false;
        x[key] = value;
      } else {
        prefs[key] = value;
        if (key == 'rife' && value == 1 && prefs['quality'] == 2)
          prefs['quality'] = 0;
      }
    }

    if (rebuild) {
      setState(update);
    } else {
      update();
    }
    if (key == 'jpeg' && value == 1) {
      WidgetsBinding.instance.addPostFrameCallback((_) => _revealJpegControl());
    }
    if (key == 'muteUpdates') _scheduleUpdate();
    if (isExtra) {
      save?.cancel();
      save = Timer(const Duration(milliseconds: 240), flush);
      if (running ||
          key == 'animations' ||
          key == 'reduceMotionWhileProcessing' ||
          key == 'liquidGlass' ||
          key == 'sliderBounce' ||
          key == 'swipePages' ||
          key == 'hideHelp' ||
          key == 'muteUpdates')
        unawaited(flush());
    } else {
      api
          .call('settings', {
            key: value,
            if (key == 'rife') 'quality': prefs['quality'],
          })
          .then<void>((_) async {
            if (mounted && key == 'logs' && value == true) await reloadLog();
          })
          .catchError((Object e) => toast(e));
    }
  }

  // The list scrolls under the floating dock. Reveal only the covered part
  // on an explicit switch to JPG, without moving a restored page on startup.
  void _revealJpegControl() {
    final ctx = _jpegControl.currentContext;
    if (!mounted || tab != 0 || x['jpeg'] != 1 || ctx == null) return;
    final box = ctx.findRenderObject();
    final position = Scrollable.maybeOf(ctx)?.position;
    if (box is! RenderBox ||
        !box.hasSize ||
        position == null ||
        !position.hasContentDimensions ||
        position.isScrollingNotifier.value) {
      return;
    }
    final viewport = RenderAbstractViewport.of(box);
    final end = viewport.getOffsetToReveal(box, 1).offset;
    final target = end + DockMetrics.height + DockMetrics.bottom + 16;
    if (target <= position.pixels) return;
    final duration = motion(ctx, 300);
    if (duration == Duration.zero) {
      position.jumpTo(
        target.clamp(position.minScrollExtent, position.maxScrollExtent),
      );
    } else {
      unawaited(
        position.animateTo(target, duration: duration, curve: settleCurve),
      );
    }
  }

  /// 批量更新多个表单字段并统一触发一次持久化，避免切换画质/码率时产生中间态。
  void changeBatch(MapData updates) {
    if (locked || updates.isEmpty) return;
    setState(() {
      for (final entry in updates.entries) {
        x[entry.key] = entry.value;
      }
    });
    save?.cancel();
    save = Timer(const Duration(milliseconds: 240), flush);
    if (running) unawaited(flush());
  }

  /// 弹出自定义目标码率面板：支持常用档位快捷点选和 0.5 ~ 250 Mbps 任意输入。
  Future<void> _pickCustomBitrate(int page) async {
    final current = resolvedVideoBitrateKbps(x, page);
    final initial = current > 0
        ? current
        : ((x['lastBitrateKbps$page'] as int?) ??
              videoBitrateDefaultCustomKbps);
    final picked = await showPanelSheet<int>(
      context: nav.currentContext!,
      builder: (_) => _CustomBitrateSheet(initialKbps: initial),
    );
    if (!mounted || picked == null) return;
    changeBatch({
      'bitrateKbps$page': picked,
      'lastBitrateKbps$page': picked,
      'bitrate$page': 0,
    });
  }

  Future<void> flush() async {
    if (save == null) return;
    save?.cancel();
    save = null;
    try {
      await api.call('settings', {
        'extra': {...x},
      });
    } catch (e) {
      toast(e);
    }
  }

  Future<void> readCache({bool periodic = false}) async {
    if (periodic && _cacheReads >= 2) return;
    _cacheReads++;
    final ticket = ++_cacheTicket;
    _cachePolls = 0;
    try {
      final v = await api.call('cache');
      if (mounted && ticket == _cacheTicket && cache != v) {
        setState(() => cache = v);
      }
    } catch (e) {
      if (mounted && ticket == _cacheTicket) toast(e);
    } finally {
      _cacheReads--;
    }
  }

  Future<void> readBackground() async {
    final ticket = ++statusToken;
    try {
      final state = await api.native('backgroundStatus');
      if (!mounted || ticket != statusToken || state is! Map) return;
      if (battery == state['battery'] &&
          notifications == state['notifications'])
        return;
      setState(() {
        battery = state['battery'] == true;
        notifications = state['notifications'] == true;
      });
    } catch (e) {
      if (mounted && ticket == statusToken) toast(e);
    }
  }

  Future<void> openPermission(String action) => guard(() async {
    await api.native(action);
    if (mounted && !paused) await readBackground();
  });

  void go(int i) {
    if (i == tab || i < 0 || i >= titles.length) return;
    // Selection is committed on release, even if the OS suppresses animation frames.
    setState(() => tab = i);
    _refreshHardwareWhenReady();
    if (i == settingsPage) {
      unawaited(readCache());
      unawaited(readBackground());
    }
  }

  Future<void> pick(int i) async {
    if (_pickingPage != null || locked || processing(i)) return;
    setState(() => _pickingPage = i);
    try {
      // 追加素材时保护其他工具仍在使用的授权。后台任务可能早于本次界面重建。
      final list = await api.native('pick', {
        'images': i == 0,
        'busy': running,
        'keep': files
            .expand((page) => page)
            .map((item) => item['uri'])
            .whereType<String>()
            .toSet()
            .toList(),
      });
      if (list == null || !mounted) return;
      final seen = {for (final f in files[i]) f['uri']};
      final added = <MapData>[];
      for (final item in list) {
        if (item is! Map || item['uri'] is! String || !seen.add(item['uri']))
          continue;
        added.add(MapData.from(item));
        if (added.length % 64 == 0) {
          await Future<void>.delayed(Duration.zero);
          if (!mounted) return;
        }
      }
      if (added.isNotEmpty) setState(() => files[i].addAll(added));
    } catch (e) {
      if (mounted) toast(e);
    } finally {
      if (mounted) {
        setState(() => _pickingPage = null);
        _schedulePendingUpdateCheck();
      }
    }
  }

  // A slow file picker or share destination must not prevent stopping a job.
  Future<void> control(bool stop) async {
    if (!running || _controlling) return;
    _controlling = true;
    _controlEpoch++;
    final run = _runs;
    try {
      if (stop) {
        await api.call('cancel');
      } else {
        final state = await api.call('pause', job['paused'] != true);
        if (mounted && running && run == _runs && state['busy'] == true) {
          setState(() => acceptStatus(MapData.from(state)));
        }
      }
    } catch (e) {
      if (mounted) toast(e);
    } finally {
      _controlEpoch++;
      _controlling = false;
    }
  }

  Future<void> start(int i) => guard(() async {
    if (files[i].isEmpty || running || _pickingPage == i) return;
    if (i == 1 &&
        prefs['engine'] == 1 &&
        prefs['tier'] == 2 &&
        info['pro'] == false &&
        !await confirm('Pro 档较占内存', '处理时间较长，内存不足时系统可能中止任务。', '继续处理'))
      return;
    await flush();
    await api.native('permissions');
    if (!mounted) return;
    final value = await api.call('start', snapshot(i, prefs, x, files[i]));
    if (!mounted) return;
    setState(() => acceptStatus(MapData.from(value)));
    poll();
  });
  Future<void> poll() async {
    timer?.cancel();
    if (reading || !mounted || paused) return;
    reading = true;
    try {
      final epoch = _controlEpoch;
      final state = await api.call('status');
      if (!mounted || paused) return;
      // A delayed pre-pause snapshot must never restore the old controls.
      // Always consume a completion, including one racing a stop request.
      if (state['busy'] == true && (_controlling || epoch != _controlEpoch)) {
        return;
      }
      if (job['page'] != state['page'] ||
          job['busy'] != state['busy'] ||
          job['pct'] != state['pct'] ||
          job['message'] != state['message'] ||
          job['log'] != state['log'] ||
          job['outputRate'] != state['outputRate'] ||
          job['speed'] != state['speed'] ||
          job['device'] != state['device'] ||
          job['eta'] != state['eta'] ||
          !_sameOutputs(job['outputs'], state['outputs']) ||
          job['hint'] != state['hint'] ||
          job['paused'] != state['paused'] ||
          job['approvalId'] != state['approvalId'] ||
          job['pending'] != state['pending']) {
        final sameTask =
            running &&
            state['busy'] == true &&
            state['page'] == job['page'] &&
            state['paused'] == job['paused'];
        if (sameTask) {
          // Only these two panels read a live task's changing measurements.
          final logChanged = state['log'] != job['log'];
          acceptStatus(MapData.from(state));
          if (tab == job['page']) {
            _progressTick.value++;
            if (logChanged) _logTick.value++;
          }
        } else {
          setState(() => acceptStatus(MapData.from(state)));
        }
      }
      updateApproval();
      final keep = running && prefs['keep'] == true;
      if (screenOn != keep) {
        try {
          await api.native('screen', keep);
          screenOn = keep;
        } catch (e) {
          toast(e);
        }
      }
      if (!mounted) return;
      if (tab == settingsPage && (!running || ++_cachePolls >= 5)) {
        unawaited(readCache(periodic: running));
        if (!running) _refreshHardwareWhenReady();
      }
      if (!running) {
        if (tab == job['page'] &&
            !locked &&
            nav.currentState?.canPop() == false) {
          final outputs = _outputsOf(job);
          if (outputs.isEmpty) {
            await confirm('处理结果', job['message'], '知道了', dismiss: false);
          } else {
            await _showResultDialog(job['message'] ?? '', outputs);
          }
        } else {
          toast(job['message'] ?? '处理结束');
        }
        if (mounted && info['showChanges'] == true) {
          _queueStartupCheck();
        } else if (mounted && _hasPendingUpdate) {
          _schedulePendingUpdateCheck();
        }
      }
    } catch (e) {
      toast(e);
    } finally {
      reading = false;
      if (mounted && running && !paused) {
        final liveBlur =
            tab == motionBlurPage && processing(tab) && job['paused'] != true;
        timer = Timer(Duration(milliseconds: liveBlur ? 140 : 420), poll);
      }
    }
  }

  late final lightTheme = theme(false), darkTheme = theme(true);
  ThemeData theme(bool dark) {
    final ink = dark ? const Color(0xfff5f5f6) : const Color(0xff191a1c);
    final paper = dark ? const Color(0xff1c1d20) : Colors.white;
    final scheme =
        ColorScheme.fromSeed(
          seedColor: ink,
          brightness: dark ? Brightness.dark : Brightness.light,
        ).copyWith(
          primary: ink,
          onPrimary: paper,
          surface: paper,
          onSurface: ink,
          surfaceContainerHighest: dark
              ? const Color(0xff2b2c30)
              : const Color(0xfff1f2f4),
          onSurfaceVariant: dark
              ? const Color(0xffadafb6)
              : const Color(0xff676a73),
        );
    return ThemeData(
      useMaterial3: true,
      colorScheme: scheme,
      scaffoldBackgroundColor: dark
          ? const Color(0xff101113)
          : const Color(0xfff5f6f8),
      splashFactory: NoSplash.splashFactory,
      highlightColor: ink.withValues(alpha: .065),
      iconButtonTheme: const IconButtonThemeData(
        style: ButtonStyle(shape: WidgetStatePropertyAll(CircleBorder())),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          minimumSize: const Size(0, 52),
          textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          minimumSize: const Size(0, 52),
          textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
          side: BorderSide(color: scheme.onSurface.withValues(alpha: .18)),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      navigatorKey: nav,
      navigatorObservers: [_routeObserver],
      scaffoldMessengerKey: messenger,
      debugShowCheckedModeBanner: false,
      locale: const Locale('zh', 'CN'),
      supportedLocales: const [Locale('zh', 'CN')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      theme: lightTheme,
      darkTheme: darkTheme,
      themeMode: ThemeMode.values[prefs['theme'] ?? 0],
      themeAnimationDuration:
          reduceMotion || MediaQuery.maybeDisableAnimationsOf(context) == true
          ? Duration.zero
          : const Duration(milliseconds: 240),
      builder: (ctx, child) {
        final media = MediaQuery.of(ctx);
        return MediaQuery(
          data: media.copyWith(
            disableAnimations: media.disableAnimations || reduceMotion,
          ),
          child: BounceMotion(
            enabled: x['sliderBounce'] != false,
            child: HelpHints(visible: x['hideHelp'] != true, child: child!),
          ),
        );
      },
      home: Builder(
        builder: (c) {
          final dark = Theme.of(c).brightness == Brightness.dark;
          final style = dark
              ? SystemUiOverlayStyle.light
              : SystemUiOverlayStyle.dark;
          return AnnotatedRegion<SystemUiOverlayStyle>(
            value: style.copyWith(
              statusBarColor: Colors.transparent,
              systemNavigationBarColor: Colors.transparent,
              systemNavigationBarContrastEnforced: false,
            ),
            child: Scaffold(
              body: LaunchCover(
                ready: failure != null || prefs.isNotEmpty,
                child: SafeArea(
                  child: Center(
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 640),
                      child: failure != null
                          ? Center(
                              child: TextButton(
                                onPressed: init,
                                child: Text('$failure\n重试'),
                              ),
                            )
                          : prefs.isEmpty
                          ? _bootAttempt > 1
                                ? const Center(child: Text('正在重新读取设置…'))
                                : const SizedBox.expand()
                          : agreement
                          ? terms(true)
                          : Builder(builder: home),
                    ),
                  ),
                ),
              ),
            ),
          );
        },
      ),
    );
  }

  Widget home(BuildContext c) => Column(
    children: [
      const Padding(padding: EdgeInsets.fromLTRB(18, 7, 18, 8), child: Brand()),
      Expanded(
        child: Stack(
          fit: StackFit.expand,
          children: [
            NotificationListener<ScrollNotification>(
              onNotification: (notice) {
                _dockSource.invalidate();
                return false;
              },
              child: DockPage(
                source: _dockSource,
                child: ColoredBox(
                  color: Theme.of(c).scaffoldBackgroundColor,
                  child: PageSlide(
                    key: const ValueKey('active-page'),
                    index: tab,
                    count: titles.length,
                    swipe: x['swipePages'] == true,
                    onSelect: go,
                    child: _activePage(tab),
                  ),
                ),
              ),
            ),
            // Fade only the last few pixels of the scrolling page. The gesture
            // inset stays clear, and content behind the floating dock can scroll.
            Positioned(
              left: 0,
              right: 0,
              bottom: 0,
              height: 28,
              child: IgnorePointer(
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    gradient: LinearGradient(
                      begin: Alignment.topCenter,
                      end: Alignment.bottomCenter,
                      stops: const [0, .52, .92, 1],
                      colors: [
                        for (final a in const [0.0, .30, .96, 1.0])
                          Theme.of(
                            c,
                          ).scaffoldBackgroundColor.withValues(alpha: a),
                      ],
                    ),
                  ),
                ),
              ),
            ),
            Positioned(
              left: DockMetrics.margin,
              right: DockMetrics.margin,
              bottom: DockMetrics.bottom,
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(
                    maxWidth: DockMetrics.maxWidth,
                  ),
                  child: Dock(
                    source: _dockSource,
                    selected: tab,
                    onSelect: go,
                    glass: _showGlass,
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    ],
  );
  Widget _activePage(int i) => Column(
    key: ValueKey(i),
    children: [
      if (running && i < settingsPage && !processing(i))
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 7, 16, 0),
          child: otherTaskNotice(i),
        ),
      Expanded(
        child: PageList(
          page: i,
          belowNotice: running && i < settingsPage && !processing(i),
          children: [if (i < settingsPage) ...task(i) else ...settings()],
        ),
      ),
    ],
  );

  Widget terms(bool first) => ListView(
    padding: const EdgeInsets.all(20),
    children: [
      const Brand(),
      const SizedBox(height: 20),
      const Heading('使用协议与免责声明'),
      for (final section in info['terms']) ...[
        const SizedBox(height: 18),
        Semantics(
          header: true,
          child: Text(
            section[0],
            style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 16),
          ),
        ),
        const SizedBox(height: 6),
        if (section.length > 2 && section[2] == true)
          DecoratedBox(
            decoration: BoxDecoration(
              color: Theme.of(
                nav.currentContext!,
              ).colorScheme.surfaceContainerHighest,
              borderRadius: BorderRadius.circular(14),
            ),
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Text(
                section[1],
                style: const TextStyle(
                  height: 1.65,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ),
          )
        else
          Text(section[1], style: const TextStyle(height: 1.7)),
      ],
      const SizedBox(height: 22),
      if (first) ...[
        IgnorePointer(
          ignoring: locked,
          child: Toggle(
            '启动时自动检查更新',
            value: x['muteUpdates'] != true,
            change: (enabled) => setState(() => x['muteUpdates'] = !enabled),
          ),
        ),
        const Hint('启动时和前台使用期间每两小时向 GitHub 查询版本。处理时不自动弹窗，可在设置中关闭。'),
        const SizedBox(height: 18),
        FilledButton(
          onPressed: locked
              ? null
              : () => guard(() async {
                  final saved = await api.call('accept', {
                    'muteUpdates': x['muteUpdates'],
                  });
                  if (saved != true) {
                    toast('未能保存选择，请重试。');
                    return;
                  }
                  if (mounted) {
                    setState(() => info['agreement'] = false);
                    _queueStartupCheck();
                  }
                }),
          child: const Text('我已阅读并同意'),
        ),
        TextButton(
          onPressed: () => SystemNavigator.pop(),
          child: const Text('不同意，退出'),
        ),
      ],
    ],
  );
  Widget select(
    String label,
    String key,
    List<String> options, {
    int offset = 0,
    List<int>? values,
    bool sheet = false,
    List<String>? details,
    List<String?>? badges,
    Set<int> disabled = const {},
    VoidCallback? help,
  }) {
    final current = (prefs[key] ?? x[key]) as int;
    final mapped = values?.indexOf(current) ?? -1;
    return Choice(
      key: ValueKey(key),
      onHelp: help,
      label: label,
      items: options,
      index: values == null ? current - offset : (mapped < 0 ? 0 : mapped),
      sheet: sheet,
      details: details,
      badges: badges,
      disabled: disabled,
      onChanged: (v) => change(key, values == null ? v + offset : values[v]),
    );
  }

  Widget toggle(String label, String key) =>
      Toggle(label, value: prefs[key] ?? x[key], change: (v) => change(key, v));
  Widget slider(
    String label,
    String key,
    double min,
    double max,
    int steps, {
    int places = 0,
    String suffix = '',
  }) => Adjustment(
    key: ValueKey(key),
    label: label,
    v: (x[key] as num).toDouble(),
    min: min,
    max: max,
    steps: steps,
    places: places,
    suffix: suffix,
    onChanged: (v) => change(
      key,
      places == 0 ? v.round() : double.parse(v.toStringAsFixed(places)),
      rebuild: false,
    ),
  );

  Widget otherTaskNotice(int i) => Panel(
    key: ValueKey('other-job-$i'),
    animate: false,
    children: [
      InkWell(
        borderRadius: BorderRadius.circular(15),
        onTap: () {
          if (running) go(job['page']);
        },
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 7),
          child: Row(
            children: [
              Icon(
                job['paused'] == true
                    ? Icons.pause_circle_outline_rounded
                    : Icons.timelapse_rounded,
                size: 22,
              ),
              const SizedBox(width: 11),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '${titles[job['page']]}${job['paused'] == true ? "已暂停" : "处理中"}',
                      style: const TextStyle(fontWeight: FontWeight.w600),
                    ),
                    const SizedBox(height: 3),
                    const Hint('可先选择素材、调整参数，任务结束后再开始'),
                  ],
                ),
              ),
              const SizedBox(width: 6),
              const Icon(Icons.chevron_right_rounded, size: 20),
            ],
          ),
        ),
      ),
    ],
  );

  Widget _progressPanel(BuildContext context, int i) {
    final image = i == 0;
    // A null value runs a continuous indeterminate ticker, even when the
    // user has disabled animations or paused at the model-loading stage.
    final progress = ((job['pct'] as num?) ?? 0).clamp(0, 100) / 100;
    final waiting =
        progress == 0 &&
        job['paused'] != true &&
        !MediaQuery.disableAnimationsOf(context);
    final device = (job['device'] as String? ?? '').trim();
    final eta = (job['eta'] as String? ?? '').trim();
    final rate = !image ? (job['outputRate'] as String? ?? '') : '';
    final speed = !image && job['paused'] != true
        ? (job['speed'] as String? ?? '')
        : '';
    return Panel(
      key: ValueKey('active-job-$i'),
      title: titles[i],
      trailing: device.isNotEmpty || rate.isNotEmpty
          ? Expanded(
              flex: 2,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    mainAxisAlignment: MainAxisAlignment.end,
                    children: [
                      if (device.isNotEmpty)
                        DecoratedBox(
                          key: ValueKey('job-device-$i'),
                          decoration: BoxDecoration(
                            color: Theme.of(
                              context,
                            ).colorScheme.surfaceContainerHighest,
                            borderRadius: BorderRadius.circular(20),
                          ),
                          child: Padding(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 8,
                              vertical: 2,
                            ),
                            child: Text(
                              device,
                              style: TextStyle(
                                fontSize: 11.5,
                                fontWeight: FontWeight.w600,
                                color: Theme.of(
                                  context,
                                ).colorScheme.onSurfaceVariant,
                              ),
                            ),
                          ),
                        ),
                      if (device.isNotEmpty && rate.isNotEmpty)
                        const SizedBox(width: 6),
                      if (rate.isNotEmpty)
                        Flexible(
                          child: Text(
                            rate,
                            textAlign: TextAlign.end,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(
                              fontWeight: FontWeight.w600,
                              fontSize: 14,
                            ),
                          ),
                        ),
                    ],
                  ),
                  if (speed.isNotEmpty)
                    Text(
                      speed,
                      textAlign: TextAlign.end,
                      style: TextStyle(
                        color: Theme.of(context).colorScheme.onSurfaceVariant,
                        fontSize: 12,
                      ),
                    ),
                ],
              ),
            )
          : null,
      children: [
        Text(job['message'] ?? ''),
        const SizedBox(height: 10),
        RepaintBoundary(
          child: LinearProgressIndicator(
            value: waiting ? null : progress,
            borderRadius: BorderRadius.circular(6),
          ),
        ),
        if (job['paused'] != true && eta.isNotEmpty) ...[
          const SizedBox(height: 8),
          Text(
            eta,
            key: ValueKey('job-eta-$i'),
            style: TextStyle(
              fontSize: 12.5,
              color: Theme.of(context).colorScheme.onSurfaceVariant,
            ),
          ),
        ],
        if ((job['hint'] as String? ?? '').isNotEmpty) ...[
          const SizedBox(height: 8),
          Hint(job['hint'] as String),
        ],
        if (battery == false && i != 0) ...[
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: Text(
                  '后台用电受限，切到后台后任务可能暂停或中断',
                  style: TextStyle(
                    fontSize: 12,
                    color: Theme.of(context).colorScheme.onSurfaceVariant,
                  ),
                ),
              ),
              TextButton(
                onPressed: () => openPermission('openBattery'),
                style: TextButton.styleFrom(
                  padding: const EdgeInsets.symmetric(horizontal: 10),
                  minimumSize: const Size(0, 32),
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                child: const Text('去开启'),
              ),
            ],
          ),
        ],
        const SizedBox(height: 14),
        Row(
          children: [
            Expanded(
              child: OutlinedButton(
                onPressed: () => control(false),
                child: Text(job['paused'] == true ? '继续' : '暂停'),
              ),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: FilledButton(
                onPressed: () => control(true),
                child: const Text('停止'),
              ),
            ),
          ],
        ),
        if (job['paused'] == true) ...[
          const SizedBox(height: 8),
          const Hint('暂停期间请勿关闭应用。进程结束后，未完成的任务需重新处理，已保存的成品会保留。'),
        ],
      ],
    );
  }

  Widget _logPanel(BuildContext context, int i) {
    final owner = processing(i);
    final log = (lastJobs[i]['log'] as String? ?? '').trim();
    return Panel(
      key: ValueKey('run-log-$i'),
      animate: false,
      title: '运行日志',
      trailing: TextButton(onPressed: viewLogs, child: const Text('查看日志')),
      children: [
        if (log.isEmpty)
          Text(
            owner ? '正在准备任务…' : '暂无运行记录',
            style: TextStyle(
              color: Theme.of(context).colorScheme.onSurfaceVariant,
              fontSize: 13,
            ),
          )
        else
          SelectableText(
            log,
            style: const TextStyle(fontSize: 12, height: 1.55),
          ),
      ],
    );
  }

  List<Widget> task(int i) {
    final image = i == 0, interp = i == 1, blur = i == motionBlurPage;
    const ratios = [4, 3, 5]; // Stored mode values, with 50% as the default.
    final repair = prefs['repair'] as int? ?? 0;
    final fixedRepair = ratios.contains(repair);
    final entries = files[i];
    final twoXOnly = !interp && is2xOnlyModel(i, prefs);
    final owner = processing(i);
    final result = lastJobs[i];
    final resultOutputs = _outputsOf(result);
    return [
      ImportPanel(
        engine: api,
        image: image,
        files: entries,
        locked: locked || owner || _pickingPage != null,
        add: () => pick(i),
        remove: (j) => setState(() => entries.removeAt(j)),
        clear: () => setState(entries.clear),
      ),
      if (_pickingPage == i)
        const Padding(
          padding: EdgeInsets.only(bottom: 12),
          child: Hint('正在读取素材…'),
        ),
      IgnorePointer(
        ignoring: locked || owner,
        child: Column(
          children: [
            Panel(
              title: titles[i],
              children: [
                if (blur) ...[
                  select(
                    '算法',
                    'blurAlgorithm',
                    blurAlgorithms,
                    disabled: info['alh'] == false ? const {1} : const {},
                    help: () => showHelp(nav.currentContext!, motionBlurHelp),
                  ),
                  if (info['alh'] == false) const Hint('当前设备无法使用 ALH，已选用快速算法。'),
                  slider('模糊率', 'blurRate', 0, 100, 100, suffix: '%'),
                  slider('融合效果', 'blurBlend', 0, 100, 100, suffix: '%'),
                  select('方向', 'blurDirection', blurDirections),
                  const Hint('模糊率控制拖影长度，融合效果控制拖影浓淡。'),
                ] else
                  Choice(
                    key: ValueKey('scale$i'),
                    label: interp ? '补帧倍率' : '放大倍率',
                    items: const ['2×', '3×', '4×'],
                    index: twoXOnly ? 0 : x['scale$i'] as int,
                    disabled: twoXOnly ? const {1, 2} : const {},
                    onChanged: (v) {
                      if (!twoXOnly) change('scale$i', v);
                    },
                  ),
                if (image) ...[
                  select(
                    '超分模型',
                    'photoModel',
                    photoModelOptions,
                    values: photoModelValues,
                    sheet: true,
                    details: photoModelDetails,
                    badges: photoModelBadges,
                  ),
                  if (prefs['photoModel'] == 4 && !owner)
                    Row(
                      children: [
                        const Expanded(child: Hint('超高清计算量大，大图可能需要数分钟。')),
                        TextButton(
                          onPressed: () => change('photoModel', 0),
                          child: const Text('切换通用'),
                        ),
                      ],
                    ),
                  Choice(
                    label: '模糊图智能修复',
                    items: const ['自动', '固定缩放', '关'],
                    index: fixedRepair
                        ? 1
                        : prefs['repair'] == 2
                        ? 2
                        : 0,
                    onHelp: () => showHelp(nav.currentContext!, blurRepairHelp),
                    onChanged: (v) =>
                        change('repair', [0, fixedRepair ? repair : 3, 2][v]),
                  ),
                  Reveal(
                    show: fixedRepair,
                    child: Choice(
                      label: '修复预缩比例',
                      items: const ['25%', '50%', '75%'],
                      index: fixedRepair ? ratios.indexOf(repair) : 1,
                      onChanged: (v) => change('repair', ratios[v]),
                    ),
                  ),
                ] else if (interp) ...[
                  if (info['alh'] == true)
                    select('补帧算法', 'engine', ['RIFE', 'ALH Frame']),
                  Swap(
                    contentKey: prefs['engine'],
                    child: prefs['engine'] == 1
                        ? select(
                            '质量',
                            'tier',
                            ['Lite', '标准', 'Pro'],
                            help: () => showHelp(nav.currentContext!, alhHelp),
                          )
                        : Column(
                            children: [
                              select('模型', 'rife', ['均衡', '高质量']),
                              Swap(
                                contentKey: prefs['rife'],
                                child: select(
                                  '质量',
                                  'quality',
                                  [
                                    '标准',
                                    '快速',
                                    if (prefs['rife'] == 0) '半分辨率光流',
                                  ],
                                  help: () => showHelp(
                                    nav.currentContext!,
                                    rifeHelp,
                                    half: prefs['rife'] == 0,
                                  ),
                                ),
                              ),
                            ],
                          ),
                  ),
                  toggle('转场判定', 'scene'),
                  Reveal(
                    show: x['scene'],
                    child: slider('转场阈值', 'sceneCut', 0, 100, 100),
                  ),
                ] else if (!blur) ...[
                  select(
                    '超分模型',
                    'videoModel',
                    videoModelOptions,
                    values: videoModelValues,
                    sheet: true,
                    details: videoModelDetails,
                    badges: videoModelBadges,
                    help: () => showHelp(nav.currentContext!, videoModelHelp),
                  ),
                  select(
                    '分块大小',
                    'videoTile',
                    [
                      for (final size in videoTiles)
                        size == 0 ? '自动' : '$size × $size px',
                    ],
                    sheet: true,
                    help: () => showHelp(nav.currentContext!, videoTileHelp),
                  ),
                ],
              ],
            ),
            if (interp)
              Panel(
                title: '去重复帧',
                trailing: Semantics(
                  container: true,
                  label: '去重复帧',
                  child: Switch(
                    value: x['dedup'],
                    onChanged: (v) => change('dedup', v),
                  ),
                ),
                children: [
                  Reveal(
                    show: x['dedup'],
                    child: Column(
                      children: [
                        select('检测模式', 'mode', ['智能检测', '动漫模式', '手动模式']),
                        Swap(
                          contentKey: (x['mode'], x['algo']),
                          child: Column(
                            children: [
                              if (x['mode'] == 0)
                                select(
                                  '检测策略',
                                  'smart',
                                  smartOptions,
                                  values: smartValues,
                                ),
                              if (x['mode'] == 1)
                                select('动漫节奏', 'anime', [
                                  '去除一拍二',
                                  '去除一拍三',
                                  '去除一拍二与一拍三',
                                  '半拍二',
                                  '去除一拍四',
                                ], sheet: true),
                              if (x['mode'] == 2) ...[
                                select('算法', 'algo', [
                                  '内容帧率采样',
                                  '帧差 + SSIM',
                                  '重复帧检测',
                                  '画面变化阈值',
                                ], sheet: true),
                                if (x['algo'] == 0)
                                  slider(
                                    '内容帧率',
                                    'fps',
                                    1,
                                    120,
                                    1190,
                                    places: 1,
                                  ),
                                if (x['algo'] == 1) ...[
                                  slider('帧差阈值', 'sad', .5, 10, 95, places: 1),
                                  slider(
                                    '相似度',
                                    'ssim',
                                    .9,
                                    .999,
                                    99,
                                    places: 3,
                                  ),
                                  toggle('微动防线', 'protect'),
                                ],
                                if (x['algo'] == 2) ...[
                                  slider('变化判线', 'hi', 4, 24, 20),
                                  slider('相似判线', 'lo', 2, 10, 8),
                                  slider('重复比例', 'frac', .1, .6, 50, places: 2),
                                ],
                                if (x['algo'] == 3)
                                  slider(
                                    '变化阈值',
                                    'thr',
                                    .001,
                                    .5,
                                    499,
                                    places: 3,
                                  ),
                              ],
                              if (x['mode'] == 1 ||
                                  x['mode'] == 2 && x['algo'] == 0)
                                toggle('相位自动对齐', 'align'),
                            ],
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            if (image)
              Panel(
                animate: false,
                children: [
                  ExpandableSettings(
                    key: const PageStorageKey('photo-enhance'),
                    title: '画面增强',
                    children: [
                      select('降噪', 'denoise', ['关闭', '轻度', '中度', '强度']),
                      for (final field in {
                        '清晰度': 'clarity',
                        '锐化': 'sharpen',
                        '反锐化遮罩': 'unsharp',
                        '去雾': 'dehaze',
                        '细节': 'detail',
                        '去模糊': 'deblur',
                      }.entries)
                        slider(field.key, field.value, 0, 100, 100),
                    ],
                  ),
                ],
              ),
            if (i == 2)
              Panel(
                animate: false,
                children: [
                  ExpandableSettings(
                    key: const PageStorageKey('video-enhance'),
                    title: '画面增强',
                    children: [
                      slider('自适应锐化', 'videoSharpen', 0, 100, 100, suffix: '%'),
                    ],
                  ),
                ],
              ),
            Panel(
              animate: image,
              children: [
                if (image) ...[
                  select('输出格式', 'jpeg', ['PNG', 'JPG']),
                  if (x['jpeg'] == 1)
                    KeyedSubtree(
                      key: _jpegControl,
                      child: slider('JPG 质量', 'jpegQuality', 1, 100, 99),
                    ),
                ] else
                  Choice(
                    key: ValueKey('export$i'),
                    label: i == 2 ? '视频码率' : '视频码率 / 画质',
                    items: videoQualityOptions,
                    index: resolvedVideoBitrateKbps(x, i) > 0
                        ? videoQualityOptions.length - 1
                        : exportQuality(x, i) - highQualityId,
                    onHelp: () =>
                        showHelp(nav.currentContext!, videoEncodingHelp),
                    onChanged: (v) {
                      if (v < videoQualityOptions.length - 1) {
                        changeBatch({
                          'export$i': v + highQualityId,
                          'bitrateKbps$i': 0,
                          'bitrate$i': 0,
                        });
                      } else {
                        final saved = x['lastBitrateKbps$i'] as int?;
                        final target =
                            saved != null &&
                                saved >= videoBitrateMinKbps &&
                                saved <= videoBitrateMaxKbps
                            ? saved
                            : videoBitrateDefaultCustomKbps;
                        changeBatch({
                          'bitrateKbps$i': target,
                          'lastBitrateKbps$i': target,
                          'bitrate$i': 0,
                        });
                      }
                    },
                  ),
                if (!image) ...[
                  Reveal(
                    show: !owner && resolvedVideoBitrateKbps(x, i) > 0,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Line(
                          '自定义码率',
                          value: formatBitrateMbps(
                            resolvedVideoBitrateKbps(x, i) > 0
                                ? resolvedVideoBitrateKbps(x, i)
                                : ((x['lastBitrateKbps$i'] as int?) ??
                                      videoBitrateDefaultCustomKbps),
                          ),
                          tap: () => _pickCustomBitrate(i),
                        ),
                        Reveal(
                          show: (x['bitrateMode$i'] as int? ?? 0) == 3,
                          child: const Padding(
                            padding: EdgeInsets.only(bottom: 4),
                            child: Hint('当前为画质优先 CQ 模式，将按画质等级编码，固定码率不生效'),
                          ),
                        ),
                      ],
                    ),
                  ),
                  Reveal(
                    show: !owner,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        select('编码格式', 'codec$i', videoCodecOptions),
                        ExpandableSettings(
                          key: PageStorageKey('video-encode-$i'),
                          title: '编码进阶',
                          children: [
                            select(
                              '码率模式',
                              'bitrateMode$i',
                              videoBitrateModeOptions,
                              sheet: true,
                            ),
                            select(
                              '关键帧间隔',
                              'gop$i',
                              videoGopOptions,
                              sheet: true,
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ],
                if (i == 2) toggle('保留音频', 'keepAudio'),
                if (blur) toggle('保留音频', 'blurKeepAudio'),
              ],
            ),
          ],
        ),
      ),
      if (!owner && entries.isNotEmpty)
        FilledButton.icon(
          onPressed: busy || _pickingPage == i ? null : () => start(i),
          icon: const Icon(Icons.play_arrow_rounded),
          label: const Text('开始处理'),
        ),
      if (owner)
        ListenableBuilder(
          listenable: _progressTick,
          builder: (context, _) => _progressPanel(context, i),
        ),
      if (!running && (result['message'] ?? '').isNotEmpty)
        if (resultOutputs.isEmpty)
          Padding(
            padding: const EdgeInsets.all(12),
            child: Text(result['message']),
          )
        else
          Panel(
            key: ValueKey('result-actions-$i'),
            animate: false,
            children: [
              Text(result['message']),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: () => openOutput(resultOutputs),
                      style: OutlinedButton.styleFrom(
                        minimumSize: const Size(0, 42),
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        textStyle: const TextStyle(
                          fontSize: 14,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      icon: const Icon(Icons.open_in_new_rounded, size: 17),
                      label: const Text('打开查看'),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: FilledButton.tonalIcon(
                      onPressed: () => shareOutputs(resultOutputs),
                      style: FilledButton.styleFrom(
                        minimumSize: const Size(0, 42),
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        textStyle: const TextStyle(
                          fontSize: 14,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      icon: const Icon(Icons.share_rounded, size: 17),
                      label: Text(
                        resultOutputs.length > 1
                            ? '分享 (${resultOutputs.length})'
                            : '分享',
                      ),
                    ),
                  ),
                ],
              ),
            ],
          ),
      if (prefs['logs'] == true &&
          !owner &&
          entries.isNotEmpty &&
          (result['message'] ?? '').isEmpty)
        const SizedBox(height: 12),
      if (prefs['logs'] == true)
        ListenableBuilder(
          listenable: _logTick,
          builder: (context, _) => _logPanel(context, i),
        ),
    ];
  }

  Future<void> viewLogs() => guard(() async {
    final text = await api.call('logs');
    if (mounted) {
      detail(
        '运行日志',
        ListView(
          padding: const EdgeInsets.all(16),
          children: [
            Text(
              '版本 ${info['version'] ?? fallbackVersion}',
              style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
            ),
            const SizedBox(height: 8),
            SelectableText(text.isEmpty ? '暂无日志' : text),
          ],
        ),
      );
    }
  });

  void detail(String title, Widget content) {
    Widget page(BuildContext ctx) => Scaffold(
      appBar: AppBar(title: Text(title)),
      body: SafeArea(child: content),
    );
    final ctx = nav.currentContext!;
    Navigator.of(ctx).push<void>(
      MediaQuery.disableAnimationsOf(ctx)
          ? PageRouteBuilder<void>(
              transitionDuration: Duration.zero,
              reverseTransitionDuration: Duration.zero,
              pageBuilder: (ctx, _, _) => page(ctx),
            )
          : MaterialPageRoute<void>(builder: page),
    );
  }

  static const themeChoices = ['跟随系统', '浅色', '深色'];

  void openAppearance() {
    detail(
      '主题和样式',
      StatefulBuilder(
        builder: (context, refresh) {
          void apply(String key, dynamic value) {
            change(key, value);
            // The route lives above the home scaffold. Update its controls too.
            refresh(() {});
          }

          Widget option(String label, String key) => Toggle(
            label,
            value: prefs[key] ?? x[key],
            change: (v) => apply(key, v),
          );
          return Align(
            alignment: Alignment.topCenter,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 640),
              child: ListView(
                padding: const EdgeInsets.fromLTRB(16, 12, 16, 24),
                children: [
                  Panel(
                    children: [
                      Choice(
                        label: '主题',
                        items: themeChoices,
                        index: prefs['theme'] ?? 0,
                        onChanged: (v) => apply('theme', v),
                      ),
                    ],
                  ),
                  Panel(
                    title: '动效与手势',
                    children: [
                      option('界面动画', 'animations'),
                      Toggle(
                        '液态玻璃',
                        value: _showGlass,
                        change: (v) => apply('liquidGlass', v),
                      ),
                      if (_safeGraphics && x['liquidGlass'] == true)
                        const Hint('上次启动异常，本次暂时关闭液态玻璃。可手动重新开启。'),
                      Toggle(
                        '丝滑回弹',
                        value: BounceMotion.of(context),
                        change: MediaQuery.disableAnimationsOf(context)
                            ? null
                            : (v) => apply('sliderBounce', v),
                      ),
                      option('左右滑动切换页面', 'swipePages'),
                    ],
                  ),
                  Panel(
                    children: [
                      option('显示运行日志', 'logs'),
                      option('隐藏问号提示', 'hideHelp'),
                    ],
                  ),
                  Panel(
                    children: [
                      option('处理时削弱界面动效', 'reduceMotionWhileProcessing'),
                    ],
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
  }

  Future<void> backgroundGuide() async {
    final done = x['lockConfirmed'] == true;
    final accepted = await confirm(
      '锁定后台任务',
      '打开系统最近任务界面，找到 ALH Pro。长按应用卡片、点击应用图标或下拉卡片，选择“锁定”或锁形图标。不同品牌的操作方式有所区别。\n\n锁定可减少一键清理对任务的影响，系统仍可能因资源不足结束任务。应用无法读取该状态，请手动确认。若系统没有锁定选项，也可关闭此提醒。',
      done ? '重新显示提醒' : '已了解，不再提示',
    );
    if (accepted && mounted) change('lockConfirmed', !done);
  }

  List<Widget> settings() => [
    IgnorePointer(
      ignoring: locked,
      child: Column(
        children: [
          SupportPanel(
            onSponsor: _sponsor,
            onSave: _saveSponsor,
            onQrViewed: () => unawaited(_snoozeSupport(true)),
          ),
          Reveal(
            show:
                battery == false ||
                notifications == false ||
                x['lockConfirmed'] != true,
            child: Panel(
              title: '后台保活',
              children: [
                if (battery == false)
                  GuideLine(
                    Icons.battery_saver_outlined,
                    '允许后台高耗电',
                    '放宽电池优化限制',
                    () => openPermission('openBattery'),
                  ),
                if (x['lockConfirmed'] != true)
                  GuideLine(
                    Icons.lock_outline_rounded,
                    '后台锁定',
                    '在最近任务中锁定应用',
                    backgroundGuide,
                  ),
                if (notifications == false)
                  GuideLine(
                    Icons.notifications_none_rounded,
                    '开启通知权限',
                    '在通知栏查看处理进度',
                    () => openPermission('openNotifications'),
                  ),
              ],
            ),
          ),
          Panel(
            children: [
              Line(
                '主题和样式',
                value: themeChoices[prefs['theme'] ?? 0],
                tap: openAppearance,
              ),
            ],
          ),
          Panel(
            title: '处理设置',
            children: [
              select(
                '性能模式',
                'gear',
                ['保守', '均衡', '全速'],
                offset: 1,
                help: () => showHelp(nav.currentContext!, performanceHelp),
              ),
              select(
                '推理设备',
                'backend',
                ['自动', 'GPU', 'CPU', 'NPU'],
                help: () => showHelp(nav.currentContext!, backendHelp),
              ),
              if (info['hardware'] case final Map hw) HardwareSummary(hw),
              Reveal(
                show:
                    prefs['backend'] == 3 &&
                    info['hardware']?['npuPending'] != true &&
                    info['hardware']?['npuReady'] == false,
                child: const Padding(
                  padding: EdgeInsets.only(top: 4),
                  child: Hint('当前设备未检测到可用硬件 NPU，处理时将自动回退 GPU/CPU'),
                ),
              ),
              Reveal(
                show: running,
                child: const Padding(
                  padding: EdgeInsets.only(top: 4),
                  child: Hint('性能模式即时生效，推理设备从下一次任务开始生效'),
                ),
              ),
              Line(
                '重置推理测速缓存',
                value: running ? '任务结束后可用' : null,
                tap: running
                    ? null
                    : () => guard(() async {
                        if (await confirm(
                          '重置推理测速缓存',
                          '清除已保存的 NPU / GPU / CPU 测速记录，下次处理时按需重新检测。不会删除模型、设置或已导出文件。',
                          '重置',
                        )) {
                          final res = await api.call('reprobeBackend');
                          if (!mounted) return;
                          if (res is Map && res['hardware'] is Map) {
                            setState(
                              () =>
                                  info = {...info, 'hardware': res['hardware']},
                            );
                            _refreshHardwareWhenReady();
                          }
                          toast('已清除测速缓存，下次处理将重新优选推理设备');
                        }
                      }),
              ),
              toggle('处理时保持亮屏', 'keep'),
              if (x['lockConfirmed'] == true)
                Line('后台运行指南', tap: backgroundGuide),
            ],
          ),
          Panel(
            title: '存储与日志',
            children: [
              Line('缓存占用', value: cache ?? '正在计算…'),
              Line(
                '清理缓存',
                value: running ? '任务结束后可用' : null,
                tap: running
                    ? null
                    : () => guard(() async {
                        if (await confirm(
                          '清理缓存',
                          '将删除临时处理文件和 GPU/NPU 编译缓存，保留原片、相册中的成品、模型和本机诊断日志。下次首次使用 GPU/NPU 时可能稍慢。',
                          '清理',
                        )) {
                          await api.call('clean');
                          await readCache();
                          toast('已清理缓存');
                        }
                      }),
              ),
              Line('查看日志', tap: viewLogs),
              Line(
                '分享日志',
                tap: () => guard(() async {
                  await api.native('shareLog');
                }),
              ),
              Line(
                '导出日志',
                tap: () => guard(() async {
                  if (await api.native('export') != null) toast('日志已保存');
                }),
              ),
            ],
          ),
          Panel(
            title: '关于 ALH Pro',
            trailing: VersionBadge(info['version'] ?? fallbackVersion),
            children: [
              UpdateControls(
                hasUpdate: available != null,
                check: () => available == null
                    ? _checkUpdates(manual: true)
                    : _showUpdate(available),
                muted: x['muteUpdates'] == true,
                onMute: (value) => change('muteUpdates', value),
                checking: _checking && _manualRequested,
              ),
              Line('更新详情', tap: openUpdateDetails),
              if (info['qqGroup'] case final String group)
                Line('官方Q群', value: group, tap: () => showCommunity(group)),
              Line(
                '官方网站',
                value: 'alhpro.cn',
                tap: () => guard(() async {
                  await api.native('website');
                }),
              ),
              Line(
                '查看 GitHub',
                tap: () => guard(() async {
                  await api.native('github');
                }),
              ),
              Line('使用协议与免责声明', tap: () => detail('使用协议', terms(false))),
              Line(
                '开源许可',
                tap: () => showLicensePage(
                  context: nav.currentContext!,
                  applicationName: 'ALH Pro',
                  applicationVersion: info['version'],
                  applicationLegalese: '软件源码采用 GNU GPL 第 3 版（GPL-3.0）',
                ),
              ),
              Line(
                '恢复默认设置',
                value: running ? '任务结束后可用' : null,
                tap: running
                    ? null
                    : () => guard(() async {
                        if (await confirm(
                          '恢复默认设置',
                          '重置处理参数和显示偏好，保留更新提醒选择和已导出的文件。',
                          '重置',
                        )) {
                          save?.cancel();
                          save = null;
                          final v = await api.call('reset', {
                            'muteUpdates': x['muteUpdates'],
                          });
                          if (mounted)
                            setState(() {
                              prefs = v;
                              prefs['engine'] = 0;
                              x = {
                                ...defaults,
                                'muteUpdates': x['muteUpdates'],
                              };
                            });
                          if (mounted && prefs['logs'] == true)
                            await reloadLog();
                        }
                      }),
              ),
            ],
          ),
        ],
      ),
    ),
  ];
}

class _CustomBitrateSheet extends StatefulWidget {
  const _CustomBitrateSheet({required this.initialKbps});
  final int initialKbps;

  @override
  State<_CustomBitrateSheet> createState() => _CustomBitrateSheetState();
}

class _CustomBitrateSheetState extends State<_CustomBitrateSheet> {
  late final TextEditingController _controller;
  late int _currentKbps;
  String? _error;

  @override
  void initState() {
    super.initState();
    _currentKbps = widget.initialKbps.clamp(
      videoBitrateMinKbps,
      videoBitrateMaxKbps,
    );
    _controller = TextEditingController(text: bitrateMbpsText(_currentKbps));
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  static String _sceneLabel(int kbps) {
    final mbps = kbps / 1000.0;
    if (mbps < 5) return '轻量省体积';
    if (mbps < 12) return '日常清晰';
    if (mbps < 30) return '高清高画质';
    if (mbps < 80) return '4K / 高帧率推荐';
    return '极高码率 / 后期母带';
  }

  static String _sizePerMinute(int kbps) {
    // 1 kbps = 1000 bit/s，每分钟字节数 = kbps * 1000 * 60 / 8，换算 MiB（1024^2）
    final mib = (kbps * 7500.0) / (1024.0 * 1024.0);
    if (mib >= 1000) return '约 ${(mib / 1024.0).toStringAsFixed(1)} GB / 分钟';
    if (mib >= 10) return '约 ${mib.round()} MB / 分钟';
    return '约 ${mib.toStringAsFixed(1)} MB / 分钟';
  }

  static int _stepKbps(int kbps, bool increase) {
    final mbps = kbps / 1000.0;
    if (increase) {
      if (mbps < 2) return 500;
      if (mbps < 10) return 1000;
      if (mbps < 50) return 2000;
      return 10000;
    }
    if (mbps <= 2) return 500;
    if (mbps <= 10) return 1000;
    if (mbps <= 50) return 2000;
    return 10000;
  }

  void _applyKbps(int kbps, {bool syncText = true}) {
    final clamped = kbps.clamp(videoBitrateMinKbps, videoBitrateMaxKbps);
    setState(() {
      _currentKbps = clamped;
      _error = null;
      if (syncText) {
        final next = bitrateMbpsText(clamped);
        _controller.value = TextEditingValue(
          text: next,
          selection: TextSelection.collapsed(offset: next.length),
        );
      }
    });
  }

  void _onTextChanged(String raw) {
    final parsed = parseBitrateMbps(raw);
    setState(() {
      if (parsed == null) {
        _error = '请输入 0.5 ~ 250 之间的数值';
      } else {
        _currentKbps = parsed;
        _error = null;
      }
    });
  }

  void _step(bool increase) {
    final delta = _stepKbps(_currentKbps, increase);
    _applyKbps(_currentKbps + (increase ? delta : -delta));
  }

  void _submit() {
    final parsed = parseBitrateMbps(_controller.text);
    if (parsed == null) {
      setState(() => _error = '请输入 0.5 ~ 250 之间的数值');
      return;
    }
    Navigator.pop(context, parsed);
  }

  Widget _stepButton({
    required Key key,
    required IconData icon,
    required String tooltip,
    required VoidCallback? onTap,
  }) {
    final s = Theme.of(context).colorScheme;
    return Tooltip(
      message: tooltip,
      child: Material(
        color: s.surfaceContainerHighest,
        shape: const CircleBorder(),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          key: key,
          onTap: onTap,
          child: SizedBox.square(
            dimension: 44,
            child: Icon(
              icon,
              size: 20,
              color: onTap == null
                  ? s.onSurfaceVariant.withValues(alpha: .35)
                  : s.onSurface,
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final s = Theme.of(context).colorScheme;
    final hasError = _error != null;
    final displayNumber = bitrateMbpsText(_currentKbps);
    final animDuration = motion(context, 180);
    return SafeArea(
      top: false,
      child: Padding(
        padding: EdgeInsets.only(
          bottom: MediaQuery.viewInsetsOf(context).bottom,
        ),
        child: ConstrainedBox(
          constraints: BoxConstraints(
            maxHeight: MediaQuery.sizeOf(context).height * .82,
          ),
          child: ListView(
            shrinkWrap: true,
            padding: const EdgeInsets.fromLTRB(20, 0, 20, 22),
            children: [
              const Padding(
                padding: EdgeInsets.fromLTRB(4, 2, 4, 12),
                child: Heading('自定义目标码率'),
              ),
              DecoratedBox(
                decoration: BoxDecoration(
                  color: s.surfaceContainerHighest.withValues(alpha: .72),
                  borderRadius: BorderRadius.circular(18),
                ),
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 14,
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            FittedBox(
                              fit: BoxFit.scaleDown,
                              alignment: Alignment.centerLeft,
                              child: Row(
                                mainAxisSize: MainAxisSize.min,
                                crossAxisAlignment: CrossAxisAlignment.baseline,
                                textBaseline: TextBaseline.alphabetic,
                                children: [
                                  AnimatedSwitcher(
                                    duration: motion(context, 160),
                                    transitionBuilder: (child, anim) =>
                                        FadeTransition(
                                          opacity: anim,
                                          child: ScaleTransition(
                                            scale: Tween<double>(
                                              begin: .94,
                                              end: 1,
                                            ).animate(anim),
                                            child: child,
                                          ),
                                        ),
                                    child: Text(
                                      displayNumber,
                                      key: ValueKey(displayNumber),
                                      style: const TextStyle(
                                        fontSize: 28,
                                        fontWeight: FontWeight.w800,
                                        letterSpacing: -.8,
                                      ),
                                    ),
                                  ),
                                  const SizedBox(width: 6),
                                  Text(
                                    'Mbps',
                                    style: TextStyle(
                                      fontSize: 13,
                                      fontWeight: FontWeight.w600,
                                      color: s.onSurfaceVariant,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            const SizedBox(height: 3),
                            Text(
                              _sceneLabel(_currentKbps),
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: TextStyle(
                                fontSize: 12.5,
                                color: s.onSurfaceVariant,
                              ),
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(width: 8),
                      DecoratedBox(
                        decoration: BoxDecoration(
                          color: s.surface.withValues(alpha: .9),
                          borderRadius: BorderRadius.circular(999),
                        ),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 11,
                            vertical: 6,
                          ),
                          child: Text(
                            _sizePerMinute(_currentKbps),
                            style: TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w600,
                              color: s.onSurface,
                            ),
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              const SizedBox(height: 14),
              Row(
                children: [
                  _stepButton(
                    key: const ValueKey('custom-bitrate-dec'),
                    icon: Icons.remove_rounded,
                    tooltip: '降低码率',
                    onTap: _currentKbps > videoBitrateMinKbps
                        ? () => _step(false)
                        : null,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: TextField(
                      key: const ValueKey('custom-bitrate-input'),
                      controller: _controller,
                      textAlign: TextAlign.center,
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      textInputAction: TextInputAction.done,
                      style: const TextStyle(
                        fontSize: 17,
                        fontWeight: FontWeight.w700,
                      ),
                      onChanged: _onTextChanged,
                      onSubmitted: (_) => _submit(),
                      decoration: InputDecoration(
                        isDense: true,
                        suffixText: 'Mbps',
                        suffixStyle: TextStyle(
                          fontSize: 13,
                          fontWeight: FontWeight.w500,
                          color: s.onSurfaceVariant,
                        ),
                        filled: true,
                        fillColor: s.surfaceContainerHighest,
                        border: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(14),
                          borderSide: BorderSide.none,
                        ),
                        contentPadding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 11,
                        ),
                      ),
                    ),
                  ),
                  const SizedBox(width: 10),
                  _stepButton(
                    key: const ValueKey('custom-bitrate-inc'),
                    icon: Icons.add_rounded,
                    tooltip: '提高码率',
                    onTap: _currentKbps < videoBitrateMaxKbps
                        ? () => _step(true)
                        : null,
                  ),
                ],
              ),
              Reveal(
                show: hasError,
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(4, 8, 4, 0),
                  child: Text(
                    _error ?? '',
                    style: TextStyle(fontSize: 12.5, color: s.error),
                  ),
                ),
              ),
              const Padding(
                padding: EdgeInsets.fromLTRB(4, 18, 4, 10),
                child: Hint('常用码率'),
              ),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final preset in videoBitratePresets)
                    Builder(
                      builder: (context) {
                        final selected = !hasError && _currentKbps == preset;
                        return Material(
                          color: Colors.transparent,
                          borderRadius: BorderRadius.circular(999),
                          clipBehavior: Clip.antiAlias,
                          child: InkWell(
                            key: ValueKey('bitrate-preset-$preset'),
                            borderRadius: BorderRadius.circular(999),
                            onTap: () => _applyKbps(preset),
                            child: AnimatedContainer(
                              duration: animDuration,
                              curve: settleCurve,
                              padding: const EdgeInsets.symmetric(
                                horizontal: 14,
                                vertical: 8,
                              ),
                              decoration: BoxDecoration(
                                color: selected
                                    ? s.primary
                                    : s.surfaceContainerHighest,
                                borderRadius: BorderRadius.circular(999),
                              ),
                              child: AnimatedDefaultTextStyle(
                                duration: animDuration,
                                curve: settleCurve,
                                style: TextStyle(
                                  fontSize: 13,
                                  fontWeight: selected
                                      ? FontWeight.w700
                                      : FontWeight.w500,
                                  color: selected ? s.onPrimary : s.onSurface,
                                ),
                                child: Text(formatBitrateMbps(preset)),
                              ),
                            ),
                          ),
                        );
                      },
                    ),
                ],
              ),
              const SizedBox(height: 18),
              FilledButton(
                key: const ValueKey('custom-bitrate-apply'),
                onPressed: hasError ? null : _submit,
                child: Text(
                  hasError
                      ? '请输入有效码率'
                      : '应用 ${formatBitrateMbps(_currentKbps)}',
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
