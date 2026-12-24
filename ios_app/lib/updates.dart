import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

// iOS port: update checks point at the fork, never upstream Android
// releases, so upstream releases do not prompt iOS users.
const _repo = 'yydxin/ALH-Pro-Mobile';
const releasesUrl = 'https://github.com/$_repo/releases';
const mirrorHost = 'gh-proxy.com';
final _stableTag = RegExp(r'^[vV]?(\d{1,9})\.(\d{1,9})\.(\d{1,9})$');

List<int>? _parts(String value) {
  final match = _stableTag.firstMatch(value);
  if (match == null) return null;
  return [for (var i = 1; i <= 3; i++) int.parse(match[i]!)];
}

class AppRelease {
  AppRelease._(
    this.tag,
    this._numbers,
    this.apk,
    this.sha256,
    this.bytes, [
    this.notes = '',
  ]);
  final String notes;

  AppRelease withNotes(String value) =>
      AppRelease._(tag, _numbers, apk, sha256, bytes, value);

  // A cached announcement must never restore a download target.
  static AppRelease? fromCache(Object? raw) {
    if (raw is! String || raw.isEmpty || raw.length > 64000) return null;
    try {
      final data = jsonDecode(raw);
      if (data is! Map || data['body'] is! String) return null;
      final entry = parse({'tag_name': data['tag_name'], 'body': data['body']});
      return entry != null && entry.notes.isNotEmpty ? entry : null;
    } on FormatException {
      return null;
    }
  }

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
    final notes = _readable(data['body']);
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
          return AppRelease._(tag, parts, url, hash, bytes, notes);
        }
      }
    }
    // A release can go live before the maintainer finishes uploading its APK.
    return AppRelease._(tag, parts, null, null, 0, notes);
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
  final announcement = _feedNotes(client, release);
  final apk = '$releasesUrl/download/${release.tag}/ALH-Pro-Mobile.apk';
  // Probe only the response headers, never follow a signed asset URL.
  try {
    final location = await _redirect(
      client,
      apk,
    ).timeout(const Duration(seconds: 2));
    if (location != null &&
        location.startsWith('https://release-assets.githubusercontent.com/')) {
      return AppRelease._(
        release.tag,
        release._numbers,
        apk,
        null,
        0,
        await announcement,
      );
    }
  } on Exception {
    // The version and official release page are still available.
  }
  return release.withNotes(await announcement);
}

Future<AppRelease?> _readRelease(HttpClient client) async {
  final text = await _readText(
    client,
    Uri.https('api.github.com', '/repos/$_repo/releases/latest'),
    'application/vnd.github+json',
  );
  return AppRelease.parse(jsonDecode(text));
}

Future<String> _feedNotes(HttpClient client, AppRelease release) async {
  try {
    final text = await _readText(
      client,
      Uri.parse('$releasesUrl.atom'),
      'application/atom+xml',
    ).timeout(const Duration(seconds: 3));
    return notesFromFeed(text, release);
  } on Exception {
    return '';
  }
}

Future<String> _readText(HttpClient client, Uri uri, String accept) async {
  final request = await client.getUrl(uri);
  request.followRedirects = false;
  request.headers.set(HttpHeaders.acceptHeader, accept);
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
  return utf8.decode(bytes.takeBytes());
}

// Read only GitHub's escaped, plain-text content. Never render external
// HTML, resolve entities via a parser, or use feed links for downloads.
String notesFromFeed(String text, AppRelease release) {
  for (final item in text.split('<entry>').skip(1)) {
    final end = item.indexOf('</entry>');
    if (end < 0) continue;
    final entry = item.substring(0, end);
    final content = RegExp(r'<content\s+type="html"[^>]*>').firstMatch(entry);
    if (content == null ||
        !entry
            .substring(0, content.start)
            .contains('href="' + release.page + '"'))
      continue;
    final stop = entry.indexOf('</content>', content.end);
    if (stop < 0) continue;
    final html = _entities(entry.substring(content.end, stop));
    return _readable(
      html
          .replaceAll(RegExp(r'<li\b[^>]*>'), '\n• ')
          .replaceAll(RegExp(r'<h[1-6]\b[^>]*>'), '\n## ')
          .replaceAll(RegExp(r'</(?:li|p|h[1-6]|div)>|<br\s*/?>'), '\n'),
    );
  }
  return '';
}

String _entities(String text) => text
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&#39;', "'")
    .replaceAll('&apos;', "'")
    .replaceAll('&amp;', '&');

String _readable(Object? body) {
  if (body is! String) return '';
  // Keep layout and the Android preferences bridge bounded on very long posts.
  final clipped = body.length > 12000;
  final source = clipped ? String.fromCharCodes(body.runes.take(6000)) : body;
  final text = source
      .replaceAll(RegExp(r'<[^>\n]{1,512}>'), '')
      .replaceAllMapped(
        RegExp(r'!?\[([^\]\n]{0,512})\]\([^\)\n]{0,2048}\)'),
        (m) => m[1]!,
      )
      .replaceAll('**', '')
      .replaceAll('`', '')
      .replaceAll(
        RegExp(r'[\x00-\x08\x0b\x0c\x0e-\x1f\u202a-\u202e\u2066-\u2069]'),
        '',
      );
  final lines = _entities(text)
      .split('\n')
      .map((l) => l.trim())
      .where((l) => l.isNotEmpty && !RegExp(r'^[-_*]{3,}$').hasMatch(l))
      .map((l) => l.replaceFirst(RegExp(r'^[-*+]\s+'), '• '))
      .toList();
  if (lines.isNotEmpty &&
      RegExp(
        r'^#{0,6}\s*ALH Pro(?: 手机版)?\s*v?[\d.]+$',
        caseSensitive: false,
      ).hasMatch(lines.first))
    lines.removeAt(0);
  // Keep package instructions on the release page. Match section headings
  // only, preserving changelog entries about installation and later sections.
  final heading = RegExp(r'^(#{1,6})\s+(.+)$');
  final install = RegExp(r'^安装(?:说明|指南)?[：:]?$');
  final visible = <String>[];
  int? hiddenLevel;
  for (final line in lines) {
    final title = heading.firstMatch(line);
    final level = title?[1]?.length;
    if (hiddenLevel != null) {
      if (level == null || level > hiddenLevel) continue;
      hiddenLevel = null;
    }
    if (install.hasMatch(title?[2]?.trim() ?? line)) {
      hiddenLevel = level ?? 6;
      continue;
    }
    visible.add(line);
  }
  if (clipped && hiddenLevel == null) visible.add('其余内容请查看发布页。');
  return visible.join('\n');
}
