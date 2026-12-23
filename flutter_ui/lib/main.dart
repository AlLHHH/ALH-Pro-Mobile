import 'dart:async';
import 'package:flutter/foundation.dart'
    show LicenseEntryWithLineBreaks, LicenseRegistry;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'engine.dart';
import 'updates.dart';
import 'update_dialog.dart';
import 'launch.dart';
import 'widgets.dart';
import 'dock.dart';
import 'support_panel.dart';
import 'settings_help.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  LicenseRegistry.addLicense(() async* {
    const notices = {
      'ALH Pro 手机版': 'LICENSE',
      '第三方组件与模型': 'THIRD_PARTY_NOTICES.md',
      '4xLSDIRCompactR3': 'CC-BY-4.0.txt',
      'ReLinker': 'ReLinker.txt',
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

class Studio extends StatefulWidget {
  const Studio({
    super.key,
    required this.engine,
    this.fetchRelease = latestRelease,
  });
  final Future<AppRelease?> Function() fetchRelease;
  final Engine engine;
  @override
  State<Studio> createState() => _StudioState();
}

class _StudioState extends State<Studio>
    with SingleTickerProviderStateMixin, WidgetsBindingObserver {
  final nav = GlobalKey<NavigatorState>();
  final messenger = GlobalKey<ScaffoldMessengerState>();
  late final AnimationController skipFade;
  late final arrival = skipFade
      .drive(CurveTween(curve: Curves.easeOutCubic))
      .drive(Tween(begin: .65, end: 1.0));
  final files = List.generate(3, (_) => <MapData>[]);
  MapData prefs = {}, x = {...defaults}, info = {}, job = {};
  int tab = 0;
  String? failure, cache;
  Timer? timer, save;
  bool locked = false, paused = false, reading = false;
  bool? screenOn;
  int? approvalId;
  DialogRoute<bool>? approvalRoute;
  bool? battery, notifications;
  int statusToken = 0;
  bool get running => job['busy'] == true;
  final lastJobs = List.generate(3, (_) => <String, dynamic>{});
  bool processing(int page) => running && job['page'] == page;
  bool get busy => running || locked;
  void acceptStatus(MapData state) {
    final owner = state['page'];
    if (owner is int && owner >= 0 && owner < lastJobs.length)
      lastJobs[owner] = state;
    job = state;
  }

  bool get agreement => info['agreement'] == true;
  Engine get api => widget.engine;

  @override
  void initState() {
    super.initState();
    skipFade = AnimationController(
      vsync: this,
      value: 1,
      duration: const Duration(milliseconds: 205),
    );
    WidgetsBinding.instance.addObserver(this);
    init();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    timer?.cancel();
    save?.cancel();
    skipFade.dispose();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    paused = state != AppLifecycleState.resumed;
    if (paused) {
      timer?.cancel();
      flush();
    } else {
      if (running) poll();
      if (tab == 3) readBackground();
      if (info['showChanges'] == true) _queueStartupCheck();
    }
  }

  Future<void> init() async {
    try {
      final value = await api.call('init');
      if (!mounted) return;
      setState(() {
        failure = null;
        info = value;
        prefs = info['prefs'];
        acceptStatus(MapData.from(info['status']));
        x = readOptions(info['extra']);
        if (running && job['page'] is int)
          tab = (job['page'] as int).clamp(0, 2);
      });
      _queueStartupCheck();
      if (running) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) poll();
        });
      }
      if (tab == 3) {
        readCache();
        readBackground();
      }
    } catch (e) {
      if (mounted) setState(() => failure = errorText(e));
    }
  }

  bool _checking = false, _manualRequested = false;

  AppRelease? available;
  bool _showingChanges = false;
  void _queueStartupCheck() {
    if (agreement || running || _showingChanges) return;
    WidgetsBinding.instance.addPostFrameCallback((_) async {
      if (!mounted || paused || agreement || running || _showingChanges) return;
      if (info['showChanges'] == true && nav.currentState != null) {
        _showingChanges = true;
        try {
          await nav.currentState!.push(
            DialogRoute<void>(
              context: nav.currentState!.context,
              builder: (_) => ChangesDialog(version: info['version']),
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
      if (mounted && x['muteUpdates'] != true) unawaited(_checkUpdates());
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  Future<void> _checkUpdates({bool manual = false}) async {
    final current = info['version'];
    if (current is! String ||
        agreement ||
        locked ||
        (running && !manual) ||
        paused ||
        (!manual && x['muteUpdates'] == true))
      return;
    if (_checking) {
      if (manual) setState(() => _manualRequested = true);
      return;
    }
    setState(() {
      _checking = true;
      _manualRequested = manual;
    });
    AppRelease? release;
    bool newer = false;
    try {
      release = await widget.fetchRelease();
      newer = release?.newerThan(current) ?? false;
    } catch (_) {
      // An offline launch must never block local processing.
      release = null;
    }
    if (!mounted) return;
    final requested = _manualRequested;
    setState(() {
      if (release != null) available = newer ? release : null;
      _checking = false;
      _manualRequested = false;
    });
    final navigator = nav.currentState;
    if (paused ||
        locked ||
        (running && !requested) ||
        agreement ||
        navigator == null ||
        navigator.canPop())
      return;
    if (!requested && (x['muteUpdates'] == true || !newer)) return;
    if (release != null && !newer) {
      toast('当前已是最新版本 $current');
      return;
    }
    await _showUpdate(release);
  }

  Future<void> _showUpdate(AppRelease? release) async {
    final navigator = nav.currentState;
    if (navigator == null || navigator.canPop()) return;
    final current = info['version'] as String;
    final url = await navigator.push(
      DialogRoute<String>(
        context: navigator.context,
        animationStyle: motionStyle(navigator.context),
        builder: (_) => UpdateDialog(current: current, release: release),
      ),
    );
    if (url != null && mounted) {
      try {
        await api.native('openUpdate', url);
      } catch (e) {
        toast(e);
      }
    }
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
      if (mounted) setState(() => locked = false);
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
        FilledButton(
          onPressed: () => Navigator.pop(c, true),
          child: Text(label),
        ),
      ],
    ),
  );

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
    final route = confirmation('确认超分尺寸', question, '按此尺寸处理');
    approvalRoute = route;
    try {
      final answer = await nav.currentState!.push(route);
      if (!mounted || approvalRoute != route) return;
      approvalRoute = null;
      await api.call('answer', {'id': id, 'accepted': answer ?? false});
    } catch (e) {
      if (mounted && approvalId == id) {
        approvalId = null;
        approvalRoute = null;
        toast(e);
      }
    }
  }

  Future<void> reloadLog() async {
    final state = await api.call('status');
    if (mounted &&
        !running &&
        prefs['logs'] == true &&
        state is Map &&
        state['busy'] == false) {
      setState(() => acceptStatus({...job, ...MapData.from(state)}));
    }
  }

  void change(String key, dynamic value, {bool rebuild = true}) {
    if (locked) return;
    final isExtra = defaults.containsKey(key);
    void update() {
      if (isExtra) {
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
    if (isExtra) {
      save?.cancel();
      save = Timer(const Duration(milliseconds: 240), flush);
      if (running ||
          key == 'animations' ||
          key == 'liquidGlass' ||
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

  Future<void> readCache() async {
    try {
      final v = await api.call('cache');
      if (mounted) setState(() => cache = v);
    } catch (e) {
      toast(e);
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
    if (x['animations'] == false ||
        MediaQuery.maybeDisableAnimationsOf(nav.currentContext!) == true) {
      skipFade.value = 1;
    } else {
      skipFade.forward(from: 0);
    }
    if (i == 3) {
      unawaited(readCache());
      unawaited(readBackground());
    }
  }

  Future<void> pick(int i) => guard(() async {
    if (processing(i)) return;
    final list = await api.native('pick', i == 0);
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
  });
  Future<void> start(int i) => guard(() async {
    if (files[i].isEmpty || running) return;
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
      final state = await api.call('status');
      if (!mounted || paused) return;
      if (job['page'] != state['page'] ||
          job['busy'] != state['busy'] ||
          job['pct'] != state['pct'] ||
          job['message'] != state['message'] ||
          job['log'] != state['log'] ||
          job['paused'] != state['paused'] ||
          job['approvalId'] != state['approvalId'] ||
          job['pending'] != state['pending']) {
        setState(() => acceptStatus(MapData.from(state)));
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
      if (!running) {
        if (tab == 3) readCache();
        if (tab == job['page'] &&
            !locked &&
            nav.currentState?.canPop() == false) {
          await confirm('处理结果', job['message'], '知道了', dismiss: false);
        } else {
          toast(job['message'] ?? '处理结束');
        }
        if (mounted && info['showChanges'] == true) _queueStartupCheck();
      }
    } catch (e) {
      toast(e);
    } finally {
      reading = false;
      if (mounted && running && !paused)
        timer = Timer(const Duration(milliseconds: 420), poll);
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
    );
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      navigatorKey: nav,
      scaffoldMessengerKey: messenger,
      debugShowCheckedModeBanner: false,
      locale: const Locale('zh', 'CN'),
      supportedLocales: const [Locale('zh', 'CN')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      theme: lightTheme,
      darkTheme: darkTheme,
      themeMode: ThemeMode.values[prefs['theme'] ?? 0],
      themeAnimationDuration:
          x['animations'] == false ||
              MediaQuery.maybeDisableAnimationsOf(context) == true
          ? Duration.zero
          : const Duration(milliseconds: 240),
      builder: (ctx, child) {
        final media = MediaQuery.of(ctx);
        return MediaQuery(
          data: media.copyWith(
            disableAnimations:
                media.disableAnimations || x['animations'] == false,
          ),
          child: child!,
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
                          ? const SizedBox.expand()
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
      const Padding(
        padding: EdgeInsets.fromLTRB(20, 10, 20, 12),
        child: Brand(),
      ),
      Expanded(
        child: Stack(
          fit: StackFit.expand,
          children: [
            // Tabs change via the dock. Keep the page free for list and slider gestures.
            FadeTransition(
              opacity: arrival,
              child: KeyedSubtree(
                key: const ValueKey('active-page'),
                child: _activePage(tab),
              ),
            ),
            // Fade only the last few pixels of the scrolling page. The gesture
            // inset stays clear, and content behind the floating dock can scroll.
            Positioned(
              left: 0,
              right: 0,
              bottom: 0,
              height: 92,
              child: IgnorePointer(
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    gradient: LinearGradient(
                      begin: Alignment.topCenter,
                      end: Alignment.bottomCenter,
                      stops: const [0, .44, .90, 1],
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
              left: 22,
              right: 22,
              bottom: 12,
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 420),
                  child: Dock(
                    selected: tab,
                    onSelect: go,
                    glass: x['liquidGlass'] == true,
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
      if (running && i < 3 && !processing(i))
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: otherTaskNotice(i),
        ),
      Expanded(
        child: ListView(
          key: PageStorageKey('page-$i'),
          primary: false,
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 102),
          children: [if (i < 3) ...task(i) else ...settings()],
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
        const Hint('开启后会连接 GitHub 查询版本。关闭不影响本地处理，可随时在设置中更改。'),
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
    bool sheet = false,
    VoidCallback? help,
  }) => Choice(
    key: ValueKey(key),
    onHelp: help,
    label: label,
    items: options,
    index: ((prefs[key] ?? x[key]) as int) - offset,
    sheet: sheet,
    onChanged: (v) => change(key, v + offset),
  );
  Widget toggle(String label, String key) =>
      Toggle(label, value: prefs[key] ?? x[key], change: (v) => change(key, v));
  Widget slider(
    String label,
    String key,
    double min,
    double max,
    int steps, {
    int places = 0,
  }) => Adjustment(
    key: ValueKey(key),
    suffix: key == 'sourceMixPercent' ? '%' : '',
    label: label,
    v: (x[key] as num).toDouble(),
    min: min,
    max: max,
    steps: steps,
    places: places,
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

  List<Widget> task(int i) {
    final image = i == 0, interp = i == 1;
    const ratios = [4, 3, 5]; // Stored mode values, with 50% as the default.
    final repair = prefs['repair'] as int? ?? 0;
    final fixedRepair = ratios.contains(repair);
    final entries = files[i];
    final owner = processing(i);
    final other = running && !owner;
    final result = lastJobs[i];
    return [
      ImportPanel(
        engine: api,
        image: image,
        files: entries,
        locked: locked || owner,
        add: () => pick(i),
        remove: (j) => setState(() => entries.removeAt(j)),
        clear: () => setState(entries.clear),
      ),
      IgnorePointer(
        ignoring: locked || owner,
        child: Column(
          children: [
            Panel(
              title: titles[i],
              children: [
                select(interp ? '补帧倍率' : '放大倍率', 'scale$i', ['2×', '3×', '4×']),
                if (image) ...[
                  select('超分模型', 'photoModel', ['通用', '动漫', '细节', '高清']),
                  Choice(
                    label: '模糊图智能修复',
                    items: const ['自动', '固定缩放', '关'],
                    index: fixedRepair
                        ? 1
                        : prefs['repair'] == 2
                        ? 2
                        : 0,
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
                  if (info['alh'])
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
                ] else ...[
                  select('超分模型', 'videoModel', ['通用', '动漫']),
                  slider('原片混合', 'sourceMixPercent', 0, 75, 75),
                ],
              ],
            ),
            if (interp)
              Panel(
                title: '去重复帧',
                trailing: Switch(
                  value: x['dedup'],
                  onChanged: (v) => change('dedup', v),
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
                                select('检测策略', 'smart', ['均衡', '激进', '保守']),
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
                  ExpansionTile(
                    key: const PageStorageKey('photo-enhance'),
                    expansionAnimationStyle: AnimationStyle(
                      curve: settleCurve,
                      reverseCurve: const Cubic(.3, 0, .4, 1),
                      duration: motion(nav.currentContext!, 380),
                      reverseDuration: motion(nav.currentContext!, 295),
                    ),
                    tilePadding: EdgeInsets.zero,
                    clipBehavior: Clip.antiAlias,
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(14),
                    ),
                    collapsedShape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(14),
                    ),
                    title: const Text(
                      '画面增强',
                      style: TextStyle(fontWeight: FontWeight.w600),
                    ),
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
            Panel(
              children: [
                if (image)
                  select('输出格式', 'jpeg', ['PNG', 'JPG'])
                else
                  select('导出质量', 'export$i', ['低', '中', '高', '极高']),
              ],
            ),
          ],
        ),
      ),
      if (!owner && entries.isNotEmpty)
        FilledButton.icon(
          onPressed: busy ? null : () => start(i),
          icon: const Icon(Icons.play_arrow_rounded),
          label: const Text('开始处理'),
        ),
      if (owner)
        Panel(
          key: ValueKey('active-job-$i'),
          title: titles[i],
          children: [
            Text(job['message'] ?? ''),
            const SizedBox(height: 10),
            LinearProgressIndicator(
              value: job['pct'] == 0 ? null : (job['pct'] as num) / 100,
              borderRadius: BorderRadius.circular(6),
            ),
            const SizedBox(height: 14),
            Row(
              children: [
                Expanded(
                  child: OutlinedButton(
                    onPressed: () => guard(() async {
                      final state = await api.call('pause', !job['paused']);
                      if (mounted && running && state['busy'] == true) {
                        setState(() => acceptStatus(MapData.from(state)));
                      }
                    }),
                    child: Text(job['paused'] ? '继续' : '暂停'),
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: FilledButton(
                    onPressed: () => guard(() async {
                      await api.call('cancel');
                    }),
                    child: const Text('停止'),
                  ),
                ),
              ],
            ),
          ],
        ),
      if (!running && (result['message'] ?? '').isNotEmpty)
        Padding(
          padding: const EdgeInsets.all(12),
          child: Text(result['message']),
        ),
      if (!other && prefs['logs'] && (result['log'] ?? '').isNotEmpty)
        Padding(
          padding: const EdgeInsets.only(top: 12),
          child: Panel(
            key: ValueKey('run-log-$i'),
            animate: false,
            title: '运行日志',
            children: [
              SelectableText(
                result['log'],
                style: const TextStyle(fontSize: 12, height: 1.55),
              ),
            ],
          ),
        ),
    ];
  }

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
            title: '主题和样式',
            children: [
              select('主题', 'theme', ['跟随系统', '浅色', '深色']),
              toggle('界面动画', 'animations'),
              toggle('液态玻璃', 'liquidGlass'),
              toggle('显示运行日志', 'logs'),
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
              select('推理设备', 'backend', ['自动', 'GPU', 'CPU']),
              if (running) const Hint('性能模式即时生效，推理设备从下一次任务开始生效'),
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
                          '将删除临时处理文件，保留原片、相册中的成品和本机诊断日志。',
                          '清理',
                        )) {
                          await api.call('clean');
                          await readCache();
                          toast('已清理缓存');
                        }
                      }),
              ),
              Line(
                '查看日志',
                tap: () => guard(() async {
                  final text = await api.call('logs');
                  if (mounted)
                    detail(
                      '运行日志',
                      ListView(
                        padding: const EdgeInsets.all(16),
                        children: [
                          SelectableText(text.isEmpty ? '暂无日志' : text),
                        ],
                      ),
                    );
                }),
              ),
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
          SupportPanel(
            onSponsor: () => guard(() async {
              await api.native('sponsor');
            }),
            onSave: () => guard(() async {
              if (await api.native('saveSponsor') == true) toast('赞赏码已保存到相册');
            }),
          ),
          Panel(
            title: '关于 ALH Pro',
            trailing: VersionBadge(info['version'] ?? '1.0.1'),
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
              if (info['qqGroup'] case final String group)
                Line('官方Q群', value: group, tap: () => showCommunity(group)),
              Line(
                '官方网站',
                value: 'alhpro.cn',
                tap: () => guard(() async {
                  await api.native('website');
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
