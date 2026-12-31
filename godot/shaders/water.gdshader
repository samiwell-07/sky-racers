shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"

// RG = slope of the waves, B = their height, A = fine noise for foam. Repeats seamlessly.
uniform sampler2D wave_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float wave_strength = 1.0;
uniform float now = 0.0;

varying vec3 world_pos;

// The sea, from the spectrum of waves that this wind raises (Sea.cs): RG = slope, B = height,
// A = how sharp the crest is. xy = strength of slope and height, z = 1 / width of the patch.
uniform sampler2D sea_long : filter_linear_mipmap, repeat_enable;
uniform sampler2D sea_mid : filter_linear_mipmap, repeat_enable;
uniform sampler2D sea_fine : filter_linear_mipmap, repeat_enable;
uniform vec3 long_size = vec3(0.2, 1.0, 0.0008);
uniform vec3 mid_size = vec3(0.2, 0.3, 0.0035);
uniform vec3 fine_size = vec3(0.2, 0.05, 0.019);
// Direction the wind blows to, and its speed.
uniform vec2 wind_dir = vec2(1.0, 0.0);
uniform float wind_speed = 6.0;

// From the world to a wave patch, whose X axis points along the wind.
vec2 with_wind(vec2 p) {
	return vec2(dot(p, wind_dir), dot(p, vec2(-wind_dir.y, wind_dir.x)));
}

// Long waves run faster than short ones. Two copies of each patch move at slightly different speeds and
// blend back and forth, so crests rise and vanish instead of sliding along like a carpet.
vec4 waves(sampler2D map, vec2 q, float scale, float speed) {
	vec4 a = texture(map, vec2(q.x - now * speed, q.y) * scale), b = texture(map, vec2(q.x - now * speed * 0.72, q.y + now * speed * 0.13) * scale + 0.37);
	return mix(a, b, 0.5);
}

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float near = 1.0 - smoothstep(900.0, 2200.0, length(world_pos - CAMERA_POSITION_WORLD));
	if (near > 0.0) {
		vec2 q = with_wind(world_pos.xz);
		float height = mix(textureLod(sea_long, vec2(q.x - now * 13.0, q.y) * long_size.z, 0.0).b, textureLod(sea_long, vec2(q.x - now * 9.4, q.y + now * 1.7) * long_size.z + 0.37, 0.0).b, 0.5) * 2.0 - 1.0;
		float lift = height * long_size.y * 1.3 * COLOR.g * near;
		VERTEX.y += lift;
		world_pos.y += lift;
	}
}

void fragment() {
	vec3 to_eye = CAMERA_POSITION_WORLD - world_pos;
	float dist = length(to_eye);
	vec3 view = to_eye / dist;
	// Edge smoothing can read colors from just outside a triangle, far beyond 0..1.
	float open = clamp(COLOR.g, 0.0, 1.0), depth = clamp(COLOR.r, 0.0, 1.0), bank = clamp(COLOR.b, 0.0, 1.0);
	vec2 p = world_pos.xz, q = with_wind(p);

	float fine = 1.0 - smoothstep(60.0, 900.0, dist), middle = 1.0 - smoothstep(900.0, 6000.0, dist);
	// Each look into a wave picture costs time: only take the ones that can be seen from here.
	vec4 a = vec4(0.5), b = vec4(0.5), c = vec4(0.5);
	vec2 tilt = vec2(0.0);
	if (open > 0.02) {
		a = waves(sea_long, q, long_size.z, 13.0);
		b = middle > 0.0 ? waves(sea_mid, q, mid_size.z, 6.5) : texture(sea_mid, vec2(q.x - now * 6.5, q.y) * mid_size.z);
		tilt = (a.xy - 0.5) * 2.8 * long_size.x + (b.xy - 0.5) * 2.8 * mid_size.x * mix(0.35, 1.0, middle);
		if (fine > 0.0) {
			c = texture(sea_fine, vec2(q.x - now * 2.6, q.y) * fine_size.z);
			tilt += (c.xy - 0.5) * 2.0 * fine_size.x * fine;
		}
	}
	tilt = vec2(dot(tilt, vec2(wind_dir.x, -wind_dir.y)), dot(tilt, vec2(wind_dir.y, wind_dir.x)));
	// Rivers and lakes lie almost still, which is what makes them a mirror.
	if (open < 0.98) {
		vec2 ripple = (texture(wave_map, p / 97.0 + vec2(-0.017, 0.012) * now).xy - 0.5) * 0.10 + (texture(wave_map, p / 23.0 + vec2(0.031, -0.043) * now).xy - 0.5) * 0.09 * fine;
		tilt = mix(ripple * wave_strength, tilt, open);
	}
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
	if (shade_area.z > 0.0 && mirror > mix(0.03, 0.16, open) && r.y < mix(0.75, 0.35, open)) {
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
	body += vec3(0.02, 0.09, 0.08) * light_in * max(0.0, a.z * 0.6 + b.z * 0.4 - 0.5) * 2.2 * open;

	// White caps from about 6 m/s on: on sharp, high crests, torn up by the small waves.
	float sharp = (b.a - 0.5) * 0.75 + (b.z - 0.5) * 0.45 + (a.z - 0.5) * 0.45 + (c.a - 0.5) * 0.35 * fine, limit = mix(0.40, 0.17, smoothstep(5.0, 20.0, wind_speed));
	float crest = smoothstep(limit, limit + 0.12, sharp) * open * smoothstep(4.0, 8.0, wind_speed) * mix(0.5, 1.0, middle);
	float shore = smoothstep(0.35, 0.95, bank + (b.z - 0.5) * 0.7 + (c.a - 0.5) * 0.7);
	float foam = clamp(crest * 0.85 + shore * mix(0.14, 0.65, smoothstep(0.0, 0.3, open)), 0.0, 1.0);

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
