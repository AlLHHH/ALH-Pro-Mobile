#version 460 core
#include <flutter/runtime_effect.glsl>

// The only input is the dock's own icon/label layer. No global coordinates,
// viewport-size guesses or copies of the screen behind the floating bar.
uniform vec2 inputSize;
uniform vec2 sizeFraction;
uniform float pressure;
uniform float flow;
uniform vec2 centerFraction;
uniform float bandFraction;
uniform float topFraction;
uniform float sideFraction;
uniform sampler2D background;
out vec4 fragColor;

void main() {
  vec2 coord = FlutterFragCoord().xy;
  vec2 uv = coord / inputSize;
  vec2 size = inputSize * sizeFraction;
  vec2 p = coord - centerFraction * inputSize;
  float r = 0.5 * min(size.x, size.y);
  float room = 0.5 * size.x - r;
  float rx = r - sign(p.x) * clamp(flow * r * 0.24, -room, room);
  vec2 axis = max(0.5 * size - vec2(rx, r), vec2(0.0));
  vec2 v = p - clamp(p, -axis, axis);
  v.x *= r / rx;
  float rho = length(v);
  // The same asymmetric ellipse as the painted outline. Project its
  // implicit radius to physical pixels along the actual surface normal.
  vec2 gradient = v * vec2(r / rx, 1.0) / max(0.001, rho);
  float slope = max(0.001, length(gradient));
  vec2 normal = gradient / slope;
  float inside = (r - rho) / slope;
  float band = r * bandFraction;
#ifdef IMPELLER_TARGET_OPENGLES
  uv.y = 1.0 - uv.y;
  normal.y = -normal.y;
#endif
  // Leave the face and exterior untouched. The inner ray reaches maximum
  // displacement at the outline itself. Blend the two rays at the final
  // physical pixel, never fade the displacement on approach to the rim.
  if (inside >= band || inside <= -0.5) {
    fragColor = texture(background, uv);
    return;
  }
  vec2 original = uv;
  float t = clamp(1.0 - inside / band, 0.0, 1.0);
  float strength = r * mix(topFraction, sideFraction, normal.x * normal.x);
  uv -= pressure * normal * (strength * t * t) / inputSize;
  uv = clamp(uv, 0.5 / inputSize, 1.0 - 0.5 / inputSize);
  // Some GLES drivers give runtime effects a nearest-neighbour sampler.
  // Interpolate four texel centres explicitly to avoid steps on fine strokes.
  vec2 texel = uv * inputSize - 0.5;
  vec2 f = fract(texel);
  vec2 base = floor(texel) + 0.5;
  vec4 row0 = mix(texture(background, base / inputSize),
                  texture(background, (base + vec2(1.0, 0.0)) / inputSize), f.x);
  vec4 row1 = mix(texture(background, (base + vec2(0.0, 1.0)) / inputSize),
                  texture(background, (base + vec2(1.0)) / inputSize), f.x);
  vec4 bent = mix(row0, row1, f.y);
  fragColor = inside >= 0.5 ? bent :
      mix(texture(background, original), bent, inside + 0.5);
}
