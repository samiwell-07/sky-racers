shader_type spatial;
render_mode unshaded, skip_vertex_transform, blend_add, cull_disabled, depth_draw_never, fog_disabled, shadows_disabled;

#include "cabin.gdshaderinc"

// The canopy: covers the whole view, so nearly everything is worked out per corner. Only around the
// sun do fine scratches and dust light up, and only there do they cost anything.
// How hard it rains, and how far the drops on the glass have been blown back.
uniform float rain = 0.0;
uniform float blown = 0.0;

varying vec3 spot;
varying vec3 shine;

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 facing = normalize(mat3(MODEL_MATRIX) * NORMAL), n = normalize(mat3(to_world) * facing), v = mat3(to_world) * normalize(eye - spot);
	n = dot(n, v) < 0.0 ? -n : n;
	float rim = pow(1.0 - clamp(dot(n, v), 0.0, 1.0), 4.0);
	shine = surroundings(reflect(-v, n), 0.08) * (0.012 + 0.3 * rim);
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	vec3 color = shine;
	float toward = dot(mat3(to_world) * normalize(spot - eye), sun_dir);
	if (toward > 0.72) {
		float scratch = smoothstep(0.62, 0.95, texture(noise_map, spot.yx * vec2(9.0, 23.0) + spot.z * 7.0).r * 0.6 + texture(noise_map, spot.xy * 1.3 + spot.z).g * 0.4);
		color += sun_light * sun_share * scratch * (pow(toward, 14.0) * 0.045 + pow(toward, 220.0) * 0.25);
	}
	if (rain > 0.0) {
		// Drops creep back over the glass, joined by faster ones that leave a thin trail.
		for (int i = 0; i < 2; i++) {
			float cells = i == 0 ? 190.0 : 88.0, size = i == 0 ? 0.015 : 0.050, pace = i == 0 ? 0.35 : 1.0;
			vec2 q = vec2(atan(spot.x, spot.y + 0.25) * cells * 0.5, (spot.z - blown * pace) / size);
			vec2 cell = vec2(floor(q.x), 0.0);
			q.y += fract(sin(cell.x * 91.3 + float(i) * 17.0) * 437.5) * 31.0;
			cell.y = floor(q.y);
			vec3 h = fract(sin(vec3(dot(cell, vec2(127.1, 311.7)), dot(cell, vec2(269.5, 183.3)), dot(cell, vec2(113.5, 271.9)))) * 43758.5453);
			if (h.x > rain * (i == 0 ? 0.30 : 0.20)) {
				continue;
			}
			vec2 p = fract(q) - vec2(0.3 + 0.4 * h.y, 0.35 + 0.3 * h.z);
			float drop = length(p * vec2(1.0, i == 0 ? 1.0 : 0.55)) * (4.6 - h.z * 1.5), trail = i == 1 && p.y > 0.0 ? smoothstep(0.10, 0.02, abs(p.x)) * (0.6 - p.y) : 0.0;
			float body = smoothstep(1.0, 0.75, drop);
			// A drop is a tiny lens: bright below, dark above, with a spark of light.
			color += sky_light * (body * (0.03 + 0.17 * smoothstep(-0.1, 0.35, p.x + p.y)) + max(trail, 0.0) * 0.06 + smoothstep(0.35, 0.1, length(p * vec2(4.6) - vec2(0.3))) * body * 0.35);
		}
	}
	ALBEDO = color;
	ALPHA = 1.0;
}