import 'dart:async';
import 'dart:convert';
import 'dart:ui' as ui;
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
  bool processing = false;
  MapData get task => {
    'busy': processing,
    'page': 2,
    'paused': false,
    'pct': 26,
    'message': '正在超分',
    'log': '',
    'pending': '',
  };
  bool first = false, muted = false, saveFailed = false, showChanges = false;
  List<List<Object>> terms = [];
  String? opened, saved;
  String version = '1.0.0';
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
    if (action == 'start') {
      processing = true;
      return task;
    }
    if (action == 'status') return task;
    if (action == 'init') {
      return <String, dynamic>{
        ...await super.call(action),
        'version': version,
        'status': task,
        'announcement': saved,
        'extra': jsonEncode({'muteUpdates': muted}),
        'agreement': first,
        'showChanges': showChanges,
        'terms': terms,
        'qqGroup': '767832870',
      };
    }
    if (action == 'cacheAnnouncement') {
      saved = jsonEncode(data);
      return true;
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
  AppRelease note(String tag, String body) => AppRelease.parse({
    'tag_name': tag,
    'assets': [asset(tag)],
    'body': body,
  })!;
  test(
    'installation block is omitted from API, cached and feed announcements only',
    () {
      const text =
          '## 修复\n- 修复安装时闪退\n## 安装\n请下载下方的 ALH-Pro-Mobile.apk\n'
          '### 兼容\n签名轮换\n安装包 SHA-256 为 0e6b\n## 说明\n保留后续公告';
      const expected = '## 修复\n• 修复安装时闪退\n## 说明\n保留后续公告';
      final release = note('v1.0.1', text);
      expect(release.notes, expected);
      expect(release.apk, isNotNull);
      expect(release.sha256, 'a' * 64);
      expect(
        AppRelease.fromCache(
          jsonEncode({'tag_name': 'v1.0.1', 'body': text}),
        )!.notes,
        expected,
      );
      expect(note('v1.0.1', '优化性能\n安装\n请下载下方的 APK').notes, '优化性能');
      expect(note('v1.0.1', '## 安装时的修复\n- 安装包无法打开').notes, contains('安装包无法打开'));
      expect(note('v1.0.1', '## 安装\n请下载').notes, isEmpty);
      final feed =
          '<feed><entry><link href="${release.page}"/><content type="html">'
          '&lt;p&gt;优化性能&lt;/p&gt;&lt;h2&gt;安装&lt;/h2&gt;&lt;p&gt;证书说明&lt;/p&gt;'
          '&lt;h2&gt;已知问题&lt;/h2&gt;&lt;p&gt;保留&lt;/p&gt;</content></entry></feed>';
      expect(notesFromFeed(feed, release), '优化性能\n## 已知问题\n保留');
    },
  );
  test('GitHub announcements use stable metadata and readable content', () {
    final a = note(
      'v2.1.0',
      '## ALH Pro 手机版 2.1.0\r\n- **优化**预览\r\n- [详情](https://example.com/x)\n<img src="x"/>',
    );
    expect(a.notes, '• 优化预览\n• 详情');
    expect(note('v2.1.0', 'a' * 13000).notes.length, lessThan(12100));
    expect(AppRelease.fromCache('bad'), isNull);
    expect(
      AppRelease.fromCache('{"tag_name":"v1.2.3-beta","body":"test"}'),
      isNull,
    );
    final cached = AppRelease.fromCache(
      jsonEncode({
        'tag_name': a.tag,
        'assets': [asset(a.tag)],
        'body': a.notes,
      }),
    )!;
    expect(cached.notes, a.notes);
    expect(cached.apk, isNull);
    expect(cached.sha256, isNull);
    expect(
      AppRelease.parse({'tag_name': 'v1.0.1', 'body': 42})!.notes,
      isEmpty,
    );
  });
  testWidgets(
    'announcement titles remove Markdown and local records stay version-specific',
    (t) async {
      const content = '## 优化体验\n• 更流畅';
      expect(previewText(content), '优化体验\n更流畅');
      expect(previewText('· 导出 · 更清晰'), '导出  更清晰');
      await t.pumpWidget(
        const MaterialApp(home: Scaffold(body: AnnouncementText(content))),
      );
      expect(find.textContaining('##', findRichText: true), findsNothing);
      expect(find.textContaining('优化体验', findRichText: true), findsWidgets);
      expect(installedNotes('1.0.1'), isNot(contains('超高清')));
      expect(installedNotes('1.0.2'), contains('超高清'));
      expect(installedNotes('1.0.2'), contains('ALH Frame 升级到 5.1'));
      expect(installedNotes('1.1.1'), contains('原生 2× 模型'));
      expect(installedNotes('1.1.2'), contains('NomosUni SPAN'));
      expect(installedNotes('1.1.2'), contains('隐藏问号提示'));
      expect(installedNotes('1.1.3'), contains('NPU 硬件推理'));
      expect(installedNotes('1.1.3'), contains('液态玻璃 V2'));
      expect(installedNotes('1.1.3'), contains('sleepMs'));
      expect(installedNotes('1.1.4'), contains('降噪修复'));
      expect(stable('v1.2.1').newerThan('1.2.0'), isTrue);
      expect(installedNotes('1.2.1'), contains('设置页兼容性'));
      expect(stable('v1.1.4').newerThan('1.1.3'), isTrue);
      expect(stable('v1.1.4').newerThan('1.1.4'), isFalse);
      expect(installedNotes('2.0.0'), isNot(contains('超高清')));
    },
  );
  testWidgets(
    '1.1.0 shows its local notes once and ignores older GitHub releases',
    (t) async {
      final d = UpdateDevice()
        ..version = '1.1.0'
        ..showChanges = true
        ..release = stable('v1.0.1');
      await launch(t, d);
      expect(find.text('更新详情  1.1.0'), findsOneWidget);
      expect(find.textContaining('默认保留音频', findRichText: true), findsWidgets);
      await tap(t, '知道了');
      expect(d.requests, 1);
      expect(d.showChanges, isFalse);
      expect(find.byType(UpdateDialog), findsNothing);
      await t.pumpWidget(const SizedBox());
      await launch(t, d);
      expect(find.byType(ChangesDialog), findsNothing);
      expect(d.requests, 2);
      expect(stable('v1.1.0').newerThan('1.0.1'), isTrue);
      expect(stable('v1.1.0').newerThan('1.0.2'), isTrue);
      expect(stable('v1.1.0').newerThan('1.1.0'), isFalse);
    },
  );
  testWidgets('1.2.0 shows local motion blur notes while GitHub reports 1.1.4', (
    t,
  ) async {
    expect(stable('v1.2.0').newerThan('1.1.4'), isTrue);
    expect(stable('v1.2.0').newerThan('1.2.0'), isFalse);
    final d = UpdateDevice()
      ..version = '1.2.0'
      ..showChanges = true
      ..release = stable('v1.1.4');
    await launch(t, d);
    expect(find.text('更新详情  1.2.0'), findsOneWidget);
    expect(find.textContaining('新增运动模糊', findRichText: true), findsWidgets);
    expect(installedNotes('1.2.0'), contains('所有功能继续免费'));
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
    expect(find.byType(UpdateDialog), findsNothing);
  });
  testWidgets('1.2.6 explains Kirin fallback and pause limits', (t) async {
    final notes = installedNotes('1.2.6');
    expect(previewText(notes), startsWith('麒麟设备兼容性'));
    expect(notes, contains('所有 Android 版本都会跳过 NPU 检测'));
    expect(notes, contains('未完成的任务需重新处理'));
    expect(stable('v1.2.6').newerThan('1.2.5'), isTrue);
    expect(stable('v1.2.6').newerThan('1.2.6'), isFalse);
    final d = UpdateDevice()
      ..version = '1.2.6'
      ..showChanges = true
      ..release = stable('v1.2.5');
    await launch(t, d);
    expect(find.text('更新详情  1.2.6'), findsOneWidget);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });

  testWidgets('1.2.5 shows the installed batch and audio changes', (t) async {
    final notes = installedNotes('1.2.5');
    expect(previewText(notes), startsWith('批量保存与视频声音'));
    expect(notes, contains('保存到相册'));
    expect(notes, contains('MOV'));
    expect(notes, contains('NPU'));
    expect(stable('v1.2.5').newerThan('1.2.4'), isTrue);
    expect(stable('v1.2.5').newerThan('1.2.5'), isFalse);
    final d = UpdateDevice()
      ..version = '1.2.5'
      ..showChanges = true
      ..release = stable('v1.2.4');
    await launch(t, d);
    expect(find.text('更新详情  1.2.5'), findsOneWidget);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });

  testWidgets('1.2.4 explains video export and sharing on upgrade', (t) async {
    final notes = installedNotes('1.2.4');
    expect(previewText(notes), startsWith('视频导出与分享'));
    expect(notes, contains('H.264'));
    expect(notes, contains('系统相册'));
    expect(notes, contains('「分享」'));
    expect(stable('v1.2.4').newerThan('1.2.3'), isTrue);
    expect(stable('v1.2.4').newerThan('1.2.4'), isFalse);
    final d = UpdateDevice()
      ..version = '1.2.4'
      ..showChanges = true
      ..release = stable('v1.2.3');
    await launch(t, d);
    expect(find.text('更新详情  1.2.4'), findsOneWidget);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });

  testWidgets('1.2.3 shows the installed changes after an upgrade', (t) async {
    final notes = installedNotes('1.2.3');
    expect(notes, contains('ALH 光流'));
    expect(notes, contains('手动选择 GPU'));
    expect(notes, contains('自适应锐化'));
    expect(notes, contains('默认关闭'));
    expect(notes, contains('自定义码率保留'));
    expect(stable('v1.2.3').newerThan('1.2.2'), isTrue);
    final d = UpdateDevice()
      ..version = '1.2.3'
      ..showChanges = true
      ..release = stable('v1.2.2');
    await launch(t, d);
    expect(find.text('更新详情  1.2.3'), findsOneWidget);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });

  testWidgets('1.2.2 leads with ALH Frame on first launch and in previews', (
    t,
  ) async {
    const title = 'ALH Frame 补帧算法升级';
    final notes = installedNotes('1.2.2');
    expect(notes, startsWith('### $title'));
    expect(previewText(notes), startsWith(title));
    expect(notes, contains('高质量 (ALH)'));
    expect(notes, contains('视频超分 · 双尺度自适应锐化'));
    expect(notes, isNot(contains('二次加力')));
    expect(notes, isNot(contains('0–100% 自由调节')));
    expect(notes, contains('逐帧强化发丝、字幕和动漫线稿'));
    expect(stable('v1.2.2').newerThan('1.2.1'), isTrue);
    final d = UpdateDevice()
      ..version = '1.2.2'
      ..showChanges = true
      ..release = stable('v1.2.1');
    await launch(t, d);
    expect(find.text('更新详情  1.2.2'), findsOneWidget);
    expect(find.textContaining(title, findRichText: true), findsWidgets);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
    expect(find.byType(UpdateDialog), findsNothing);
  });
  testWidgets('1.1.4 shows its own local notes before GitHub catches up', (
    t,
  ) async {
    final d = UpdateDevice()
      ..version = '1.1.4'
      ..showChanges = true
      ..release = stable('v1.1.3');
    await launch(t, d);
    expect(find.text('更新详情  1.1.4'), findsOneWidget);
    expect(find.textContaining('精简启动流程', findRichText: true), findsWidgets);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });
  testWidgets('1.1.3 shows its local notes once', (t) async {
    final d = UpdateDevice()
      ..version = '1.1.3'
      ..showChanges = true
      ..release = stable('v1.1.2');
    await launch(t, d);
    expect(find.text('更新详情  1.1.3'), findsOneWidget);
    expect(find.textContaining('NPU 硬件推理', findRichText: true), findsWidgets);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });
  testWidgets('1.1.2 shows its local notes once', (t) async {
    final d = UpdateDevice()
      ..version = '1.1.2'
      ..showChanges = true
      ..release = stable('v1.1.1');
    await launch(t, d);
    expect(find.text('更新详情  1.1.2'), findsOneWidget);
    expect(find.textContaining('NomosUni SPAN', findRichText: true), findsWidgets);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });
  testWidgets('1.1.1 shows its local notes once', (t) async {
    final d = UpdateDevice()
      ..version = '1.1.1'
      ..showChanges = true
      ..release = stable('v1.1.0');
    await launch(t, d);
    expect(find.text('更新详情  1.1.1'), findsOneWidget);
    expect(find.textContaining('原生 2× 模型', findRichText: true), findsWidgets);
    await tap(t, '知道了');
    expect(d.showChanges, isFalse);
  });

  test('Atom fallback selects exact redirect tag in out of order feeds', () {
    String entry(String tag, String text) =>
        '<entry><link rel="alternate" href="$releasesUrl/tag/$tag"/><content type="html">&lt;li&gt;$text&lt;/li&gt;</content></entry>';
    final xml =
        '<feed>' +
        entry('v2.0.0-rc', 'preview') +
        entry('v2.0.0', 'one &amp;amp; two') +
        entry('v1.0.0', 'old') +
        '</feed>';
    expect(notesFromFeed(xml, stable('v2.0.0')), '• one & two');
    expect(notesFromFeed(xml, stable('v3.0.0')), isEmpty);
    expect(notesFromFeed('<entry>', stable('v2.0.0')), isEmpty);
  });
  testWidgets(
    'full notes preserve download dialog then restore after install',
    (t) async {
      final d = UpdateDevice()
        ..release = note(
          'v1.1.0',
          '- 修复导入卡顿\n- 提升导出速度\n- 支持高刷\n- 降低耗电\n- 更多改进',
        );
      await launch(t, d);
      expect(find.text('更新公告'), findsOneWidget);
      expect(find.textContaining('SHA-256'), findsNothing);
      expect(find.textContaining('由浏览器下载'), findsNothing);
      expect(find.text('GitHub 直连'), findsOneWidget);
      expect(find.text('镜像下载'), findsOneWidget);
      await tap(t, '查看全文');
      expect(find.byType(UpdateDetails), findsOneWidget);
      expect(find.text('新版本公告'), findsOneWidget);
      expect(find.textContaining('更多改进', findRichText: true), findsWidgets);
      expect(d.requests, 1);
      await t.binding.handlePopRoute();
      await t.pumpAndSettle();
      await tap(t, '镜像下载');
      expect(d.opened, d.release!.mirror);
      await t.pumpWidget(const SizedBox.shrink());
      d.version = '1.1.0';
      d.muted = true;
      d.showChanges = true;
      await launch(t, d);
      expect(find.textContaining('修复导入卡顿'), findsOneWidget);
      await tap(t, '查看详情');
      expect(find.text('当前版本'), findsOneWidget);
      expect(find.text('新版本公告'), findsNothing);
      expect(d.requests, 1);
    },
  );
  testWidgets('muted offline detail refreshes only on request', (t) async {
    final d = UpdateDevice()
      ..muted = true
      ..version = '1.0.2'
      ..release = null
      ..saved = '{"tag_name":"v1.0.1","body":"已保存的旧公告"}';
    await launch(t, d);
    await tap(t, '设置');
    await tap(t, '更新详情');
    expect(find.text('最近发布'), findsOneWidget);
    expect(d.requests, 0);
    await tap(t, '刷新公告');
    expect(find.textContaining('已显示本机记录'), findsOneWidget);
    expect(find.textContaining('已保存的旧公告', findRichText: true), findsWidgets);
    d.release = note('v1.1.0', '- 新公告');
    await tap(t, '刷新公告');
    expect(d.requests, 2);
    expect(find.byType(UpdateDialog), findsNothing);
    expect(find.text('新版本公告'), findsOneWidget);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    await tap(t, '有新版本');
    expect(find.text('查看全文'), findsOneWidget);
    expect(d.muted, true);
  });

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
      find.byKey(PageStorageKey('page-$settingsPage')),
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
        find.byKey(PageStorageKey('page-$settingsPage')),
        const Offset(0, -1800),
      );
      await t.pumpAndSettle();
      expect(find.text('767832870'), findsOneWidget);
      expect(find.text('官方网站'), findsOneWidget);
      expect(
        t.getTopLeft(find.text('查看 GitHub')).dy,
        greaterThan(t.getTopLeft(find.text('官方网站')).dy),
      );
      await tap(t, '查看 GitHub');
      expect(d.calls.where((v) => v == 'github'), hasLength(1));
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

  Widget updateButton({
    bool available = true,
    bool reduce = false,
    bool contrast = false,
    VoidCallback? check,
  }) => MaterialApp(
    home: Scaffold(
      body: MediaQuery(
        data: MediaQueryData(disableAnimations: reduce, highContrast: contrast),
        child: UpdateControls(
          hasUpdate: available,
          checking: false,
          check: check ?? () {},
          muted: false,
          onMute: (_) {},
        ),
      ),
    ),
  );

  testWidgets('update light bends, varies on each pass and comes to rest', (
    t,
  ) async {
    var clicks = 0;
    await t.pumpWidget(updateButton(check: () => clicks++));
    final light = find.byKey(const ValueKey('update-sheen'));
    final painter = t.widget<CustomPaint>(light).painter!;
    Future<List<int>?> sample() => t.runAsync(() async {
      final recorder = ui.PictureRecorder();
      painter.paint(Canvas(recorder), const Size(120, 40));
      final picture = recorder.endRecording();
      final frame = await picture.toImage(120, 40);
      picture.dispose();
      final pixels = (await frame.toByteData())!;
      frame.dispose();
      return List<int>.generate(120 * 40, (i) => pixels.getUint8(i * 4 + 3));
    });
    await t.pump(const Duration(milliseconds: 1800));
    final pixels = (await sample())!;
    int peak(int y) {
      final row = pixels.sublist(y * 120, (y + 1) * 120);
      final max = row.reduce((a, b) => a > b ? a : b);
      expect(max, inInclusiveRange(30, 83));
      return row.indexOf(max);
    }

    expect((peak(2) + peak(37) - 2 * peak(20)).abs(), greaterThan(8));
    await t.pump(const Duration(milliseconds: 3600));
    expect(await sample(), isNot(equals(pixels)));
    await t.tap(find.text('有新版本'));
    expect(clicks, 1);
    await t.pump(); // Start the press feedback before advancing the clock.
    await t.pump(const Duration(seconds: 6));
    expect(await sample(), everyElement(0));
    await t.pump(const Duration(milliseconds: 300));
    expect(t.binding.hasScheduledFrame, isFalse);
  });

  testWidgets(
    'update light stays off without an update or when motion is reduced',
    (t) async {
      for (final button in [
        updateButton(available: false),
        updateButton(reduce: true),
        updateButton(contrast: true),
      ]) {
        await t.pumpWidget(button);
        final target = t.widget<FilledButton>(
          find.byWidgetPredicate((w) => w is FilledButton),
        );
        expect(target.style?.backgroundBuilder, isNull);
        expect(target.enabled, isTrue);
      }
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
                          hasUpdate: scale != 1.5,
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
      final area = find.byKey(PageStorageKey('page-$settingsPage'));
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

  testWidgets('foreground cadence and same release only prompts once', (
    t,
  ) async {
    final d = UpdateDevice()..release = stable('v1.0.0');
    await launch(t, d);
    expect(d.requests, 1);
    d.release = stable('v1.0.1');
    await t.pump(const Duration(hours: 1, minutes: 59));
    expect(d.requests, 1);
    await t.pump(const Duration(minutes: 1));
    await t.pumpAndSettle();
    expect(d.requests, 2);
    expect(find.text('发现新版本 1.0.1'), findsOneWidget);
    await tap(t, '稍后再说');
    await t.pump(const Duration(hours: 2));
    await t.pumpAndSettle();
    expect(d.requests, 3);
    expect(find.byType(UpdateDialog), findsNothing);
    await tap(t, '设置');
    await tap(t, '不再提示更新');
    await t.pump(const Duration(hours: 4));
    expect(d.requests, 3);
    await tap(t, '不再提示更新');
    await t.pump(const Duration(hours: 2));
    expect(d.requests, 4);
    await t.pumpWidget(const SizedBox());
    await t.pump(const Duration(hours: 4));
    expect(d.requests, 4);
  });

  testWidgets('long background stay defers checks and resumes once', (t) async {
    final d = UpdateDevice()..release = null;
    await launch(t, d);
    expect(d.requests, 1);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
    await t.pump(const Duration(hours: 9));
    expect(d.requests, 1);
    d.release = stable('v1.2.0');
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pumpAndSettle();
    expect(d.requests, 2);
    expect(find.text('发现新版本 1.2.0'), findsOneWidget);
    await tap(t, '稍后再说');
    await t.pump(const Duration(hours: 2));
    await t.pumpAndSettle();
    expect(d.requests, 3);
    expect(find.byType(UpdateDialog), findsNothing);
  });

  testWidgets('startup check failure retries with backoff and pops up on success', (
    t,
  ) async {
    final d = UpdateDevice()..release = null;
    t.view.physicalSize = const Size(360, 780);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    await t.pumpWidget(
      Studio(
        engine: d,
        fetchRelease: d.fetch,
        retryDelays: const [Duration(seconds: 5), Duration(seconds: 10)],
      ),
    );
    await t.pumpAndSettle();
    expect(d.requests, 1);
    expect(find.byType(UpdateDialog), findsNothing);
    await t.pump(const Duration(seconds: 5));
    await t.pumpAndSettle();
    expect(d.requests, 2);
    expect(find.byType(UpdateDialog), findsNothing);
    d.release = stable('v1.3.0');
    await t.pump(const Duration(seconds: 10));
    await t.pumpAndSettle();
    expect(d.requests, 3);
    expect(find.text('发现新版本 1.3.0'), findsOneWidget);
  });

  testWidgets('startup update queues across subpage and inactive state then pops on return', (
    t,
  ) async {
    final d = UpdateDevice()..pending = Completer<AppRelease?>();
    await launch(t, d);
    await tap(t, '设置');
    await tap(t, '更新详情');
    expect(find.byType(UpdateDetails), findsOneWidget);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    d.pending!.complete(stable('v1.4.0'));
    await t.pumpAndSettle();
    expect(find.byType(UpdateDialog), findsNothing);
    t.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await t.pumpAndSettle();
    expect(find.byType(UpdateDialog), findsNothing);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(find.text('发现新版本 1.4.0'), findsOneWidget);
    await tap(t, '稍后再说');
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(find.byType(UpdateDialog), findsNothing);
  });

  testWidgets('startup and periodic checks wait until export finishes then prompt', (
    t,
  ) async {
    final d = UpdateDevice()..processing = true;
    await launch(t, d);
    expect(d.requests, 1);
    expect(find.byType(UpdateDialog), findsNothing);
    await tap(t, '设置');
    expect(find.text('有新版本'), findsOneWidget);
    d.pending = Completer<AppRelease?>();
    await t.pump(const Duration(hours: 2));
    expect(d.requests, 2);
    d.pending!.complete(stable('v1.2.0'));
    await t.pumpAndSettle();
    expect(find.byType(UpdateDialog), findsNothing);
    d.processing = false;
    await t.pump(const Duration(seconds: 1));
    await t.pumpAndSettle();
    expect(find.text('发现新版本 1.2.0'), findsOneWidget);
    await tap(t, '稍后再说');
    await tap(t, '有新版本');
    expect(find.text('发现新版本 1.2.0'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  test('latestFromFeed picks the highest stable release and ignores prereleases', () {
    String entry(String tag, String text) =>
        '<entry><link rel="alternate" href="$releasesUrl/tag/$tag"/><content type="html">&lt;li&gt;$text&lt;/li&gt;</content></entry>';
    final xml =
        '<feed>' +
        entry('v1.0.9', 'old') +
        entry('v2.0.0-rc', 'preview') +
        entry('v1.10.0', 'newest stable') +
        entry('v1.9.9', 'middle') +
        '</feed>';
    final best = latestFromFeed(xml)!;
    expect(best.version, '1.10.0');
    expect(best.notes, '• newest stable');
    expect(best.apk, isNull);
    expect(latestFromFeed('<feed></feed>'), isNull);
  });

  test('aggregateFeedNotes merges intermediate stable releases in descending order', () {
    String entry(String tag, String text) =>
        '<entry><link rel="alternate" href="$releasesUrl/tag/$tag"/><content type="html">&lt;li&gt;$text&lt;/li&gt;</content></entry>';
    final xml =
        '<feed>' +
        entry('v1.0.1', 'old base') +
        entry('v1.1.0', 'feat A') +
        entry('v1.2.0-beta', 'preview skip') +
        entry('v1.1.1', 'fix B') +
        entry('v1.2.0', 'feat C') +
        entry('v1.3.0', 'future skip') +
        '</feed>';
    final merged = aggregateFeedNotes(xml, '1.0.1', '1.2.0');
    expect(merged, '## v1.2.0\n• feat C\n## v1.1.1\n• fix B\n## v1.1.0\n• feat A');
    expect(aggregateFeedNotes(xml, '1.1.1', '1.2.0'), isEmpty);
    expect(aggregateFeedNotes(xml, '1.2.0', '1.2.0'), isEmpty);
    expect(aggregateFeedNotes(xml, 'bad', '1.2.0'), isEmpty);
    final clipped = aggregateFeedNotes(xml, '1.0.1', '1.2.0', maxLength: 38);
    expect(clipped, contains('## v1.2.0'));
    expect(clipped, contains('其余历史版本更新请查看发布页。'));
  });

  testWidgets('Studio passes installed version to fetchReleaseForVersion', (
    t,
  ) async {
    final d = UpdateDevice()..version = '1.0.1';
    String? received;
    t.view.physicalSize = const Size(360, 780);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    await t.pumpWidget(
      Studio(
        engine: d,
        fetchReleaseForVersion: (current) async {
          received = current;
          return note('v1.2.0', '## v1.2.0\n• 新版\n## v1.1.0\n• 旧版');
        },
      ),
    );
    await t.pumpAndSettle();
    expect(received, '1.0.1');
    expect(find.text('发现新版本 1.2.0'), findsOneWidget);
  });

  testWidgets('an in-flight startup response cannot interrupt a new export', (
    t,
  ) async {
    final d = UpdateDevice()..pending = Completer<AppRelease?>();
    await launch(t, d);
    await tap(t, '视频超分');
    await tap(t, '选择视频');
    // Scroll the 360×780 viewport until the lazy list builds the submit row.
    await t.drag(find.text('超分模型'), const Offset(0, -300));
    await t.pumpAndSettle();
    await tap(t, '开始处理');
    expect(d.processing, true);
    d.pending!.complete(d.release);
    await t.pumpAndSettle();
    expect(find.byType(UpdateDialog), findsNothing);
    expect(find.text('暂停'), findsOneWidget);
    await tap(t, '设置');
    expect(find.text('有新版本'), findsOneWidget);
    await t.pumpWidget(const SizedBox());
  });

  testWidgets('current release notes wait until the job is finished', (
    t,
  ) async {
    final d = UpdateDevice()
      ..processing = true
      ..showChanges = true;
    await launch(t, d);
    expect(find.byType(ChangesDialog), findsNothing);
    expect(d.requests, 1);
    await tap(t, '设置');
    d.processing = false;
    await t.pump(const Duration(seconds: 1));
    await t.pumpAndSettle();
    expect(find.byType(ChangesDialog), findsOneWidget);
    await tap(t, '知道了');
    expect(d.showChanges, false);
    expect(d.requests, 1);
    expect(find.byType(UpdateDialog), findsOneWidget);
    await tap(t, '稍后再说');
    expect(find.byType(UpdateDialog), findsNothing);
  });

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
