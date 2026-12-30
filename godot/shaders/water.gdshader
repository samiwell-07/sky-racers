shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"

// RG = slope of the waves, B = their height, A = fine noise for foam. Repeats seamlessly.
uniform sampler2D wave_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float wave_strength = 1.0;
uniform float now = 0.0;

varying vec3 world_pos;

// Long swell; the ripples are only in the shading.
float swell(vec2 p) {
	return sin(dot(p, vec2(0.021, 0.034)) + now * 0.62) * 0.55 + sin(dot(p, vec2(-0.047, 0.026)) + now * 0.81) * 0.3 + sin(dot(p, vec2(0.012, -0.071)) + now * 0.97) * 0.2;
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float near = 1.0 - smoothstep(900.0, 2200.0, length(world_pos - CAMERA_POSITION_WORLD));
	float lift = swell(world_pos.xz) * COLOR.g * near * wave_strength;
	VERTEX.y += lift;
	world_pos.y += lift;
}

void fragment() {
	vec3 to_eye = CAMERA_POSITION_WORLD - world_pos;
	float dist = length(to_eye);
	vec3 view = to_eye / dist;
	// Edge smoothing can read colors from just outside a triangle, far beyond 0..1.
	float open = clamp(COLOR.g, 0.0, 1.0), depth = clamp(COLOR.r, 0.0, 1.0), bank = clamp(COLOR.b, 0.0, 1.0);
	vec2 p = world_pos.xz;

	// Three sizes of waves moving in different directions; small ones fade with distance.
	vec4 a = texture(wave_map, p / 310.0 + vec2(0.0052, 0.0081) * now);
	vec4 b = texture(wave_map, p.yx / 97.0 + vec2(-0.017, 0.012) * now);
	vec4 c = texture(wave_map, p / 23.0 + vec2(0.031, -0.043) * now);
	float fine = 1.0 - smoothstep(60.0, 900.0, dist), middle = 1.0 - smoothstep(900.0, 6000.0, dist);
	vec2 tilt = ((a.xy - 0.5) * 0.42 + (b.yx - 0.5) * 0.36 * middle) * mix(0.3, 1.0, open) + (c.xy - 0.5) * 0.3 * fine * mix(0.55, 1.0, open);
	// Rivers and lakes lie almost still, which is what makes them a mirror.
	tilt *= wave_strength * mix(0.34, 1.0, open);
	vec3 n = normalize(vec3(-tilt.x, 1.0, -tilt.y));
	// Waves facing away are hidden behind others: never let the reflection look into the water.
	n = normalize(n + view * max(0.0, 0.06 - dot(n, view)));

	float lit = sun_visible(world_pos);
	float facing = clamp(dot(n, view), 0.0, 1.0);
	float mirror = 0.02 + 0.98 * pow(1.0 - facing, mix(3.0, 5.0, open)) * mix(1.0, 0.72, smoothstep(300.0, 4000.0, dist) * open);
	mirror = max(mirror, mix(0.13, 0.02, open));
	vec3 r = reflect(-view, n);
	r.y = abs(r.y) + 0.02;
	r = normalize(r);
	vec3 sky = air_color(r);
	// Mountains and shores mirror in the water: follow the reflected view over the height map.
	if (shade_area.z > 0.0 && mirror > 0.03 && r.y < 0.75) {
		vec3 line = normalize(mix(reflect(-view, vec3(0.0, 1.0, 0.0)), r, mix(0.6, 0.35, open)));
		float step_size = 55.0, along = 40.0;
		for (int i = 0; i < 12; i++) {
			vec3 q = world_pos + line * along;
			vec2 uv = (q.xz - shade_area.xy) / shade_area.z;
			vec2 land = textureLod(shade_map, uv, 0.0).rg;
			float above = land.x - q.y;
			if (above > 0.0) {
				// The slope there, from its neighbours; green low down, then rock, then snow.
				const float cell = 1.0 / 384.0;
				vec2 rise = vec2(textureLod(shade_map, uv + vec2(cell, 0.0), 0.0).r, textureLod(shade_map, uv + vec2(0.0, cell), 0.0).r) - land.x;
				vec3 m = normalize(vec3(-rise.x, shade_area.z * cell, -rise.y));
				vec3 tone = mix(vec3(0.07, 0.085, 0.03), vec3(0.15, 0.145, 0.135), smoothstep(0.1, 0.4, 1.0 - m.y + smoothstep(150.0, 500.0, q.y) * 0.3));
				tone = mix(tone, vec3(0.7), smoothstep(560.0, 760.0, q.y) * smoothstep(0.45, 0.8, m.y));
				float bright = smoothstep(-14.0, 14.0, land.x - land.y + 6.0) * clamp(dot(m, sun_dir), 0.0, 1.0);
				vec3 seen = tone * (sky_light * (0.55 + 0.45 * m.y) + sun_light * bright);
				seen = mix(seen, haze_color(world_pos, q), haze_amount(world_pos, q));
				vec2 inside = smoothstep(vec2(0.0), vec2(0.04), uv) * smoothstep(vec2(0.0), vec2(0.04), 1.0 - uv);
				sky = mix(sky, seen, smoothstep(0.0, 14.0 + along * 0.02, above) * inside.x * inside.y);
				break;
			}
			along += step_size;
			step_size *= 1.32;
		}
	}

	vec3 light_in = sky_light + sun_light * max(sun_dir.y, 0.0) * 0.32 * (0.25 + 0.75 * lit);
	vec3 deep = mix(vec3(0.012, 0.05, 0.062), vec3(0.004, 0.02, 0.036), open);
	vec3 shallow = mix(vec3(0.075, 0.125, 0.1), vec3(0.05, 0.17, 0.16), open);
	vec3 body = mix(shallow, deep, 1.0 - exp(-depth * 7.0)) * light_in;
	// Light shining through the crests.
	body += vec3(0.02, 0.09, 0.08) * light_in * max(0.0, a.z + b.z - 1.05) * open;

	float crest = smoothstep(0.74, 0.92, (a.z * 0.55 + b.z * 0.45) + (c.a - 0.5) * 0.24) * open * middle;
	float shore = smoothstep(0.35, 0.95, bank + (b.z - 0.5) * 0.7 + (c.a - 0.5) * 0.7);
	float foam = clamp(crest * 0.7 * wave_strength + shore * mix(0.14, 0.65, smoothstep(0.0, 0.3, open)), 0.0, 1.0);

	vec3 color = mix(body, sky, mirror) * (1.0 - foam) + vec3(0.82) * foam * (sky_light + sun_light * clamp(dot(n, sun_dir), 0.0, 1.0) * lit);

	// The sun's glitter. Far away each pixel covers many waves, so it spreads out.
	float glitter = mix(0.1, 0.24, smoothstep(50.0, 3500.0, dist));
	vec3 h = normalize(sun_dir + view);
	float nl = clamp(dot(n, sun_dir), 0.0, 1.0), nh = clamp(dot(n, h), 0.0, 1.0), nv = max(facing, 0.05), vh = clamp(dot(view, h), 0.0, 1.0);
	float a2 = glitter * glitter * glitter * glitter + 0.0004, d = nh * nh * (a2 - 1.0) + 1.0;
	float fresnel = 0.02 + 0.98 * pow(1.0 - vh, 5.0);
	color += min(a2 / (PI * d * d) * fresnel / (4.0 * max(nv, nl) + 0.1) * nl, 40.0) * PI * sun_light * lit * (1.0 - foam) * mix(1.0, 0.55, bank);
	ALBEDO = mix(color, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
