import 'dart:async';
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

int _compareParts(List<int> a, List<int> b) {
  for (var i = 0; i < 3; i++) {
    if (a[i] != b[i]) return a[i].compareTo(b[i]);
  }
  return 0;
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
    return _compareParts(_numbers, installed) > 0;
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

Future<T?> _firstNonNull<T>(List<Future<T?>> futures) {
  final done = Completer<T?>();
  var remaining = futures.length;
  if (remaining == 0) {
    done.complete(null);
    return done.future;
  }
  for (final future in futures) {
    future.then(
      (value) {
        if (done.isCompleted) return;
        if (value != null) {
          done.complete(value);
        } else if (--remaining == 0) {
          done.complete(null);
        }
      },
      onError: (Object _) {
        if (!done.isCompleted && --remaining == 0) {
          done.complete(null);
        }
      },
    );
  }
  return done.future;
}

Future<AppRelease?> latestRelease({String? currentVersion}) async {
  final client = HttpClient()
    ..connectionTimeout = const Duration(seconds: 5)
    ..userAgent = 'ALH-Pro-Mobile';
  try {
    final fromApi = await _firstNonNull<AppRelease>([
      _readRelease(
        client,
        Uri.https('api.github.com', '/repos/$_repo/releases/latest'),
      ).timeout(const Duration(seconds: 6)),
      _readRelease(
        client,
        Uri.parse(
          'https://$mirrorHost/https://api.github.com/repos/$_repo/releases/latest',
        ),
      ).timeout(const Duration(seconds: 6)),
    ]);
    if (fromApi != null) {
      if (currentVersion != null &&
          _parts(currentVersion) != null &&
          fromApi.newerThan(currentVersion)) {
        final xml = await _fetchFeedXml(client);
        if (xml != null) {
          final merged = aggregateFeedNotes(
            xml,
            currentVersion,
            fromApi.version,
          );
          if (merged.isNotEmpty) return fromApi.withNotes(merged);
        }
      }
      return fromApi;
    }
    return await _firstNonNull<AppRelease>([
      _fromGithubPage(client, currentVersion: currentVersion).timeout(
        const Duration(seconds: 8),
      ),
      _fromMirroredFeed(client, currentVersion: currentVersion).timeout(
        const Duration(seconds: 8),
      ),
    ]);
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

Future<({String url, int bytes})?> _probeApk(
  HttpClient client,
  String tag,
) async {
  final apk = '$releasesUrl/download/$tag/ALH-Pro-Mobile.apk';
  // Probe only the response headers, never follow a signed asset URL.
  try {
    final location = await _redirect(
      client,
      apk,
    ).timeout(const Duration(seconds: 3));
    if (location != null &&
        location.startsWith('https://release-assets.githubusercontent.com/')) {
      return (url: apk, bytes: 0);
    }
  } on Exception {
    // Fall back to the allowlisted mirror HEAD probe.
  }
  try {
    final req = await client
        .headUrl(Uri.parse('https://$mirrorHost/$apk'))
        .timeout(const Duration(seconds: 3));
    req.followRedirects = false;
    final response = await req.close().timeout(const Duration(seconds: 3));
    final length = response.contentLength;
    await response.drain<void>();
    if (response.statusCode == HttpStatus.ok && length > 0) {
      return (url: apk, bytes: length);
    }
  } on Exception {
    // The version and official release page are still available.
  }
  return null;
}

Future<AppRelease> _fromGithubPage(
  HttpClient client, {
  String? currentVersion,
}) async {
  final release = AppRelease.fromLatestRedirect(
    await _redirect(client, '$releasesUrl/latest'),
  );
  final announcement = _feedNotes(
    client,
    release,
    currentVersion: currentVersion,
  );
  final asset = await _probeApk(client, release.tag);
  final notes = await announcement;
  if (asset != null) {
    return AppRelease._(
      release.tag,
      release._numbers,
      asset.url,
      null,
      asset.bytes,
      notes,
    );
  }
  return release.withNotes(notes);
}

Future<AppRelease?> _fromMirroredFeed(
  HttpClient client, {
  String? currentVersion,
}) async {
  final text = await _readText(
    client,
    Uri.parse('https://$mirrorHost/$releasesUrl.atom'),
    'application/atom+xml',
  );
  var release = latestFromFeed(text);
  if (release == null) return null;
  if (currentVersion != null &&
      _parts(currentVersion) != null &&
      release.newerThan(currentVersion)) {
    final merged = aggregateFeedNotes(text, currentVersion, release.version);
    if (merged.isNotEmpty) release = release.withNotes(merged);
  }
  final asset = await _probeApk(client, release.tag);
  if (asset != null) {
    return AppRelease._(
      release.tag,
      release._numbers,
      asset.url,
      null,
      asset.bytes,
      release.notes,
    );
  }
  return release;
}

Future<AppRelease?> _readRelease(HttpClient client, Uri uri) async {
  final text = await _readText(client, uri, 'application/vnd.github+json');
  return AppRelease.parse(jsonDecode(text));
}

Future<String?> _fetchFeedXml(HttpClient client) async {
  for (final feedUrl in [
    '$releasesUrl.atom',
    'https://$mirrorHost/$releasesUrl.atom',
  ]) {
    try {
      return await _readText(
        client,
        Uri.parse(feedUrl),
        'application/atom+xml',
      ).timeout(const Duration(seconds: 3));
    } on Exception {
      // Try next feed endpoint.
    }
  }
  return null;
}

Future<String> _feedNotes(
  HttpClient client,
  AppRelease release, {
  String? currentVersion,
}) async {
  final text = await _fetchFeedXml(client);
  if (text == null) return '';
  if (currentVersion != null &&
      _parts(currentVersion) != null &&
      release.newerThan(currentVersion)) {
    final merged = aggregateFeedNotes(text, currentVersion, release.version);
    if (merged.isNotEmpty) return merged;
  }
  return notesFromFeed(text, release);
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
String _extractFeedContent(String entry) {
  final content = RegExp(r'<content\s+type="html"[^>]*>').firstMatch(entry);
  if (content == null) return '';
  final stop = entry.indexOf('</content>', content.end);
  if (stop < 0) return '';
  final html = _entities(entry.substring(content.end, stop));
  return _readable(
    html
        .replaceAll(RegExp(r'<li\b[^>]*>'), '\n• ')
        .replaceAll(RegExp(r'<h[1-6]\b[^>]*>'), '\n## ')
        .replaceAll(RegExp(r'</(?:li|p|h[1-6]|div)>|<br\s*/?>'), '\n'),
  );
}

AppRelease? latestFromFeed(String text) {
  final tagLink = RegExp(
    'href="${RegExp.escape(releasesUrl)}/tag/([^"\\s<>]+)"',
  );
  AppRelease? best;
  for (final item in text.split('<entry>').skip(1)) {
    final end = item.indexOf('</entry>');
    if (end < 0) continue;
    final entry = item.substring(0, end);
    final content = RegExp(r'<content\s+type="html"[^>]*>').firstMatch(entry);
    final head = content == null ? entry : entry.substring(0, content.start);
    final match = tagLink.firstMatch(head);
    if (match == null) continue;
    final tag = match[1]!;
    final parts = _parts(tag);
    if (parts == null) continue;
    if (best != null && _compareParts(parts, best._numbers) <= 0) continue;
    best = AppRelease._(tag, parts, null, null, 0, _extractFeedContent(entry));
  }
  return best;
}

// 跨多版本升级时聚合 (current, latest] 区间内所有稳定正式版更新说明，降序排列。
String aggregateFeedNotes(
  String text,
  String currentVersion,
  String latestVersion, {
  int maxLength = 8000,
}) {
  final current = _parts(currentVersion);
  final latest = _parts(latestVersion);
  if (current == null || latest == null || _compareParts(latest, current) <= 0) {
    return '';
  }
  final tagLink = RegExp(
    'href="${RegExp.escape(releasesUrl)}/tag/([^"\\s<>]+)"',
  );
  final byVersion = <String, ({List<int> parts, String notes})>{};
  for (final item in text.split('<entry>').skip(1)) {
    final end = item.indexOf('</entry>');
    if (end < 0) continue;
    final entry = item.substring(0, end);
    final content = RegExp(r'<content\s+type="html"[^>]*>').firstMatch(entry);
    final head = content == null ? entry : entry.substring(0, content.start);
    final match = tagLink.firstMatch(head);
    if (match == null) continue;
    final parts = _parts(match[1]!);
    if (parts == null) continue;
    if (_compareParts(parts, current) <= 0 ||
        _compareParts(parts, latest) > 0) {
      continue;
    }
    final notes = _extractFeedContent(entry);
    if (notes.isEmpty) continue;
    final key = parts.join('.');
    byVersion.putIfAbsent(key, () => (parts: parts, notes: notes));
  }
  if (byVersion.length < 2) return '';
  final items = byVersion.entries.toList()
    ..sort((a, b) => _compareParts(b.value.parts, a.value.parts));
  const trailer = '其余历史版本更新请查看发布页。';
  final sections = <String>[];
  var length = 0;
  var truncated = false;
  for (final entry in items) {
    final section = '## v${entry.key}\n${entry.value.notes}';
    final added = sections.isEmpty ? section.length : section.length + 1;
    if (length + added > maxLength) {
      truncated = true;
      break;
    }
    sections.add(section);
    length += added;
  }
  if (sections.isEmpty) {
    final first = items.first;
    final budget = maxLength - trailer.length - first.key.length - 8;
    if (budget <= 0) return trailer;
    final clipped = String.fromCharCodes(first.value.notes.runes.take(budget));
    return '## v${first.key}\n$clipped\n$trailer';
  }
  if (truncated) sections.add(trailer);
  return sections.join('\n');
}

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
    return _extractFeedContent(entry);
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
