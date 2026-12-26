import 'dart:ui' show FrameTiming;

/// Aggregate only frames Flutter actually rendered. Idle time between frames
/// is not rendering work and must not be counted as dropped frames.
class RenderStats {
  int _frames = 0, _over = 0, _slow = 0;
  int _build = 0, _raster = 0, _vsync = 0;
  int _minHz = 0, _maxHz = 0;

  void record(List<FrameTiming> timings, double refreshRate) {
    final hz = refreshRate.isFinite && refreshRate >= 1 && refreshRate <= 1000
        ? refreshRate
        : 60.0;
    final budget = (1000000 / hz).round();
    for (final frame in timings) {
      final build = frame.buildDuration.inMicroseconds;
      final raster = frame.rasterDuration.inMicroseconds;
      final vsync = frame.vsyncOverhead.inMicroseconds;
      if (build < 0 || raster < 0) continue;
      if (_frames == 0 || hz.round() < _minHz) _minHz = hz.round();
      if (hz.round() > _maxHz) _maxHz = hz.round();
      _frames++;
      if (build > budget || raster > budget) _over++;
      if (build >= 50000 || raster >= 50000) _slow++;
      if (build > _build) _build = build;
      if (raster > _raster) _raster = raster;
      if (vsync > _vsync) _vsync = vsync;
    }
  }

  Map<String, int>? take() {
    if (_frames == 0) return null;
    final values = {
      'frames': _frames,
      'minHz': _minHz,
      'maxHz': _maxHz,
      'over': _over,
      'slow': _slow,
      'buildUs': _build,
      'rasterUs': _raster,
      'vsyncUs': _vsync,
    };
    _frames = _over = _slow = _build = _raster = _vsync = 0;
    _minHz = _maxHz = 0;
    return values;
  }
}
