import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

const _repo = 'AlLHHH/ALH-Pro-Mobile';
const releasesUrl = 'https://github.com/$_repo/releases';
const mirrorHost = 'gh-proxy.com';
final _stableTag = RegExp(r'^[vV]?(\d{1,9})\.(\d{1,9})\.(\d{1,9})$');

List<int>? _parts(String value) {
  final match = _stableTag.firstMatch(value);
  if (match == null) return null;
  return [for (var i = 1; i <= 3; i++) int.parse(match[i]!)];
}

class AppRelease {
  AppRelease._(this.tag, this._numbers, this.apk, this.sha256, this.bytes);
  final String tag;
  final List<int> _numbers;
  final String? apk, sha256;
  final int bytes;
  String get version => _numbers.join('.');
  String get page => '$releasesUrl/tag/$tag';
  String? get mirror => apk == null ? null : 'https://$mirrorHost/$apk';

  bool newerThan(String current) {
    final installed = _parts(current);
    if (installed == null) throw const FormatException('Invalid app version');
    for (var i = 0; i < 3; i++) {
      if (_numbers[i] != installed[i]) return _numbers[i] > installed[i];
    }
    return false;
  }

  static AppRelease? parse(Object? data) {
    if (data is! Map || data['tag_name'] is! String) {
      throw const FormatException('Missing release');
    }
    final tag = data['tag_name'] as String;
    final parts = _parts(tag);
    if (data['draft'] == true || data['prerelease'] == true || parts == null) {
      return null;
    }
    // Generate both destinations from a stable tag and an allowlisted filename.
    final assets = data['assets'];
    if (assets is List) {
      for (final name in [
        'ALH-Pro-Mobile.apk',
        'ALH-Pro-Mobile-${parts.join('.')}.apk',
      ]) {
        final url = '$releasesUrl/download/$tag/$name';
        for (final a in assets.whereType<Map>()) {
          final bytes = a['size'];
          if (a['name'] != name ||
              a['state'] != 'uploaded' ||
              bytes is! int ||
              bytes <= 0 ||
              a['browser_download_url'] != url) {
            continue;
          }
          final digest = a['digest'];
          final hash =
              digest is String &&
                  RegExp(r'^sha256:[0-9a-fA-F]{64}$').hasMatch(digest)
              ? digest.substring(7).toLowerCase()
              : null;
          return AppRelease._(tag, parts, url, hash, bytes);
        }
      }
    }
    // A release can go live before the maintainer finishes uploading its APK.
    return AppRelease._(tag, parts, null, null, 0);
  }

  // The public API has a per-IP quota. GitHub also publishes the stable tag
  // in its /releases/latest redirect, independently of that quota.
  static AppRelease fromLatestRedirect(String? location) {
    const prefix = '$releasesUrl/tag/';
    if (location == null || !location.startsWith(prefix)) {
      throw const FormatException('Unexpected release redirect');
    }
    final tag = location.substring(prefix.length);
    final numbers = _parts(tag);
    if (numbers == null) throw const FormatException('Invalid release tag');
    return AppRelease._(tag, numbers, null, null, 0);
  }
}

Future<AppRelease?> latestRelease() async {
  final client = HttpClient()
    ..connectionTimeout = const Duration(seconds: 4)
    ..userAgent = 'ALH-Pro-Mobile';
  try {
    try {
      return await _readRelease(client).timeout(const Duration(seconds: 5));
    } on Exception {
      return await _fromGithubPage(client).timeout(const Duration(seconds: 7));
    }
  } finally {
    client.close(force: true);
  }
}

Future<String?> _redirect(HttpClient client, String url) async {
  final req = await client.headUrl(Uri.parse(url));
  req.followRedirects = false;
  final response = await req.close();
  await response.drain<void>();
  return response.isRedirect
      ? response.headers.value(HttpHeaders.locationHeader)
      : null;
}

Future<AppRelease> _fromGithubPage(HttpClient client) async {
  final release = AppRelease.fromLatestRedirect(
    await _redirect(client, '$releasesUrl/latest'),
  );
  final apk = '$releasesUrl/download/${release.tag}/ALH-Pro-Mobile.apk';
  // Probe only the response headers, never follow a signed asset URL.
  try {
    final location = await _redirect(
      client,
      apk,
    ).timeout(const Duration(seconds: 2));
    if (location != null &&
        location.startsWith('https://release-assets.githubusercontent.com/')) {
      return AppRelease._(release.tag, release._numbers, apk, null, 0);
    }
  } on Exception {
    // The version and official release page are still available.
  }
  return release;
}

Future<AppRelease?> _readRelease(HttpClient client) async {
  final request = await client.getUrl(
    Uri.https('api.github.com', '/repos/$_repo/releases/latest'),
  );
  request.followRedirects = false;
  request.headers.set(HttpHeaders.acceptHeader, 'application/vnd.github+json');
  final response = await request.close();
  if (response.statusCode != HttpStatus.ok) {
    throw HttpException('GitHub HTTP ${response.statusCode}');
  }
  final bytes = BytesBuilder(copy: false);
  await for (final chunk in response) {
    if (bytes.length + chunk.length > 1024 * 1024) {
      throw const FormatException('Oversized release');
    }
    bytes.add(chunk);
  }
  return AppRelease.parse(jsonDecode(utf8.decode(bytes.takeBytes())));
}
