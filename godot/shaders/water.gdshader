shader_type spatial;
render_mode ambient_light_disabled;

#include "air.gdshaderinc"

// RG = slope of the waves, B = their height, A = fine noise for foam. Repeats seamlessly.
uniform sampler2D wave_map : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float wave_strength = 1.0;
uniform float now = 0.0;

varying vec3 world_pos;
varying float lit;
varying float shine;
varying float glitter;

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
	float open = COLOR.g, depth = COLOR.r;
	vec2 p = world_pos.xz;

	// Three sizes of waves moving in different directions; small ones fade with distance.
	vec4 a = texture(wave_map, p / 310.0 + vec2(0.0052, 0.0081) * now);
	vec4 b = texture(wave_map, p.yx / 97.0 + vec2(-0.017, 0.012) * now);
	vec4 c = texture(wave_map, p / 23.0 + vec2(0.031, -0.043) * now);
	float fine = 1.0 - smoothstep(60.0, 900.0, dist), middle = 1.0 - smoothstep(900.0, 6000.0, dist);
	vec2 tilt = ((a.xy - 0.5) * 0.42 + (b.yx - 0.5) * 0.36 * middle) * mix(0.3, 1.0, open) + (c.xy - 0.5) * 0.3 * fine * mix(0.55, 1.0, open);
	tilt *= wave_strength;
	vec3 n = normalize(vec3(-tilt.x, 1.0, -tilt.y));
	// Waves facing away are hidden behind others: never let the reflection look into the water.
	n = normalize(n + view * max(0.0, 0.06 - dot(n, view)));

	lit = sun_visible(world_pos);
	float facing = clamp(dot(n, view), 0.0, 1.0);
	float mirror = 0.02 + 0.98 * pow(1.0 - facing, 5.0) * mix(1.0, 0.72, smoothstep(300.0, 4000.0, dist) * open);
	vec3 r = reflect(-view, n);
	r.y = abs(r.y) + 0.02;
	r = normalize(r);
	vec3 sky = air_color(r);
	// Mountains across the water darken its reflection.
	if (shade_area.z > 0.0) {
		vec3 across = world_pos + r * 900.0;
		float ground = textureLod(shade_map, (across.xz - shade_area.xy) / shade_area.z, 0.0).r;
		float blocked = smoothstep(0.0, 120.0, ground - across.y);
		sky = mix(sky, sky_light * vec3(0.16, 0.18, 0.15) + sun_light * 0.03 * lit, blocked * 0.8);
	}

	vec3 light_in = sky_light + sun_light * max(sun_dir.y, 0.0) * 0.32 * (0.25 + 0.75 * lit);
	vec3 deep = mix(vec3(0.012, 0.05, 0.062), vec3(0.004, 0.02, 0.036), open);
	vec3 shallow = mix(vec3(0.075, 0.125, 0.1), vec3(0.05, 0.17, 0.16), open);
	vec3 body = mix(shallow, deep, 1.0 - exp(-depth * 7.0)) * light_in;
	// Light shining through the crests.
	body += vec3(0.02, 0.09, 0.08) * light_in * max(0.0, a.z + b.z - 1.05) * open;

	float crest = smoothstep(0.74, 0.92, (a.z * 0.55 + b.z * 0.45) + (c.a - 0.5) * 0.24) * open * middle;
	float shore = smoothstep(0.35, 0.95, COLOR.b + (b.z - 0.5) * 0.7 + (c.a - 0.5) * 0.7);
	float foam = clamp(crest * 0.7 * wave_strength + shore * mix(0.14, 0.65, smoothstep(0.0, 0.3, open)), 0.0, 1.0);

	ALBEDO = vec3(0.82) * foam;
	EMISSION = mix(body, sky, mirror) * (1.0 - foam) + vec3(0.8) * foam * sky_light;
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	shine = (1.0 - foam) * mix(1.0, 0.55, COLOR.b);
	// Far away, each pixel covers many waves, so the sun's glitter spreads out.
	glitter = mix(0.1, 0.24, smoothstep(50.0, 3500.0, dist));
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	float nl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	DIFFUSE_LIGHT += nl * ATTENUATION * LIGHT_COLOR * lit / PI;
	vec3 h = normalize(LIGHT + VIEW);
	float nh = clamp(dot(NORMAL, h), 0.0, 1.0), nv = clamp(dot(NORMAL, VIEW), 0.05, 1.0), vh = clamp(dot(VIEW, h), 0.0, 1.0);
	float a2 = glitter * glitter * glitter * glitter + 0.0004;
	float d = nh * nh * (a2 - 1.0) + 1.0;
	float fresnel = 0.02 + 0.98 * pow(1.0 - vh, 5.0);
	SPECULAR_LIGHT += min(a2 / (PI * d * d) * fresnel / (4.0 * max(nv, nl) + 0.1) * nl, 40.0) * LIGHT_COLOR * ATTENUATION * lit * shine;
}
