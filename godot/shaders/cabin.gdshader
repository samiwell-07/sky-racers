shader_type spatial;
render_mode ambient_light_disabled, skip_vertex_transform;

#include "cabin.gdshaderinc"

// Panels, consoles, levers and seats. COLOR = square root of the color, and how open the spot is.
// UV.x = 1 on edges that wear; UV.y = 0 paint, 1 plastic, 2 metal, 3 cloth, 4 rubber.
// With a picture, UV is the place in the picture instead.
uniform sampler2D art : filter_linear_mipmap_anisotropic, repeat_disable;
uniform bool has_art = false;
uniform vec3 glow = vec3(0.0);

varying vec3 spot;
varying vec3 facing;
varying vec3 local;
varying vec3 local_facing;

void vertex() {
	local = VERTEX;
	local_facing = NORMAL;
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	facing = normalize(mat3(MODEL_MATRIX) * NORMAL);
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	HELMET_WINDOW
	vec3 tint = COLOR.rgb * COLOR.rgb;
	int stuff = has_art ? 0 : int(UV.y + 0.5);
	vec3 a = abs(local_facing);
	vec2 q = a.y > 0.6 ? local.xz : (a.x > a.z ? local.zy : local.xy);
	vec4 big = texture(noise_map, q * 2.3), mid = texture(noise_map, q * 11.0), fine = texture(noise_map, q * 46.0);
	float rough = 0.5, metal = 0.0, height = fine.g * 0.00016, light = 0.0;
	vec3 albedo = tint;
	if (stuff == 0) {
		// Slightly wrinkled cockpit paint, rubbed shiny where hands go, chipped at the edges.
		rough = 0.52 + (mid.r - 0.5) * 0.3;
		albedo *= 0.86 + big.g * 0.28;
		if (has_art) {
			vec4 ink = texture(art, UV);
			vec3 paint = pow(ink.rgb, vec3(2.2));
			albedo = mix(vec3(0.092, 0.096, 0.102) * (0.86 + big.g * 0.28), paint, ink.a);
			light = ink.a * smoothstep(0.35, 0.6, dot(paint, vec3(0.33)));
			height *= 1.0 - ink.a;
		} else {
			float chip = smoothstep(0.56, 0.6, mid.g * 0.6 + fine.r * 0.4 + UV.x * 0.13 - 0.06) * UV.x;
			albedo = mix(albedo, vec3(0.42, 0.42, 0.41), chip);
			metal = chip * 0.9;
			rough = mix(rough, 0.35, chip);
		}
	} else if (stuff == 1) {
		rough = 0.42 + (mid.g - 0.5) * 0.24;
		height *= 0.6;
	} else if (stuff == 2) {
		metal = 0.92;
		rough = 0.3 + (mid.r - 0.5) * 0.25;
		albedo *= 0.85 + mid.b * 0.3;
		height *= 0.3;
	} else if (stuff == 3) {
		vec2 weave = sin(q * 2600.0) * fine_detail(q, 0.0024);
		rough = 0.95;
		albedo *= (0.8 + mid.r * 0.4) * (0.92 + 0.08 * weave.x * weave.y);
		height = (weave.x * weave.y * 0.00006 + mid.g * 0.0008) * 1.0;
	} else {
		rough = 0.78 + (mid.r - 0.5) * 0.2;
	}
	// Dust in the corners that nobody wipes.
	float open = COLOR.a * depth_shade(spot);
	albedo = mix(albedo, vec3(0.12, 0.11, 0.095), clamp((1.0 - COLOR.a) * 0.35 + smoothstep(0.62, 0.9, big.r) * 0.06, 0.0, 0.4) * max(facing.y, 0.0));

	vec3 n = bumped(facing, spot, height), view = normalize(eye - spot);
	vec3 world_n = normalize(mat3(to_world) * n);
	rough = clamp(rough, 0.08, 1.0);
	gloss_color = albedo;
	gloss_metal = metal;
	gloss_rough = rough;
	NORMAL = normalize(mat3(to_view) * n);
	ALBEDO = albedo;
	SPECULAR = 0.0;
	ROUGHNESS = rough;
	EMISSION = cabin_light(albedo, metal, rough, world_n, mat3(to_world) * view, open);
	EMISSION += albedo * vec3(0.16, 0.5, 0.34) * flood * (0.4 + 0.6 * COLOR.a) + vec3(0.25, 0.9, 0.55) * light * flood * 0.5 + glow;
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
