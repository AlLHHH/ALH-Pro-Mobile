#version 460 core
#include <flutter/runtime_effect.glsl>

// 底座对已模糊的页面折射，移动镜面单独折射图标。文字始终在滤镜之外。
uniform vec2 inputSize;
uniform vec2 sizeFraction;
uniform float pressure;
uniform float flow;
uniform vec2 centerFraction;
uniform float bandFraction;
uniform float ior;
uniform float thickness;
uniform float dispersion;
uniform float softness;
uniform sampler2D background;
out vec4 fragColor;

// 光照始终使用屏幕坐标，只有读取纹理时转换 GLES 的纵轴。
vec4 readGlass(vec2 pixel, vec2 extent) {
  vec2 uv = clamp(pixel, vec2(0.5), extent - 0.5) / extent;
#ifdef IMPELLER_TARGET_OPENGLES
  uv.y = 1.0 - uv.y;
#endif
  return texture(background, uv);
}

// 部分 GLES 驱动给离屏图标绑定最近邻采样。显式插值弯曲区域，避免细线阶梯。
vec4 readInk(vec2 pixel, vec2 extent) {
  vec2 pos = pixel - 0.5;
  vec2 base = floor(pos) + 0.5;
  vec2 f = fract(pos);
  return mix(
    mix(readGlass(base, extent), readGlass(base + vec2(1.0, 0.0), extent), f.x),
    mix(readGlass(base + vec2(0.0, 1.0), extent), readGlass(base + vec2(1.0), extent), f.x),
    f.y
  );
}

void main() {
  vec2 extent = max(inputSize, vec2(1.0));
  vec2 coord = FlutterFragCoord().xy;
  vec2 size = max(extent * sizeFraction, vec2(0.001));
  vec2 p = coord - centerFraction * extent;
  float r = 0.5 * min(size.x, size.y);
  float room = 0.5 * size.x - r;
  float rx = max(0.0001, r - sign(p.x) * clamp(flow * r * 0.24, -room, room));
  vec2 axis = max(0.5 * size - vec2(rx, r), vec2(0.0));
  vec2 v = p - clamp(p, -axis, axis);
  v.x *= r / rx;
  float rho = length(v);
  vec2 grad = v * vec2(r / rx, 1.0) / max(0.001, rho);
  float slope = max(0.001, length(grad));
  vec2 outward = grad / slope;
  float inside = (r - rho) / slope;
  float band = max(0.001, r * bandFraction);
  if (inside <= 0.0 || inside >= band || pressure <= 0.0) {
    fragColor = readGlass(coord, extent);
    return;
  }

  // 两端的位移和导数均为零。图标的峰值约为半径的 6%，底座折射更深。
  float t = inside / band;
  float curve = 4.0 * t * (1.0 - t);
  float weight = pressure * curve * curve;
  float distance = r * thickness * (ior - 1.0) * 0.5 * weight;
  vec2 offset = outward * distance;
  vec2 center = coord - offset;
  vec4 ink = dispersion > 0.0 ? readInk(center, extent) : readGlass(center, extent);
  // 色散只在弧面最厚处出现，保持预乘透明度，不让透明底变成彩边。
  if (distance > 0.25 && dispersion > 0.0) {
    vec2 split = offset * dispersion;
    vec4 red = readInk(center + split, extent);
    vec4 blue = readInk(center - split, extent);
    ink = vec4(red.r, ink.g, blue.b, max(ink.a, max(red.a, blue.a)));
    float spread = r * softness * 0.25 * weight;
    if (spread > 0.5) {
      vec2 tangent = spread * vec2(-outward.y, outward.x);
      vec4 soft = (readGlass(center - tangent, extent) + readGlass(center + tangent, extent)) * 0.5;
      ink = mix(ink, soft, 0.16);
    }
  }
  fragColor = ink;
}
