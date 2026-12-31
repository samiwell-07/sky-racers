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

// What a low, fast jet leaves behind: points of its path (x, z, age in seconds, strength), the area
// they cover, how fast the outer waves run (m/s), and a ring from a sonic boom (x, z, radius, strength).
uniform vec4 wake[16];
uniform int wake_count = 0;
uniform vec4 wake_area = vec4(0.0);
uniform float wake_arm = 34.0;
uniform vec4 boom_ring = vec4(0.0);

// xy = added slope, z = foam.
vec3 stirred(vec2 p) {
	vec3 sum = vec3(0.0);
	if (boom_ring.w > 0.0) {
		vec2 off = p - boom_ring.xy;
		float d = length(off), at = (d - boom_ring.z) / (6.0 + boom_ring.z * 0.03);
		float band = exp(-at * at) * boom_ring.w;
		sum += vec3(off / max(d, 0.1) * sin(at * 3.0) * 0.5, 0.55) * band;
	}
	if (wake_count > 1 && all(greaterThan(p, wake_area.xy)) && all(lessThan(p, wake_area.zw))) {
		float nearest = 1.0e9, age = 0.0, strength = 0.0, along = 0.0, run = 0.0;
		vec2 side = vec2(0.0);
		for (int i = 0; i < wake_count - 1; i++) {
			vec2 a = wake[i].xy, b = wake[i + 1].xy - a, q = p - a;
			float size = max(dot(b, b), 0.01), t = clamp(dot(q, b) / size, 0.0, 1.0);
			vec2 off = q - b * t;
			float d = dot(off, off);
			if (d < nearest) {
				nearest = d;
				side = off;
				age = mix(wake[i].z, wake[i + 1].z, t);
				strength = mix(wake[i].w, wake[i + 1].w, t);
				along = run + t * sqrt(size);
			}
			run += sqrt(size);
		}
		// Right under the jet: a patch of water that its pressure whips up.
		vec2 jet = wake[wake_count - 1].xy, course = normalize(jet - wake[wake_count - 2].xy + vec2(0.0001, 0.0)), off_jet = p - jet;
		float ahead = dot(off_jet, course), beside = dot(off_jet, vec2(-course.y, course.x)), foot = exp(-beside * beside / 85.0 - (ahead + 5.0) * (ahead + 5.0) / (ahead > -5.0 ? 90.0 : 420.0)) * wake[wake_count - 1].w;
		if (foot > 0.02) {
			vec4 gust = texture(wave_map, vec2(ahead * 0.35 + now * 9.0, beside) / 13.0), finer = texture(wave_map, vec2(ahead * 0.3 + now * 14.0, beside * 1.1) / 5.0);
			sum.xy += ((gust.xy - 0.5) * 1.3 + (finer.xy - 0.5) * 0.8) * foot;
			sum.z += smoothstep(0.58, 0.80, gust.a * 0.55 + finer.a * 0.45 + foot * 0.22) * foot * 0.75;
		}
		float d = sqrt(nearest), arm = 6.0 + age * wake_arm, core = 3.2 + 9.0 * sqrt(age);
		if (strength > 0.0 && d < arm + 14.0) {
			vec4 torn = texture(wave_map, vec2(p.x + p.y * 0.3, p.y - p.x * 0.3) / 19.0 + age * 0.02), big = texture(wave_map, p / 71.0);
			float streak = smoothstep(core, core * 0.25, d) * exp(-age * 0.75) * smoothstep(0.30, 0.62, torn.a * 0.6 + big.a * 0.25 + 0.28 * exp(-age * 2.0));
			float width = 1.0 + age * 4.5, out_by = (d - arm) / width;
			float front = exp(-out_by * out_by) * exp(-age * 1.5) * smoothstep(0.25, 0.7, torn.a + 0.12);
			float ripple = sin((arm - d) * 2.6 / (1.0 + age * 1.6)) * smoothstep(arm + 2.0, arm - 1.0, d) * exp(-age * 0.9);
			sum += vec3(side / max(d, 0.3) * ripple * 0.22 + (torn.xy - 0.5) * smoothstep(arm, 0.0, d) * exp(-age * 0.6) * 0.9, streak * 0.95 + front * 0.6) * strength;
		}
	}
	return sum;
}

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
	vec3 stir = wake_count > 1 || boom_ring.w > 0.0 ? stirred(p) : vec3(0.0);
	tilt += stir.xy;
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
	vec3 deep = mix(vec3(0.012, 0.05, 0.062), vec3(0.009, 0.040, 0.066), open);
	vec3 shallow = mix(vec3(0.075, 0.125, 0.1), vec3(0.05, 0.19, 0.185), open);
	vec3 body = mix(shallow, deep, 1.0 - exp(-depth * 7.0)) * light_in;
	// Light shining through the crests.
	body += vec3(0.02, 0.09, 0.08) * light_in * max(0.0, a.z * 0.6 + b.z * 0.4 - 0.5) * 2.2 * open;

	// White caps from about 6 m/s on: on sharp, high crests, torn up by the small waves.
	float sharp = (b.a - 0.5) * 0.75 + (b.z - 0.5) * 0.45 + (a.z - 0.5) * 0.45 + (c.a - 0.5) * 0.35 * fine, limit = mix(0.40, 0.17, smoothstep(5.0, 20.0, wind_speed));
	float crest = smoothstep(limit, limit + 0.12, sharp) * open * smoothstep(4.0, 8.0, wind_speed) * mix(0.5, 1.0, middle);
	float shore = smoothstep(0.55, 1.02, bank + (b.z - 0.5) * 0.7 + (c.a - 0.5) * 0.7);
	float foam = clamp(crest * 0.85 + shore * mix(0.14, 0.65, smoothstep(0.0, 0.3, open)) + stir.z, 0.0, 1.0);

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
