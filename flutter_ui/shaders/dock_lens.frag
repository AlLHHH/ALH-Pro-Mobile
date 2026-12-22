#include <flutter/runtime_effect.glsl>
uniform vec2 uSize;
uniform vec2 uCenter;
uniform vec2 uHalf;
uniform float uDepth;
uniform float uBend;
uniform float uQuarterPixel;
uniform vec3 uTint;
uniform vec3 uInk;
uniform sampler2D uIcons;
out vec4 fragColor;

void main() {
    vec2 pixel = FlutterFragCoord().xy;
    vec2 p = pixel - uCenter;
    float radius = min(uHalf.x, uHalf.y);
    vec2 n = p - vec2(clamp(p.x, radius-uHalf.x, uHalf.x-radius), 0.0);
    float d = clamp(length(n) / radius, 0.0, 1.0);
    // Pin the optical axis to the icon centre. Fall off over a wide band so
    // the image meets the native icon at the boundary without a doubled edge.
    float lens = 1.0 - smoothstep(0.22, 0.96, d);
    vec2 ray = p + vec2(0.0, 9.0);
    float trailing = clamp(-p.x / uHalf.x, -1.0, 1.0) * uBend;
    vec2 magnification = vec2(0.097 + 0.046 * trailing, 0.098) * uDepth;
    vec2 uv = (pixel - ray * magnification * lens) / uSize;
#ifdef IMPELLER_TARGET_OPENGLES
    uv.y = 1.0 - uv.y;
#endif
    // Each output pixel covers four samples of the supersampled icon mask.
    vec2 t = vec2(uQuarterPixel) / uSize;
    float alpha = 0.25 * (texture(uIcons, uv + t).a + texture(uIcons, uv - t).a +
        texture(uIcons, uv + vec2(t.x, -t.y)).a + texture(uIcons, uv - vec2(t.x, -t.y)).a);
    float edge = smoothstep(0.72, 1.0, d) * (0.048 + 0.016 * trailing);
    vec3 glass = mix(uTint, uInk, uDepth * edge);
    float coverage = smoothstep(0.0, 0.35, uDepth) * (1.0 - smoothstep(0.76, 1.0, d));
    fragColor = vec4(mix(glass, uInk, alpha) * coverage, coverage);
}
