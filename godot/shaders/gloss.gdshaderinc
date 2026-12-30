// Shiny and worn materials for jets and the cockpit: sunlight, light from the sky and the ground,
// and reflections of both, using the same air colors as the rest of the world.
#include "air.gdshaderinc"

// 1 in sunlight, 0 behind a mountain; set from code for the whole object.
uniform float sun_share = 1.0;

varying float gloss_rough;
varying float gloss_metal;
varying vec3 gloss_color;

// What a surface sees in direction r: sky above, ground below, blurred by roughness.
vec3 surroundings(vec3 r, float rough) {
	vec3 up = normalize(vec3(r.x, abs(r.y) + 0.03 + rough * 0.4, r.z));
	vec3 sky = mix(air_color(up), sky_light, clamp(rough * 1.5, 0.0, 0.92));
	vec3 ground = sky_light * vec3(0.2, 0.21, 0.17) + sun_light * max(sun_dir.y, 0.0) * vec3(0.035, 0.036, 0.025) * sun_share;
	return mix(ground, sky, smoothstep(-0.12 - rough * 0.6, 0.1 + rough * 0.6, r.y));
}

// Light from everywhere but the sun. `n` and `view` (toward the eye) are in world space.
vec3 soft_light(vec3 albedo, float metal, float rough, vec3 n, vec3 view, float open) {
	vec3 f0 = mix(vec3(0.04), albedo, metal);
	float nv = clamp(dot(n, view), 0.0, 1.0);
	vec3 f = f0 + (max(vec3(1.0 - rough), f0) - f0) * pow(1.0 - nv, 5.0);
	vec3 diffuse = albedo * (1.0 - metal) * mix(sky_light * 0.32 + sun_light * max(sun_dir.y, 0.0) * 0.05 * sun_share, sky_light, 0.5 + 0.5 * n.y);
	return (diffuse + surroundings(reflect(-view, n), rough) * f * mix(1.0, 0.45, rough)) * open;
}

// Sunlight for one light: diffuse in xyz of `d`, highlight added to `s`.
void sun_on(vec3 n, vec3 l, vec3 v, vec3 color, inout vec3 d, inout vec3 s) {
	float nl = clamp(dot(n, l), 0.0, 1.0);
	if (nl <= 0.0) {
		return;
	}
	vec3 h = normalize(l + v);
	float nh = clamp(dot(n, h), 0.0, 1.0), nv = max(dot(n, v), 0.05), vh = clamp(dot(v, h), 0.0, 1.0);
	float a = max(gloss_rough * gloss_rough, 0.004), a2 = a * a, q = nh * nh * (a2 - 1.0) + 1.0;
	vec3 f0 = mix(vec3(0.04), gloss_color, gloss_metal), f = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
	float k = a * 0.5, shadowing = 1.0 / ((nl * (1.0 - k) + k) * (nv * (1.0 - k) + k));
	d += nl * color * (1.0 - gloss_metal) / PI;
	s += min(a2 / (PI * q * q) * shadowing * 0.25 * nl, 30.0) * f * color;
}
