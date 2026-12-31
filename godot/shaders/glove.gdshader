shader_type spatial;
render_mode ambient_light_disabled, skip_vertex_transform, cull_disabled;

#include "cabin.gdshaderinc"

// A flight glove and the sleeve above it. COLOR = first bone, second bone, share of the first bone,
// and how open the spot is. UV.x = 1 on the sleeve.
uniform vec4 bones[51];
uniform vec3 fabric = vec3(0.092, 0.108, 0.066);
uniform vec3 leather = vec3(0.052, 0.047, 0.041);

varying vec3 spot;
varying vec3 facing;
varying vec3 rest;
varying vec3 rest_facing;
varying float bend;

void vertex() {
	int a = int(COLOR.r * 255.0 + 0.5) * 3, b = int(COLOR.g * 255.0 + 0.5) * 3;
	float w = COLOR.b;
	vec4 p = vec4(VERTEX, 1.0), n = vec4(NORMAL, 0.0);
	vec4 r0 = mix(bones[b], bones[a], w), r1 = mix(bones[b + 1], bones[a + 1], w), r2 = mix(bones[b + 2], bones[a + 2], w);
	rest = VERTEX;
	rest_facing = NORMAL;
	bend = a == b ? 0.0 : 4.0 * w * (1.0 - w);
	spot = vec3(dot(r0, p), dot(r1, p), dot(r2, p));
	facing = normalize(vec3(dot(r0, n), dot(r1, n), dot(r2, n)));
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	HELMET_WINDOW
	bool sleeve = UV.x > 0.5;
	vec3 a = abs(rest_facing);
	vec2 q = a.y > 0.55 ? rest.xz : (a.x > a.z ? rest.zy : rest.xy);
	vec4 mid = texture(noise_map, q * 9.0), fine = texture(noise_map, q * 41.0);
	vec2 weave = sin(q * 3400.0) * fine_detail(q, 0.00185);
	float knit = weave.x * weave.y;

	// Leather on the palm, the insides of the fingers and the fingertips; fabric on the back.
	float side = rest_facing.y + (mid.r - 0.5) * 0.05;
	float skin = sleeve ? 0.0 : smoothstep(-0.02, -0.12, side);
	// Reinforced fingertips and thumb.
	skin = max(skin, sleeve ? 0.0 : smoothstep(-0.166, -0.170, rest.z));
	float seam = sleeve ? 0.0 : (1.0 - smoothstep(0.0, 0.05, abs(side + 0.07)));
	float stitch = seam * step(0.35, fract((rest.z + rest.x * 0.6) * 330.0));
	// Hem of the glove and of the sleeve, with a strap.
	float hem = sleeve ? 1.0 - smoothstep(0.052, 0.054, rest.z) : smoothstep(0.004, 0.005, rest.z) * (1.0 - smoothstep(0.022, 0.023, rest.z));

	vec3 cloth = fabric * (0.72 + mid.g * 0.5) * (0.9 + 0.1 * knit) * (sleeve ? 0.88 : 1.0);
	vec3 hide = leather * (0.7 + mid.b * 0.75);
	vec3 albedo = mix(cloth, hide, skin);
	albedo = mix(albedo, albedo * 0.45, seam * 0.8);
	albedo = mix(albedo, fabric * 1.7, stitch * 0.5);
	albedo *= 1.0 - hem * 0.28;
	// Rubbed lighter on the knuckles.
	albedo *= 1.0 + smoothstep(0.55, 0.95, rest_facing.y) * bend * 0.35;

	float folds = sin((rest.z * 0.9 + rest.x * 0.25 + mid.r * 0.006) * 1250.0) * 0.00055 * bend;
	float height = mix(knit * 0.00005 + mid.g * 0.0011, fine.r * 0.00022 + mid.r * 0.0008, skin) + folds - seam * 0.0004 + hem * 0.0006;
	float rough = mix(0.95, 0.5 + (mid.g - 0.5) * 0.3, skin);

	vec3 n = bumped(facing, spot, height), view = normalize(eye - spot);
	vec3 world_n = normalize(mat3(to_world) * n);
	gloss_color = albedo;
	gloss_metal = 0.0;
	gloss_rough = rough;
	NORMAL = normalize(mat3(to_view) * n);
	ALBEDO = albedo;
	SPECULAR = 0.0;
	ROUGHNESS = rough;
	float open = COLOR.a * depth_shade(spot + vec3(0.0, 0.08, 0.0));
	// Fibers on the outline catch the light.
	float fuzz = (1.0 - skin) * pow(1.0 - clamp(dot(n, view), 0.0, 1.0), 3.0) * 0.5;
	EMISSION = cabin_light(albedo, 0.0, rough, world_n, mat3(to_world) * view, open) + sky_light * fabric * fuzz * open;
	EMISSION += albedo * vec3(0.16, 0.5, 0.34) * flood;
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
