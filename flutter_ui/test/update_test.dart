import 'dart:async';
import 'dart:convert';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/updates.dart';
import 'package:alh_mobile/update_dialog.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'navigation_test.dart' show Device;

MapData asset(String tag, [String name = 'ALH-Pro-Mobile.apk']) => {
  'name': name,
  'size': 90000000,
  'state': 'uploaded',
  'browser_download_url': '$releasesUrl/download/$tag/$name',
  'digest': 'sha256:${'a' * 64}',
};

AppRelease stable(String tag) => AppRelease.parse({
  'tag_name': tag,
  'assets': [asset(tag)],
})!;

class UpdateDevice extends Device {
  bool first = false, muted = false, saveFailed = false, showChanges = false;
  List<List<Object>> terms = [];
  String? opened;
  int requests = 0;
  AppRelease? release = stable('v1.1.0');
  Completer<AppRelease?>? pending;

  Future<AppRelease?> fetch() async {
    requests++;
    if (pending != null) return pending!.future;
    if (release == null) throw TimeoutException('offline');
    return release;
  }

  @override
  Future<dynamic> call(String action, [Object? data]) async {
    if (action == 'init') {
      return <String, dynamic>{
        ...await super.call(action),
        'version': '1.0.0',
        'extra': jsonEncode({'muteUpdates': muted}),
        'agreement': first,
        'showChanges': showChanges,
        'terms': terms,
        'qqGroup': '767832870',
      };
    }
    if (action == 'changesSeen') {
      showChanges = false;
      return true;
    }
    if (action == 'accept') {
      if (saveFailed) return false;
      first = false;
      muted = (data as MapData)['muteUpdates'] as bool;
    }
    if (action == 'reset') {
      muted = (data as MapData)['muteUpdates'] as bool;
      return prefs;
    }
    if (action == 'settings' && (data as MapData)['extra'] != null) {
      muted = data['extra']['muteUpdates'];
    }
    return super.call(action, data);
  }

  @override
  Future<dynamic> native(String action, [Object? data]) async {
    if (action == 'openUpdate') opened = data as String;
    return super.native(action, data);
  }
}

Future<void> launch(WidgetTester t, UpdateDevice d) async {
  t.view.physicalSize = const Size(360, 780);
  t.view.devicePixelRatio = 1;
  addTearDown(t.view.resetPhysicalSize);
  addTearDown(t.view.resetDevicePixelRatio);
  await t.pumpWidget(Studio(engine: d, fetchRelease: d.fetch));
  await t.pumpAndSettle();
}

Future<void> tap(WidgetTester t, String label) async {
  final target = find.text(label).last;
  await t.ensureVisible(target);
  await t.pumpAndSettle();
  await t.tap(target);
  await t.pumpAndSettle();
}

void main() {
  testWidgets(
    'local release notes only appear after consent and once, even offline',
    (t) async {
      final d = UpdateDevice()
        ..first = true
        ..muted = true
        ..showChanges = true;
      await launch(t, d);
      expect(find.byType(ChangesDialog), findsNothing);
      await tap(t, '我已阅读并同意');
      expect(find.byType(ChangesDialog), findsOneWidget);
      expect(d.showChanges, isTrue);
      await tap(t, '知道了');
      expect(d.showChanges, isFalse);
      expect(d.requests, 0);
      await t.pumpWidget(const SizedBox.shrink());
      await launch(t, d);
      expect(find.byType(ChangesDialog), findsNothing);
      expect(d.requests, 0);
    },
  );

  testWidgets(
    'available badge reopens cached release without another request',
    (t) async {
      final d = UpdateDevice();
      await launch(t, d);
      expect(find.text('发现新版本 1.1.0'), findsOneWidget);
      await t.binding.handlePopRoute();
      await t.pumpAndSettle();
      await tap(t, '设置');
      await tap(t, '有新版本');
      expect(find.text('发现新版本 1.1.0'), findsOneWidget);
      expect(d.requests, 1);
      await tap(t, 'GitHub 直连');
      expect(d.opened, d.release!.apk);
    },
  );

  testWidgets('log actions go directly to the system without extra dialogs', (
    t,
  ) async {
    final d = UpdateDevice()..muted = true;
    await launch(t, d);
    await tap(t, '设置');
    await t.drag(
      find.byKey(const PageStorageKey('page-3')),
      const Offset(0, -880),
    );
    await t.pumpAndSettle();
    for (final action in {'分享日志': 'shareLog', '导出日志': 'export'}.entries) {
      await tap(t, action.key);
      expect(find.byType(AlertDialog), findsNothing);
      expect(d.calls.where((v) => v == action.value), hasLength(1));
    }
  });

  testWidgets(
    'community QR and clipboard share the official free group number',
    (t) async {
      final messenger =
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
      String? copied;
      messenger.setMockMethodCallHandler(SystemChannels.platform, (call) async {
        if (call.method == 'Clipboard.setData') copied = call.arguments['text'];
        return null;
      });
      addTearDown(
        () => messenger.setMockMethodCallHandler(SystemChannels.platform, null),
      );
      final d = UpdateDevice()..muted = true;
      await launch(t, d);
      await tap(t, '设置');
      await t.drag(
        find.byKey(const PageStorageKey('page-3')),
        const Offset(0, -1800),
      );
      await t.pumpAndSettle();
      expect(find.text('767832870'), findsOneWidget);
      expect(find.text('官方网站'), findsOneWidget);
      await tap(t, '官方Q群');
      expect(
        find.descendant(
          of: find.byType(AlertDialog),
          matching: find.text('官方Q群'),
        ),
        findsOneWidget,
      );
      expect(
        find.byWidgetPredicate(
          (w) =>
              w is Image &&
              w.image is AssetImage &&
              (w.image as AssetImage).assetName == 'assets/qrcode_qq.png',
        ),
        findsOneWidget,
      );
      expect(find.textContaining('请勿在群内'), findsNothing);
      expect(find.textContaining('完整日志'), findsNothing);
      expect(copied, isNull);
      await tap(t, '复制群号');
      expect(copied, '767832870');
      expect(d.requests, 0);
      expect(find.text('复制群号'), findsNothing);
    },
  );

  testWidgets('version and update actions fit smaller screens and large text', (
    t,
  ) async {
    for (final brightness in Brightness.values) {
      for (final scale in [1.0, 1.5, 2.0]) {
        await t.pumpWidget(
          MaterialApp(
            theme: ThemeData(brightness: brightness),
            home: Scaffold(
              body: Center(
                child: SizedBox(
                  width: 256,
                  child: MediaQuery(
                    data: MediaQueryData(textScaler: TextScaler.linear(scale)),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const VersionBadge('1.0.0'),
                        UpdateControls(
                          check: () {},
                          muted: true,
                          onMute: (_) {},
                          checking: scale == 1.5,
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        );
        await t.pump(const Duration(milliseconds: 400));
        expect(t.takeException(), isNull);
        expect(find.byType(Switch), findsOneWidget);
      }
    }
  });
  test(
    'API quota fallback only accepts the official stable release redirect',
    () {
      expect(
        AppRelease.fromLatestRedirect('$releasesUrl/tag/v1.3.0').version,
        '1.3.0',
      );
      for (final invalid in [
        null,
        'https://example.org/tag/v2.0.0',
        '$releasesUrl/tag/v3.0.0-rc',
        '$releasesUrl/tag/v1.0.1/path',
        '$releasesUrl/tag/v2.0.0?url=other',
      ]) {
        expect(
          () => AppRelease.fromLatestRedirect(invalid),
          throwsFormatException,
        );
      }
    },
  );
  test(
    'stable numeric versions only, ignore drafts, previews and malformed tags',
    () {
      expect(stable('v1.10.0').newerThan('1.9.99'), isTrue);
      expect(stable('1.0.0').newerThan('1.0.0'), isFalse);
      expect(stable('v1.0.9').newerThan('2.0.0'), isFalse);
      for (final tag in ['v1.1.0-beta', '../1.2.3', '1.0.2?x', '1.3']) {
        expect(AppRelease.parse({'tag_name': tag}), isNull);
      }
      for (final flag in ['draft', 'prerelease']) {
        expect(AppRelease.parse({'tag_name': 'v2.0.0', flag: true}), isNull);
      }
    },
  );

  test(
    'only accept an uploaded APK belonging to the release and prefer canonical name',
    () {
      const tag = 'v2.0.0';
      final alternate = asset(tag, 'ALH-Pro-Mobile-2.0.0.apk');
      for (final bad in [
        asset('v1.0.0'),
        asset(tag, 'other.apk'),
        asset(tag)..['size'] = 0,
        asset(tag)..['state'] = 'starter',
        asset(tag)
          ..['browser_download_url'] = 'https://example.org/ALH-Pro-Mobile.apk',
      ]) {
        final r = AppRelease.parse({
          'tag_name': tag,
          'assets': [bad],
        })!;
        expect(r.apk, isNull);
        expect(r.mirror, isNull);
        expect(r.page, '$releasesUrl/tag/$tag');
      }
      final r = AppRelease.parse({
        'tag_name': tag,
        'assets': [alternate, asset(tag)],
      })!;
      expect(r.apk, asset(tag)['browser_download_url']);
      expect(r.sha256, 'a' * 64);
      expect(r.mirror, 'https://gh-proxy.com/${r.apk}');
    },
  );

  testWidgets(
    'declining startup traffic still permits offline use across reset and restart',
    (t) async {
      final d = UpdateDevice()
        ..first = true
        ..terms = [
          ['一、请先备份原件', '重要风险', true],
          ['二、说明', '普通条款', false],
        ];
      await launch(t, d);
      expect(find.text('重要风险'), findsOneWidget);
      expect(
        t.widget<Text>(find.text('重要风险')).style?.fontWeight,
        FontWeight.w600,
      );
      expect(t.widget<Text>(find.text('普通条款')).style?.fontWeight, isNull);
      await tap(t, '启动时自动检查更新');
      expect(d.requests, 0);
      expect(d.muted, isFalse);
      await tap(t, '我已阅读并同意');
      expect(d.first, isFalse);
      expect(d.muted, isTrue);
      expect(d.requests, 0);
      await tap(t, '设置');
      final area = find.byKey(const PageStorageKey('page-3'));
      await t.drag(area, const Offset(0, -1850));
      await t.pumpAndSettle();
      await tap(t, '恢复默认设置');
      await tap(t, '重置');
      expect(d.muted, isTrue);
      await t.pumpWidget(const SizedBox.shrink());
      await launch(t, d);
      expect(d.requests, 0);
      expect(find.text('我已阅读并同意'), findsNothing);
      await tap(t, '设置');
      await t.drag(area, const Offset(0, -1850));
      await t.pumpAndSettle();
      await tap(t, '使用协议与免责声明');
      expect(find.text('重要风险'), findsOneWidget);
      expect(find.text('启动时自动检查更新'), findsNothing);
      expect(find.text('我已阅读并同意'), findsNothing);
    },
  );
  testWidgets(
    'failed acceptance cannot unlock processing or trigger network traffic',
    (t) async {
      final d = UpdateDevice()
        ..first = true
        ..muted = true
        ..saveFailed = true;
      await launch(t, d);
      expect(t.widget<Switch>(find.byType(Switch)).value, isFalse);
      await tap(t, '我已阅读并同意');
      expect(find.text('不同意，退出'), findsOneWidget);
      expect(find.text('选择图片'), findsNothing);
      expect(d.requests, 0);
      d.saveFailed = false;
      await tap(t, '我已阅读并同意');
      expect(d.requests, 0);
      expect(d.muted, isTrue);
    },
  );

  testWidgets('wait for consent, notify once, open only the selected mirror', (
    t,
  ) async {
    final d = UpdateDevice()..first = true;
    await launch(t, d);
    expect(d.requests, 0);
    await tap(t, '我已阅读并同意');
    expect(d.requests, 1);
    expect(d.opened, isNull);
    expect(find.text('发现新版本 1.1.0'), findsOneWidget);
    await tap(t, '镜像下载');
    expect(d.opened, d.release!.mirror);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pumpAndSettle();
    expect(d.requests, 1);
  });

  testWidgets('mute persists across relaunch and still allows manual checks', (
    t,
  ) async {
    final d = UpdateDevice()..release = stable('v1.0.0');
    await launch(t, d);
    expect(d.requests, 1);
    expect(find.byType(AlertDialog), findsNothing);
    await tap(t, '设置');
    await tap(t, '不再提示更新');
    expect(
      t.getCenter(find.text('检查更新')).dy,
      closeTo(t.getCenter(find.text('不再提示更新')).dy, 2),
    );
    expect(d.muted, isTrue);
    await t.pumpWidget(const SizedBox.shrink());
    d.release = stable('v2.0.0');
    await launch(t, d);
    expect(d.requests, 1);
    await tap(t, '设置');
    await tap(t, '检查更新');
    expect(d.requests, 2);
    await tap(t, 'GitHub 直连');
    expect(d.opened, d.release!.apk);
    await tap(t, '不再提示更新');
    expect(d.muted, isFalse);
  });

  testWidgets(
    'offline launches quietly, manual checks offer the release page',
    (t) async {
      final d = UpdateDevice()..release = null;
      await launch(t, d);
      expect(find.byType(AlertDialog), findsNothing);
      await tap(t, '设置');
      await tap(t, '检查更新');
      await tap(t, '查看发布页');
      expect(d.opened, releasesUrl);
    },
  );

  testWidgets(
    'changing the preference while a request runs suppresses its notice',
    (t) async {
      final d = UpdateDevice()..pending = Completer<AppRelease?>();
      await launch(t, d);
      await tap(t, '设置');
      await tap(t, '不再提示更新');
      d.pending!.complete(d.release);
      await t.pumpAndSettle();
      expect(find.byType(AlertDialog), findsNothing);
    },
  );
}
