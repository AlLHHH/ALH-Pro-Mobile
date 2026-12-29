#version 460 core
#include <flutter/runtime_effect.glsl>

// 用局部坐标绘制透明镜面，不再从图标纹理的透明度反推玻璃颜色。
uniform vec2 size;
uniform float flow;
uniform float pressure;
uniform float night;
uniform float tray;
out vec4 fragColor;

void main() {
  vec2 halfSize = size * 0.5;
  vec2 p = FlutterFragCoord().xy - halfSize;
  float r = min(halfSize.x, halfSize.y);
  float rx = r - sign(p.x) * clamp(flow * r * 0.24, r - halfSize.x, halfSize.x - r);
  vec2 edge = halfSize - vec2(rx, r);
  vec2 h = p - clamp(p, -edge, edge);
  h.x *= r / rx;
  float len = length(h);
  vec2 g = h * vec2(r / rx, 1.0) / max(0.001, len);
  float scale = max(length(g), 0.001);
  float d = (r - len) / scale;
  vec2 n = g / scale;

  // One narrow key reflection on the upper shoulder, with a weaker
  // return on the opposite edge. Leave the centre and glyphs clear.
  float lift = smoothstep(0.0, 1.0, pressure);
  vec2 light = normalize(vec2(-0.56 + 0.32 * flow, -0.94));
  float facing = dot(n, light);
  float x = p.x / size.x;
  float key = smoothstep(0.38, 1.0, facing);
  float sweep = 1.0 - smoothstep(0.0, 0.64, abs(x + 0.28 - 0.24 * flow));
  float bounce = smoothstep(0.65, 1.0, -facing) * smoothstep(0.05, 0.48, x);
  float glint = key * (0.24 + 0.76 * sweep) + 0.32 * bounce;
  float rim = 1.0 - smoothstep(0.08, 1.04 + 0.12 * lift, d);
  float feather = 1.0 - smoothstep(0.0, 2.65 + 0.7 * lift, d);
  float strength = mix(0.33 + 0.67 * lift, 0.75 - 0.20 * lift, tray);
  float label = smoothstep(-10.0, 6.5, p.y) * (1.0 - smoothstep(20.5, 27.0, p.y));
  float shade = (0.082 * rim + 0.052 * feather) * (1.0 - key);
  float alpha = shade * strength * (1.0 - 0.94 * label) * mix(1.0, 0.50, night);
  float silver = rim * (0.096 + 0.54 * glint) + feather * 0.076 * glint;
  float shine = silver * mix(1.0, 0.46, night) * strength * (1.0 - night * label);
  vec3 reflected = vec3(0.975, 0.991, 1.0);
  fragColor = vec4(reflected * shine, shine + alpha * (1.0 - shine));
}
