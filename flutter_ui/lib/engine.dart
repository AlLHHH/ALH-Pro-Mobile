import 'dart:convert';
import 'package:flutter/services.dart';

typedef MapData = Map<String, dynamic>;

class Engine {
  static const channel = MethodChannel('alh/mobile');
  Future<dynamic> call(String action, [Object? data]) async {
    final text = await channel.invokeMethod<String>(
      action,
      jsonEncode(data ?? {}),
    );
    return text == null ? null : jsonDecode(text);
  }

  Future<dynamic> native(String action, [Object? data]) =>
      channel.invokeMethod(action, data);
}

const titles = ['图片放大', '视频补帧', '视频超分', '运动模糊', '设置'];
const motionBlurPage = 3;
final settingsPage = titles.length - 1;
const blurAlgorithms = ['快速', '高质量 (ALH)'];
const blurDirections = ['向前', '向后', '前后'];
const videoTiles = [0, 128, 256, 384, 512];
// 智能去重显示顺序：保守 · 均衡 · 激进；后端仍沿用 0=均衡、1=激进、2=保守。
const smartOptions = ['保守', '均衡', '激进'];
const smartValues = [2, 0, 1];
// 超分模型显示顺序严格按主权重(.bin)字节数升序排列，同时确保「动漫轻量」在「动漫」之前；
// values 保持既有持久化 ID 不变，避免老版本用户设置错位。
const photoModelOptions = ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '降噪修复', '超高清'];
const photoModelDetails = [
  'ArtCNN C4F32_DS',
  'NomosUni SPAN',
  '2xNomosUni Compact',
  'realesr-animevideov3',
  'realesr-general-x4v3',
  '4xLSDIRCompactR3',
  'Real-CUGAN denoise3x',
  'Real-ESRGAN x4plus',
];
const photoModelValues = [5, 6, 7, 1, 0, 2, 3, 4];
const photoModelBadges = [null, null, '仅限2×', null, null, null, null, null];
const videoModelOptions = ['动漫轻量', '写实', '实拍', '动漫', '通用', '细节', '降噪修复'];
const videoModelDetails = [
  'ArtCNN C4F32_DS',
  'NomosUni SPAN',
  '2xNomosUni Compact',
  'realesr-animevideov3',
  'realesr-general-x4v3',
  '4xLSDIRCompactR3',
  'Real-CUGAN denoise3x',
];
const videoModelValues = [3, 5, 6, 1, 0, 2, 7];
const videoModelBadges = [null, null, '仅限2×', null, null, null, null];
const videoCodecOptions = ['自动', 'H.264', 'H.265', 'AV1'];
const videoBitrateOptions = [
  '自动', '2 Mbps', '4 Mbps', '6 Mbps', '8 Mbps', '12 Mbps', '16 Mbps',
  '20 Mbps', '30 Mbps', '40 Mbps', '50 Mbps', '60 Mbps', '80 Mbps',
  '100 Mbps', '150 Mbps',
];
const videoBitrateValues = [
  0, 2000, 4000, 6000, 8000, 12000, 16000, 20000, 30000, 40000, 50000,
  60000, 80000, 100000, 150000,
];
const videoBitrateModeOptions = ['自动', '动态 VBR', '恒定 CBR', '画质优先 CQ'];
const videoGopOptions = ['1 秒', '2 秒', '3 秒', '5 秒', '10 秒'];
const videoGopValues = [1, 2, 3, 5, 10];
const videoQualityOptions = ['高', '极高', '自定义'];
// Stored IDs are shared with native jobs. 0 and 1 were retired in 1.2.3.
const highQualityId = 2;
const ultraQualityId = 3;

int exportQuality(MapData form, int page) {
  final level = form['export$page'];
  return level is int && level == ultraQualityId ? ultraQualityId : highQualityId;
}

const videoBitratePresets = [
  2000, 4000, 6000, 8000, 12000, 16000, 20000, 30000,
  40000, 50000, 60000, 80000, 100000, 150000,
];
const videoBitrateMinKbps = 500;
const videoBitrateMaxKbps = 250000;
const videoBitrateDefaultCustomKbps = 20000;

/// 统一输入框、确认按钮和列表的精度，重新应用时保留到 1 kbps。
String bitrateMbpsText(int kbps) => (kbps / 1000)
    .toStringAsFixed(3)
    .replaceFirst(RegExp(r'\.?0+$'), '');

String formatBitrateMbps(int kbps) => '${bitrateMbpsText(kbps)} Mbps';

/// 解析用户输入的 Mbps 字符串（支持 `0.5 ~ 250`，允许可选 `Mbps`/`M` 后缀）。
int? parseBitrateMbps(String raw) {
  final cleaned = raw.trim().replaceFirst(
    RegExp(r'\s*(mbps|m)$', caseSensitive: false),
    '',
  );
  if (cleaned.isEmpty) return null;
  final value = double.tryParse(cleaned);
  if (value == null || !value.isFinite) return null;
  if (value < videoBitrateMinKbps / 1000.0 ||
      value > videoBitrateMaxKbps / 1000.0) {
    return null;
  }
  return (value * 1000).round().clamp(videoBitrateMinKbps, videoBitrateMaxKbps);
}

/// 读取某视频页当前生效的自定义目标码率（kbps；0 表示自动）。
int resolvedVideoBitrateKbps(MapData x, int page) {
  final direct = x['bitrateKbps$page'];
  if (direct is int) {
    if (direct == 0) return 0;
    if (direct >= videoBitrateMinKbps && direct <= videoBitrateMaxKbps) {
      return direct;
    }
  }
  final legacyIdx = x['bitrate$page'];
  if (legacyIdx is int &&
      legacyIdx >= 0 &&
      legacyIdx < videoBitrateValues.length) {
    return videoBitrateValues[legacyIdx];
  }
  return 0;
}

const _legacyDefaults = <String, dynamic>{
  'animations': true,
  'reduceMotionWhileProcessing': false,
  'liquidGlass': true,
  'sliderBounce': true,
  'swipePages': false,
  'hideHelp': false,
  'muteUpdates': false,
  'scale0': 0,
  'scale1': 0,
  'scale2': 0,
  'jpeg': 0,
  'export1': 2,
  'export2': 2,
  'videoTile': 0,
  'keepAudio': true,
  'lockConfirmed': false,
  'scene': true,
  'sceneCut': 40,
  'dedup': false,
  'mode': 0,
  'smart': 0,
  'anime': 0,
  'algo': 0,
  'fps': 12,
  'align': true,
  'protect': true,
  'sad': 3,
  'ssim': .97,
  'hi': 12,
  'lo': 5,
  'frac': .33,
  'thr': .01,
  'denoise': 0,
  'clarity': 0,
  'sharpen': 0,
  'unsharp': 0,
  'dehaze': 0,
  'detail': 0,
  'deblur': 0,
};
const defaultJpegQuality = 92;
const defaults = <String, dynamic>{
  ..._legacyDefaults,
  'jpegQuality': defaultJpegQuality,
  'videoSharpen': 0,
  'blurAlgorithm': 0,
  'blurRate': 50,
  'blurBlend': 80,
  'blurDirection': 2,
  'blurKeepAudio': true,
  'export3': 2,
  'codec1': 0,
  'codec2': 0,
  'codec3': 0,
  'bitrate1': 0,
  'bitrate2': 0,
  'bitrate3': 0,
  'bitrateKbps1': 0,
  'bitrateKbps2': 0,
  'bitrateKbps3': 0,
  'lastBitrateKbps1': videoBitrateDefaultCustomKbps,
  'lastBitrateKbps2': videoBitrateDefaultCustomKbps,
  'lastBitrateKbps3': videoBitrateDefaultCustomKbps,
  'bitrateMode1': 0,
  'bitrateMode2': 0,
  'bitrateMode3': 0,
  'gop1': 1,
  'gop2': 1,
  'gop3': 1,
};

// Restore only settings whose type and range match the controls and native
// job fields. A single damaged field must not prevent opening the other pages.
MapData readOptions(Object? text) {
  if (text is String) {
    try {
      final decoded = jsonDecode(text);
      if (decoded is MapData) return {...defaults, ...restoreOptions(decoded)};
    } on FormatException {
      // Interrupted or obsolete preference. Use the normal first-run form.
    }
  }
  return {...defaults};
}

MapData restoreOptions(MapData saved) {
  const integers = {
    'blurAlgorithm': (0, 1),
    'blurRate': (0, 100),
    'blurBlend': (0, 100),
    'blurDirection': (0, 2),
    'export3': (highQualityId, ultraQualityId),
    'scale0': (0, 2),
    'scale1': (0, 2),
    'scale2': (0, 2),
    'jpeg': (0, 1),
    'jpegQuality': (1, 100),
    'videoSharpen': (0, 100),
    'export1': (highQualityId, ultraQualityId),
    'export2': (highQualityId, ultraQualityId),
    'codec1': (0, 3),
    'codec2': (0, 3),
    'codec3': (0, 3),
    'bitrate1': (0, 14),
    'bitrate2': (0, 14),
    'bitrate3': (0, 14),
    'lastBitrateKbps1': (videoBitrateMinKbps, videoBitrateMaxKbps),
    'lastBitrateKbps2': (videoBitrateMinKbps, videoBitrateMaxKbps),
    'lastBitrateKbps3': (videoBitrateMinKbps, videoBitrateMaxKbps),
    'bitrateMode1': (0, 3),
    'bitrateMode2': (0, 3),
    'bitrateMode3': (0, 3),
    'gop1': (0, 4),
    'gop2': (0, 4),
    'gop3': (0, 4),
    'videoTile': (0, 4),
    'sceneCut': (0, 100),
    'mode': (0, 2),
    'smart': (0, 2),
    'anime': (0, 4),
    'algo': (0, 3),
    'hi': (4, 24),
    'lo': (2, 10),
    'denoise': (0, 3),
    'clarity': (0, 100),
    'sharpen': (0, 100),
    'unsharp': (0, 100),
    'dehaze': (0, 100),
    'detail': (0, 100),
    'deblur': (0, 100),
  };
  const fractions = {
    'fps': (1.0, 120.0),
    'sad': (.5, 10.0),
    'ssim': (.9, .999),
    'frac': (.1, .6),
    'thr': (.001, .5),
  };
  // Preserve the exact field set of a complete pre-encoding archive on
  // round-trip. readOptions supplies the new defaults when opening the form.
  final legacy = saved.length == _legacyDefaults.length &&
      _legacyDefaults.keys.every(saved.containsKey);
  final options = {...(legacy ? _legacyDefaults : defaults)};
  for (final key in defaults.keys) {
    final value = saved[key];
    if (value is bool && defaults[key] is bool) options[key] = value;
    if ((key == 'bitrateKbps1' ||
            key == 'bitrateKbps2' ||
            key == 'bitrateKbps3') &&
        value is int) {
      if (value == 0 ||
          (value >= videoBitrateMinKbps && value <= videoBitrateMaxKbps)) {
        options[key] = value;
      }
      continue;
    }
    final bounds = integers[key] ?? fractions[key];
    if (bounds != null &&
        value is num &&
        (value is int || fractions.containsKey(key)) &&
        value >= bounds.$1 &&
        value <= bounds.$2) {
      options[key] = value;
    }
  }
  if (!legacy) {
    for (final page in [1, 2, motionBlurPage]) {
      final hasDirect = saved.containsKey('bitrateKbps$page');
      final legacyIdx = saved['bitrate$page'];
      if (!hasDirect &&
          legacyIdx is int &&
          legacyIdx >= 1 &&
          legacyIdx < videoBitrateValues.length) {
        final migrated = videoBitrateValues[legacyIdx];
        options['bitrateKbps$page'] = migrated;
        options['lastBitrateKbps$page'] = migrated;
      } else {
        final current = options['bitrateKbps$page'] as int? ?? 0;
        if (current > 0 && !saved.containsKey('lastBitrateKbps$page')) {
          options['lastBitrateKbps$page'] = current;
        }
      }
    }
  }
  return options;
}

// The native preference, not the extras map, owns the algorithm choice.
int interpolationEngine(Object? value, {bool hasAlh = true}) =>
    hasAlh && value is int && value == 1 ? 1 : 0;

int videoModel(Object? value) =>
    value is int && value >= 0 && value <= 7 ? (value == 4 ? 3 : value) : 0;

const photoCompactModel = 7;
const videoCompactModel = 6;
bool is2xOnlyModel(int page, MapData prefs) =>
    (page == 0 && prefs['photoModel'] == photoCompactModel) ||
    (page == 2 && videoModel(prefs['videoModel']) == videoCompactModel);

MapData snapshot(int page, MapData prefs, MapData x, List<MapData> files) {
  if (page < 0 || page >= settingsPage) {
    throw RangeError.range(page, 0, settingsPage - 1, 'page');
  }
  final rawScale = page == motionBlurPage ? 1 : 2 + (x['scale$page'] as int);
  final scale = is2xOnlyModel(page, prefs) ? 2 : rawScale;
  final half = prefs['rife'] == 0 && prefs['quality'] == 2;
  return {
    'page': page,
    'files': [for (final f in files) f['uri']],
    if (page == 0) ...{
      'jpeg': x['jpeg'] == 1,
      if (x['jpeg'] == 1) 'jpegQuality': x['jpegQuality'] ?? defaultJpegQuality,
      'photoModel': prefs['photoModel'],
      'repair': prefs['repair'],
    },
    'spec': {
      if (page == 0 || page == 2) 'UpscaleScale': scale,
      if (page == motionBlurPage) ...{
        'BlurAlgorithm': x['blurAlgorithm'],
        'BlurRate': x['blurRate'],
        'BlurBlend': x['blurBlend'],
        'BlurDirection': x['blurDirection'],
        'KeepAudio': x['blurKeepAudio'],
      },
      if (page == 0)
        for (final k in [
          'denoise',
          'sharpen',
          'clarity',
          'unsharp',
          'dehaze',
          'detail',
          'deblur',
        ])
          k[0].toUpperCase() + k.substring(1): x[k],
      if (page != 0) ...{
        'VfrMode': 1,
        'ExportQuality': exportQuality(x, page),
        'VideoCodec': x['codec$page'] ?? 0,
        'VideoBitrateKbps': resolvedVideoBitrateKbps(x, page),
        'VideoBitrateMode': x['bitrateMode$page'] ?? 0,
        'VideoKeyFrameSec': videoGopValues[x['gop$page'] ?? 1],
        'HighQuality': true, // Legacy export flag, separate from the blur algorithm.
      },
      if (page == 2) ...{
        'Sharpen': x['videoSharpen'] ?? 0,
        'UpscaleModel': videoModel(prefs['videoModel']),
        'UpscaleTileSize': videoTiles[x['videoTile'] as int],
        'KeepAudio': x['keepAudio'],
      },
      if (page == 1) ...{
        'InterpFactor': scale,
        'InterpEngine': interpolationEngine(prefs['engine']),
        'AlhTier': prefs['tier'],
        'RifeModel': prefs['rife'],
        'RifeQuality': prefs['quality'] == 1 ? 1 : 0,
        'RifeHalfResFlow': half ? 1 : 0,
        'SceneCutEnabled': x['scene'],
        'SceneCut': x['sceneCut'],
        'Dedup': x['dedup'],
        'DedupLevel': x['mode'],
        'DedupSmart': x['smart'],
        'DedupAnime': x['anime'],
        'DedupFps': x['fps'],
        'DedupAlgo': x['algo'],
        'DedupPhaseAlign': x['align'],
        'DedupSadThr': x['sad'],
        'DedupSsimThr': x['ssim'],
        'DedupProtectSmallMotion': x['protect'],
        'DedupHi': x['hi'],
        'DedupLo': x['lo'],
        'DedupFrac': x['frac'],
        'DedupSceneThr': x['thr'],
      },
    },
  };
}
