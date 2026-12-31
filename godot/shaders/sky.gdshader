shader_type sky;

#include "air.gdshaderinc"

uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float cirrus = 0.5;
uniform float night = 0.0;
uniform vec2 drift = vec2(0.0);

float star_field(vec3 dir) {
	vec3 p = dir * 190.0, cell = floor(p);
	vec3 h = fract(sin(vec3(dot(cell, vec3(127.1, 311.7, 74.7)), dot(cell, vec3(269.5, 183.3, 246.1)), dot(cell, vec3(113.5, 271.9, 124.6)))) * 43758.5453);
	float d = length(fract(p) - 0.5 - (h - 0.5) * 0.6);
	return step(0.985, h.x) * smoothstep(0.16, 0.02, d) * (0.3 + h.y);
}

void sky() {
	vec3 dir = EYEDIR;
	// Above most of the air the sky turns dark blue, then black, with a bright band at the horizon.
	float eye_high = AT_CUBEMAP_PASS ? 0.0 : max(POSITION.y, 0.0), above = exp(-max(eye_high - 1500.0, 0.0) / 13000.0);
	vec3 col = air_color(dir);
	if (eye_high > 1500.0) {
		vec3 edge = dir;
		edge.y = max(dir.y, 0.0) * 0.6 + 0.035 + 0.055 * smoothstep(1500.0, 11000.0, eye_high);
		vec3 band = air_color(normalize(edge));
		float up = smoothstep(-0.01, 0.16, dir.y);
		col = mix(band, mix(col, band, 1.0 - above * 0.5), up * 0.6);
		col *= mix(1.0, above + (1.0 - above) * exp(-max(dir.y, 0.0) * 6.0), smoothstep(0.0, 0.12, dir.y));
	}
	float toward = dot(dir, sun_dir);
	if (dir.y > -0.02) {
		// High, thin ice clouds.
		if (cirrus > 0.0 && dir.y > 0.02) {
			vec2 p = dir.xz / (dir.y + 0.12) * 0.32 + drift;
			float n = texture(noise_map, p * vec2(0.35, 1.1)).r * 0.55 + texture(noise_map, p * vec2(1.1, 3.1) + 0.3).g * 0.3 + texture(noise_map, p * vec2(3.0, 6.0)).b * 0.15;
			float veil = smoothstep(0.52, 0.85, n) * cirrus * smoothstep(0.02, 0.2, dir.y) * (1.0 - smoothstep(6000.0, 9500.0, eye_high));
			vec3 glow = sun_light * (0.16 + 0.5 * pow(max(toward, 0.0), 8.0)) + sky_light * 0.6;
			col = mix(col, glow, veil * 0.55);
		}
		col += vec3(star_field(dir)) * night * smoothstep(0.0, 0.25, dir.y);
		if (!AT_CUBEMAP_PASS) {
			// The sun's disc, a little larger than real because screens can't be as bright.
			col += sun_light * 26.0 * smoothstep(0.99985, 0.99994, toward);
		}
	}
	COLOR = col;
}
