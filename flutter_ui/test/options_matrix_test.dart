import 'dart:convert';
import 'dart:math';
import 'package:alh_mobile/engine.dart';
import 'package:alh_mobile/updates.dart';
import 'package:flutter_test/flutter_test.dart';
import 'studio_test.dart' show FakeEngine;

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test('自定义码率在所有合法 kbps 值上显示后可无损读回', () {
    for (var rate = videoBitrateMinKbps; rate <= videoBitrateMaxKbps; rate++) {
      final text = bitrateMbpsText(rate);
      if (parseBitrateMbps(text) != rate) fail('$rate kbps -> $text');
    }
  });
  test('码率过滤非有限数、越界值和重复单位', () {
    for (final raw in [
      '',
      ' ',
      'NaN',
      'Infinity',
      '-1',
      '0.49999',
      '250.00001',
      '10 MM',
      '1 kbps',
      'M',
      '20 Mbps Mbps',
    ]) {
      expect(parseBitrateMbps(raw), isNull, reason: raw);
    }
    expect(parseBitrateMbps('  0.500 m  '), 500);
    expect(parseBitrateMbps('250Mbps'), 250000);
  });
  for (final page in [0, 1, 2, motionBlurPage]) {
    test('工具 $page 快照冻结素材顺序，模型和倍率互不串页', () {
      final models = page == 0
          ? photoModelValues
          : page == 1 || page == motionBlurPage
          ? [0, 1]
          : videoModelValues;
      for (final model in models) {
        for (var step = 0; step < 3; step++) {
          final prefs = FakeEngine().prefs
            ..addAll({
              'photoModel': model,
              'videoModel': model,
              'engine': model,
            });
          final x = {
            ...defaults,
            'scale$page': step,
            'keepAudio': false,
            'blurAlgorithm': model,
            'blurDirection': step,
            'dedup': true,
            'clarity': 68,
          };
          final files = <MapData>[
            {'uri': 'content://files/第二张'},
            {'uri': 'content://files/1'},
          ];
          final job = snapshot(page, prefs, x, files);
          files.first['uri'] = 'edited';
          files.clear();
          prefs.clear();
          x.clear();
          final spec = job['spec'] as Map;
          expect(job['files'], ['content://files/第二张', 'content://files/1']);
          expect(job.containsKey('photoModel'), page == 0);
          expect(spec.containsKey('Clarity'), page == 0);
          expect(
            spec.containsKey('KeepAudio'),
            page == 2 || page == motionBlurPage,
          );
          expect(spec.containsKey('UpscaleTileSize'), page == 2);
          expect(spec.containsKey('VideoCodec'), page != 0);
          expect(spec.containsKey('Dedup'), page == 1);
          expect(spec.containsKey('InterpEngine'), page == 1);
          expect(spec.containsKey('UpscaleScale'), page == 0 || page == 2);
          if (page == motionBlurPage) {
            expect(spec['BlurAlgorithm'], model);
            expect(spec['BlurDirection'], step);
            expect(spec['KeepAudio'], true);
          } else if (page == 1) {
            expect(spec['InterpEngine'], model);
            expect(spec['InterpFactor'], step + 2);
          } else {
            final restricted = page == 0 ? model == 7 : model == 6;
            expect(spec['UpscaleScale'], restricted ? 2 : step + 2);
            expect(page == 0 ? job['photoModel'] : spec['UpscaleModel'], model);
          }
        }
      }
    });
    test('工具 $page 随机损坏设置仍可重复恢复和生成可序列化任务', () {
      final random = Random(1103 + page);
      final keys = defaults.keys.toList();
      final inputs = [
        null,
        -1,
        1e40,
        '2',
        [],
        {},
        false,
        0,
        1,
        2,
        3,
        4,
        5,
        .93,
        499,
        123456,
        250001,
      ];
      for (var i = 0; i < 320; i++) {
        final saved = <String, dynamic>{'unknown': true};
        for (var k = 0; k < 22; k++) {
          saved[keys[random.nextInt(keys.length)]] =
              inputs[random.nextInt(inputs.length)];
        }
        final form = readOptions(jsonEncode(saved));
        expect(form, readOptions(jsonEncode(form)), reason: 'iteration $i');
        expect(form.keys, unorderedEquals(defaults.keys));
        final job = jsonDecode(
          jsonEncode(snapshot(page, FakeEngine().prefs, form, [])),
        );
        final spec = job['spec'] as Map;
        if (page == motionBlurPage) {
          expect(spec['BlurAlgorithm'], inInclusiveRange(0, 1));
          expect(spec['BlurDirection'], inInclusiveRange(0, 2));
          expect(spec['BlurRate'], inInclusiveRange(0, 100));
          expect(spec['BlurBlend'], inInclusiveRange(0, 100));
        } else {
          expect(
            spec[page == 1 ? 'InterpFactor' : 'UpscaleScale'],
            inInclusiveRange(2, 4),
          );
        }
        if (page == 0) continue;
        expect(spec['VideoKeyFrameSec'], isIn(videoGopValues));
        expect(spec['VideoCodec'], inInclusiveRange(0, 3));
        expect(spec['ExportQuality'], isIn([2, 3]));
        expect(
          spec['VideoBitrateKbps'],
          anyOf(0, inInclusiveRange(500, 250000)),
        );
      }
    });
  }
  for (final page in [1, 2, motionBlurPage]) {
    test('视频页 $page 旧码率各档迁移并保持显式自动优先', () {
      for (var i = 1; i < videoBitrateValues.length; i++) {
        final legacy = {'bitrate$page': i};
        final restored = restoreOptions(legacy);
        expect(restored['lastBitrateKbps$page'], videoBitrateValues[i]);
        expect(resolvedVideoBitrateKbps(restored, page), videoBitrateValues[i]);
        for (final other in [1, 2, motionBlurPage]) {
          if (other != page)
            expect(resolvedVideoBitrateKbps(restored, other), 0);
        }
        expect(
          resolvedVideoBitrateKbps(
            restoreOptions({...legacy, 'bitrateKbps$page': 0}),
            page,
          ),
          0,
        );
      }
    });
    test('视频页 $page 编码、码率模式、质量、关键帧间隔交叉验证', () {
      final prefs = FakeEngine().prefs;
      for (var codec = 0; codec < 4; codec++) {
        for (var mode = 0; mode < 4; mode++) {
          for (var quality = 0; quality < 4; quality++) {
            for (final (i, seconds) in videoGopValues.indexed) {
              final form = restoreOptions({
                'codec$page': codec,
                'bitrateMode$page': mode,
                'export$page': quality,
                'gop$page': i,
                'bitrateKbps$page': 13219,
              });
              final spec = snapshot(page, prefs, form, [])['spec'];
              expect(
                [
                  spec['VideoCodec'],
                  spec['VideoBitrateMode'],
                  spec['ExportQuality'],
                  spec['VideoKeyFrameSec'],
                  spec['VideoBitrateKbps'],
                  spec['HighQuality'],
                ],
                [
                  codec,
                  mode,
                  quality == 3 ? 3 : 2,
                  seconds,
                  13219,
                  true,
                ],
              );
            }
          }
        }
      }
    });
  }
  test('超分增强与图片隔离，迁移旧画质时保留自定义码率', () {
    final prefs = FakeEngine().prefs;
    for (final level in [0, 1]) {
      final values = readOptions(jsonEncode({
        'export2': level,
        'bitrate2': 7,
        'videoDenoise': 2,
        'videoSharpen': 37,
        'denoise': 1,
        'sharpen': 64,
      }));
      expect(values['export2'], 2);
      expect(values['lastBitrateKbps2'], 20000);
      final spec = snapshot(2, prefs, {...values, 'export2': level}, [])['spec'];
      expect(spec['ExportQuality'], 2);
      expect(spec['HighQuality'], isTrue);
      expect(spec['VideoBitrateKbps'], 20000);
      expect(values.containsKey('videoDenoise'), isFalse);
      expect(spec.containsKey('Denoise'), isFalse);
      expect(spec['Sharpen'], 37);
      final photo = snapshot(0, prefs, values, [])['spec'];
      expect(photo['Denoise'], 1);
      expect(photo['Sharpen'], 64);
      for (final page in [1, motionBlurPage]) {
        final other = snapshot(page, prefs, values, [])['spec'] as Map;
        expect(other.containsKey('Sharpen'), isFalse);
        expect(other.containsKey('Denoise'), isFalse);
      }
    }
    for (final value in [-1, 101, 3.5, '1', null]) {
      final form = restoreOptions({'videoSharpen': value});
      expect(form['videoSharpen'], 0);
    }
  });
  test('平台通道保持中文、换行、长整型和嵌套结构，异常后可重试', () async {
    final messenger =
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    addTearDown(() => messenger.setMockMethodCallHandler(Engine.channel, null));
    messenger.setMockMethodCallHandler(Engine.channel, (call) async {
      if (call.method == 'null') return null;
      if (call.method == 'bad') return '{"bad":';
      if (call.method == 'native') return call.arguments;
      return jsonEncode(jsonDecode(call.arguments as String));
    });
    final engine = Engine();
    final payload = {
      '名字': 'a\n🎬',
      'files': [
        {'size': 0x100000001, 'uri': 'content://test/1'},
      ],
      'enabled': true,
    };
    expect(await engine.call('start', payload), payload);
    expect(await engine.native('native', payload), payload);
    expect(await engine.call('init'), isEmpty);
    expect(await engine.call('null'), isNull);
    await expectLater(engine.call('bad'), throwsFormatException);
    expect(await engine.call('status', payload), payload);
  });
  test('缓存的更新说明不恢复下载地址、文件大小或摘要', () {
    final cached = AppRelease.fromCache(
      jsonEncode({
        'tag_name': 'v2.1.1',
        'body': '修改说明',
        'apk': 'fake',
        'bytes': 1234,
        'sha256': 'fake',
      }),
    )!;
    expect(cached.apk, isNull);
    expect(cached.mirror, isNull);
    expect(cached.sha256, isNull);
    expect(cached.bytes, 0);
    for (final invalid in [
      '',
      '[]',
      '{}',
      '{"tag_name":"1.1.1","body":123}',
      'x' * 64001,
    ]) {
      expect(AppRelease.fromCache(invalid), isNull);
    }
  });
  test('更新解析跳过未上传、错误版本和不匹配的下载地址', () {
    const tag = 'v2.1.3';
    const name = 'ALH-Pro-Mobile-2.1.3.apk';
    const url = '$releasesUrl/download/$tag/$name';
    final good = {
      'name': name,
      'state': 'uploaded',
      'size': 42,
      'browser_download_url': url,
      'digest': 'sha256:${'AF' * 32}',
    };
    for (final invalid in [
      {'name': 'other.apk'},
      {'state': 'pending'},
      {'size': 0},
      {'size': '42'},
      {'browser_download_url': '$url?x=1'},
      {'browser_download_url': url.replaceFirst(tag, 'v2.1.2')},
    ]) {
      final fake = {...good, ...invalid};
      expect(
        AppRelease.parse({
          'tag_name': tag,
          'assets': [fake],
        })!.apk,
        isNull,
      );
      final release = AppRelease.parse({
        'tag_name': tag,
        'assets': [fake, good],
      })!;
      expect(release.apk, url);
      expect(release.sha256, 'af' * 32);
      expect(release.bytes, 42);
    }
  });
  test('版本号按数字比较，忽略预发布、截断条目与说明内链接', () {
    String entry(String tag) =>
        '<entry><link href="$releasesUrl/tag/$tag"/><content type="html"><a href="$releasesUrl/tag/99.1.1">x</a></content></entry>';
    final feed =
        '${entry("v1.10.0")}${entry("v1.9.9")}${entry("v3.0.0-beta")}<entry><link href="$releasesUrl/tag/v8.0.0"/>';
    expect(latestFromFeed(feed)!.newerThan('1.9.99'), isTrue);
    expect(latestFromFeed(feed)!.version, '1.10.0');
    for (final tag in [
      'v2',
      '../1.0.0',
      '2.0.0/1',
      '3.0.0+1',
      'v4.0.0-beta',
      '1.0.0?d=1',
    ]) {
      expect(
        () => AppRelease.fromLatestRedirect('$releasesUrl/tag/$tag'),
        throwsFormatException,
      );
    }
  });
}
