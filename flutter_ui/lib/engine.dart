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

const titles = ['图片放大', '视频补帧', '视频超分', '设置'];
const defaults = <String, dynamic>{
  'animations': true,
  'liquidGlass': true,
  'muteUpdates': false,
  'scale0': 0,
  'scale1': 0,
  'scale2': 0,
  'jpeg': 0,
  'export1': 2,
  'export2': 2,
  'lockConfirmed': false,
  'sourceMixPercent': 0,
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
// Restore only settings whose type and range match the controls and native
// job fields. A single damaged field must not prevent opening the other pages.
MapData readOptions(Object? text) {
  if (text is String) {
    try {
      final decoded = jsonDecode(text);
      if (decoded is MapData) return restoreOptions(decoded);
    } on FormatException {
      // Interrupted or obsolete preference. Use the normal first-run form.
    }
  }
  return {...defaults};
}

MapData restoreOptions(MapData saved) {
  const integers = {
    'scale0': (0, 2),
    'scale1': (0, 2),
    'scale2': (0, 2),
    'jpeg': (0, 1),
    'export1': (0, 3),
    'export2': (0, 3),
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
  final options = {...defaults};
  for (final key in defaults.keys) {
    final value = saved[key];
    if (value is bool && defaults[key] is bool) options[key] = value;
    final bounds = integers[key] ?? fractions[key];
    if (bounds != null &&
        value is num &&
        (value is int || fractions.containsKey(key)) &&
        value >= bounds.$1 &&
        value <= bounds.$2) {
      options[key] = value;
    }
  }
  // Earlier versions saved the entire form, including the implicit 40% mix.
  // A distinct key keeps a new, explicitly selected 40% across restarts.
  final legacy = saved['sourceMix'];
  final mix = saved['sourceMixPercent'] ?? (legacy == 40 ? 0 : legacy);
  options['sourceMixPercent'] = mix is int ? mix.clamp(0, 75) : 0;
  return options;
}

MapData snapshot(int page, MapData prefs, MapData x, List<MapData> files) {
  final scale = 2 + (x['scale$page'] as int);
  final half = prefs['rife'] == 0 && prefs['quality'] == 2;
  return {
    'page': page,
    'files': [for (final f in files) f['uri']],
    'jpeg': x['jpeg'] == 1,
    if (page == 0) ...{
      'photoModel': prefs['photoModel'],
      'repair': prefs['repair'],
    },
    'spec': {
      if (page != 1) 'UpscaleScale': scale,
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
        'ExportQuality': x['export$page'],
        'HighQuality': (x['export$page'] as int) >= 2,
      },
      if (page == 2) ...{
        'UpscaleModel': prefs['videoModel'],
        'SourceMix': x['sourceMixPercent'],
      },
      if (page == 1) ...{
        'InterpFactor': scale,
        'InterpEngine': prefs['engine'],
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
