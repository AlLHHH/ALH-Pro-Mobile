#version 460 core
#include <flutter/runtime_effect.glsl>

// 用局部坐标绘制透明镜面，不再从图标纹理的透明度反推玻璃颜色。
uniform vec2 size;
uniform float flow;
uniform float pressure;
uniform float night;
uniform float tray;
out vec4 fragColor;

float lobe(float x) {
  return exp(-x * x);
}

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

  // 玻璃中间通透，曲率集中在约 5dp 宽的弧面。左右方向的光斑跟随手指。
  float band = min(r * 0.37, 5.3 + 1.3 * pressure);
  float curve = 1.0 - smoothstep(0.0, band, d);
  float body = clamp(0.5 - p.y / size.y, 0.0, 1.0);
  float label = smoothstep(-10.0, 6.5, p.y) * (1.0 - smoothstep(20.5, 27.0, p.y));
  vec2 light = normalize(vec2(-0.61 + 0.52 * flow, -0.88));
  float direction = dot(n, light);
  float key = lobe((1.0 - direction) * 4.5);
  float bounce = lobe((1.0 + direction) * 5.6);
  float glint = key + 0.78 * bounce;
  float width = 0.73 + 0.19 * pressure;
  float rim = 1.0 - smoothstep(width * 0.52, width + 0.46, d);
  float focus = lobe((d - 1.65) / 1.12);
  float side = 1.0 - abs(n.y);
  float flare = lobe((p.x / size.x + 0.23 - flow * 0.21) * 5.8);
  float crown = flare * max(-n.y, 0.0);
  float gleam = max(glint, crown);
  float floorLight = max(n.y, 0.0) * lobe((p.x / size.x - 0.14 + flow * 0.15) * 4.5);
  float softness = 1.0 - smoothstep(0.0, 9.0, d);

  // 分别求出透过弧面看到的明暗与反射的白光，按预乘透明度叠加。
  float strength = mix(0.36 + 0.64 * pressure, 0.89 - 0.54 * pressure, tray);
  float shade = (0.07 + 0.055 * side) * focus * (1.0 - 0.78 * gleam);
  shade += 0.16 * rim * (1.0 - gleam);
  shade += (0.055 + 0.06 * pressure) * softness * (1.0 - 0.8 * gleam);
  shade *= mix(1.0, 0.65, tray);
  float silver = rim * (0.18 + 0.8 * gleam + 0.38 * floorLight);
  silver += curve * (0.04 + 0.26 * gleam + 0.13 * floorLight);
  silver += softness * (0.16 * crown + 0.065 * glint);
  silver += (0.072 + 0.09 * pressure) * body * body;

  // 高光在文字高度轻轻退开，防止从字下掠过时出现明暗闪烁。
  float alpha = shade * (1.0 - 0.94 * label) * strength;
  float shine = clamp(silver * mix(1.0, 0.54, night), 0.0, 1.0);
  // Soften only the narrow rim. Keep the original broad reflection and refraction.
  shine *= (1.0 - 0.5 * rim) * strength * (1.0 - night * label * 0.985);
  vec3 reflected = mix(vec3(1.0), vec3(0.81, 0.94, 1.0), side * curve * 0.58);
  fragColor = vec4(reflected * shine, shine + alpha * (1.0 - shine));
}
