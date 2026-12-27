import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:alh_mobile/updates.dart';
import 'package:flutter_test/flutter_test.dart';

// All network calls live in a private HttpOverrides zone, even on fallback.
class _Headers extends Fake implements HttpHeaders {
  final values = <String, String>{};
  @override
  void set(String name, Object value, {bool preserveHeaderCase = false}) =>
      values[name] = value.toString();
  @override
  String? value(String name) => values[name];
}

class _Response extends Stream<List<int>> implements HttpClientResponse {
  _Response(
    String body, {
    this.statusCode = 200,
    String? location,
    int? length,
    List<List<int>>? data,
  }) : contentLength = length ?? utf8.encode(body).length,
       parts = data ?? [utf8.encode(body)] {
    if (location != null) headers.set(HttpHeaders.locationHeader, location);
  }
  final List<List<int>> parts;
  @override
  final headers = _Headers();
  @override
  final int statusCode;
  @override
  final int contentLength;
  @override
  bool get isRedirect => statusCode == 302;
  @override
  StreamSubscription<List<int>> listen(
    void Function(List<int>)? onData, {
    Function? onError,
    void Function()? onDone,
    bool? cancelOnError,
  }) => Stream.fromIterable(parts).listen(
    onData,
    onError: onError,
    onDone: onDone,
    cancelOnError: cancelOnError,
  );
  @override
  dynamic noSuchMethod(Invocation invocation) =>
      throw UnsupportedError(invocation.memberName.toString());
}

typedef _Route = FutureOr<_Response> Function(String method, Uri uri);

class _Request extends Fake implements HttpClientRequest {
  _Request(this.method, this.uri, this.route);
  @override
  final String method;
  @override
  final Uri uri;
  final _Route route;
  @override
  bool followRedirects = true;
  @override
  final headers = _Headers();
  @override
  Future<HttpClientResponse> close() async => await route(method, uri);
}

class _Client extends Fake implements HttpClient {
  _Client(this.route);
  final _Route route;
  @override
  String? userAgent;
  @override
  Duration? connectionTimeout;
  bool closed = false;
  final hits = <String>[];
  final requests = <_Request>[];
  _Request request(String method, Uri uri) {
    hits.add('$method $uri');
    final request = _Request(method, uri, route);
    requests.add(request);
    return request;
  }

  @override
  Future<HttpClientRequest> headUrl(Uri url) async => request('HEAD', url);
  @override
  Future<HttpClientRequest> getUrl(Uri url) async => request('GET', url);
  @override
  void close({bool force = false}) {
    closed = force;
  }

  Future<AppRelease?> check({String? current}) async {
    final result = await HttpOverrides.runZoned(
      () => latestRelease(currentVersion: current),
      createHttpClient: (_) => this,
    );
    // Check after the race, outside errors caught by the fallback logic.
    expectSync(closed, isTrue);
    expectSync(connectionTimeout, isNotNull);
    for (final r in requests) {
      expectSync(r.uri.scheme, 'https');
      expectSync(
        r.uri.host,
        isIn(['github.com', 'api.github.com', mirrorHost]),
      );
      expectSync(r.followRedirects, isFalse);
      if (r.method == 'GET') {
        expectSync(
          r.headers.value(HttpHeaders.acceptHeader),
          r.uri.path.endsWith('.atom')
              ? 'application/atom+xml'
              : 'application/vnd.github+json',
        );
      }
    }
    return result;
  }
}

void main() {
  const tag = 'v2.0.1';
  const api = '{"tag_name":"v2.0.1","body":"在线说明"}';
  const apk = '$releasesUrl/download/$tag/ALH-Pro-Mobile.apk';
  String entry(String v, String text) =>
      '<entry><link href="$releasesUrl/tag/$v"/><content type="html">&lt;p&gt;$text&lt;/p&gt;</content></entry>';
  final feed =
      entry('v2.0.0', '中间版') + entry(tag, '最新变更') + entry('v1.9.8', '已安装');
  _Response unavailable() => _Response('', statusCode: 429);
  _Response redirect(String location) =>
      _Response('', statusCode: 302, location: location);
  for (final error in [
    'offline',
    'quota',
    'utf8',
    'oversize',
    'invalid',
    'preview',
  ]) {
    test('官方 API $error 时使用可用镜像并结束请求', () async {
      final client = _Client((method, url) {
        if (url.host == mirrorHost)
          return Future.delayed(
            const Duration(milliseconds: 2),
            () => _Response(api),
          );
        return switch (error) {
          'offline' => throw const SocketException('offline'),
          'quota' => unavailable(),
          'utf8' => _Response(
            '',
            data: [
              [0xff],
            ],
          ),
          'oversize' => _Response(
            '',
            data: [
              List<int>.filled(1024 * 1024, 32),
              [32],
            ],
          ),
          'invalid' => _Response('{"tag_name":'),
          _ => _Response('{"tag_name":"v2.0.0","prerelease":true}'),
        };
      });
      final release = await client.check(current: '2.0.1');
      expect(release!.tag, tag);
      expect(release.notes, contains('在线说明'));
      expect(client.hits, hasLength(2));
    });
  }
  test('新版本拉取多版本记录，主订阅源失效时回退镜像', () async {
    final client = _Client((method, url) {
      if (url.path.endsWith('.atom'))
        return url.host == mirrorHost ? _Response(feed) : unavailable();
      return _Response(api);
    });
    final release = await client.check(current: '1.9.8');
    expect(release!.notes, contains('中间版'));
    expect(release.notes, contains('最新变更'));
    expect(release.notes, isNot(contains('已安装')));
    expect(client.hits.where((h) => h.endsWith('.atom')), hasLength(2));
  });
  test('接口均限流时从官方跳转和订阅源恢复，安装包仅发 HEAD 请求', () async {
    final client = _Client((method, url) {
      if (url.toString() == '$releasesUrl/latest')
        return redirect('$releasesUrl/tag/$tag');
      if (url.toString() == '$releasesUrl.atom') return _Response(feed);
      if (url.toString() == apk)
        return redirect('https://release-assets.githubusercontent.com/example');
      return unavailable();
    });
    final release = await client.check();
    expect(release!.apk, apk);
    expect(release.notes, contains('最新变更'));
    expect(client.hits.where((h) => h.contains('.apk')), ['HEAD $apk']);
  });
  for (final length in [-1, 0, 724]) {
    test('仅镜像订阅可用，下载大小 $length 时校验资源可用性', () async {
      final client = _Client((method, url) {
        if (url.host != mirrorHost) throw const SocketException('offline');
        if (url.path.endsWith('.atom')) return _Response(feed);
        if (url.path.endsWith('.apk')) return _Response('', length: length);
        return unavailable();
      });
      final release = await client.check(current: '1.9.8');
      expect(release!.tag, tag);
      expect(release.notes, contains('中间版'));
      expect(release.apk, length > 0 ? apk : null);
      expect(release.bytes, length > 0 ? length : 0);
      expect(
        client.hits.where((h) => h.startsWith('GET') && h.endsWith('.apk')),
        isEmpty,
      );
    });
  }
  test('无可用 APK 时只展示官方页面，拒绝异常跳转', () async {
    final client = _Client((method, url) {
      if (url.toString() == '$releasesUrl/latest')
        return redirect('$releasesUrl/tag/$tag');
      if (url.toString() == apk)
        return redirect('https://example.invalid/fake.apk');
      return unavailable();
    });
    final release = await client.check();
    expect(release!.apk, isNull);
    expect(release.page, '$releasesUrl/tag/$tag');
    expect(release.notes, isEmpty);
  });
  test('接口和备用源全部失败时返回空结果并释放连接', () async {
    final client = _Client(
      (method, url) => throw const SocketException('offline'),
    );
    expect(await client.check(), isNull);
    expect(client.hits, hasLength(4));
  });
  testWidgets('接口与订阅源均无响应时在虚拟时钟超时并关闭连接', (t) async {
    final stalled = Completer<_Response>();
    final client = _Client((method, url) => stalled.future);
    final result = client.check();
    await t.pump();
    await t.pump(const Duration(seconds: 6));
    expect(client.hits, hasLength(4));
    await t.pump(const Duration(seconds: 8));
    expect(await result, isNull);
    expect(client.closed, isTrue);
    stalled.complete(unavailable());
    await t.pump();
    expect(client.hits, hasLength(4));
  });
}
