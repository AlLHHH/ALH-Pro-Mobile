import 'dart:async';
import 'dart:convert';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/main.dart';
import 'package:alh_mobile/updates.dart';
import 'package:alh_mobile/update_dialog.dart';
import 'package:flutter/material.dart';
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
  bool first = false, muted = false;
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
      };
    }
    if (action == 'accept') first = false;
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
