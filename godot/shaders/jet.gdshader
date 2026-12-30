shader_type spatial;
render_mode ambient_light_disabled;

#include "gloss.gdshaderinc"

// Painted aircraft skin. Everything is drawn from the position on the jet, so it needs no texture
// coordinates: camouflage, panel lines, rivets, worn edges, streaks and soot.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform vec3 paint_a : source_color = vec3(0.45);
uniform vec3 paint_b : source_color = vec3(0.35);
uniform vec3 paint_c : source_color = vec3(0.55);
// 0 factory clouds, 1 tactical squares, 2 splinter, 3 woodland.
uniform int wrap = 0;
uniform float finish = 0.42;
uniform float wear = 1.0;
// Where the exhausts are (z), for soot.
uniform float tail_z = 8.0;
uniform float ghost = 1.0;
// Left open for the detailed cockpit: middle and half size.
uniform vec3 cut_at = vec3(0.0);
uniform vec3 cut_half = vec3(0.0);

varying vec3 local;
varying vec3 local_normal;
varying vec3 world_pos;

void vertex() {
	// COLOR.rgb tints parts, COLOR.a = 0 marks bare metal. UV2 is not used.
	local = VERTEX + INSTANCE_CUSTOM.xyz * 0.0;
	local_normal = NORMAL;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float line(float v, float width) {
	float f = abs(fract(v) - 0.5), w = fwidth(v);
	return (1.0 - smoothstep(width, width + w * 1.5, 0.5 - f)) * clamp(width * 2.2 / max(w, 0.0001), 0.0, 1.0);
}

vec3 camouflage(vec2 p) {
	if (wrap == 1) {
		vec2 cell = floor(p * 2.6);
		float band = mod(cell.x + 2.0 * cell.y + floor(cell.x / 4.0), 10.0);
		return band < 3.0 ? paint_b : band < 5.0 ? paint_c : paint_a;
	}
	if (wrap == 2) {
		vec2 s = fract(vec2(p.x * 0.5 + p.y * 0.32, p.y * 0.5 + p.x * 0.17));
		return s.x + s.y < 0.8 ? paint_b : s.x - s.y > 0.18 ? paint_c : paint_a;
	}
	float n = texture(noise_map, p * 0.055).r * 0.65 + texture(noise_map, p * 0.16 + 0.37).g * 0.35;
	float edge = wrap == 3 ? 0.012 : 0.035;
	vec3 c = mix(paint_a, paint_b, smoothstep(0.55 - edge, 0.55 + edge, n));
	return mix(c, paint_c, smoothstep(0.4 + edge, 0.4 - edge, n));
}

void fragment() {
	if (all(lessThan(abs(local - cut_at), cut_half)) || (ghost < 1.0 && fract(dot(floor(FRAGCOORD.xy), vec2(0.5, 0.25))) + 0.01 > ghost)) {
		discard;
	}
	vec3 a = abs(local_normal);
	bool flat_part = a.y > 0.62;
	vec2 p = flat_part ? local.xz : local.yz;
	// Panels: uneven rows along the jet, split across.
	float row = floor(local.z * 0.62), shift = fract(sin(row * 91.7) * 437.5);
	float across = flat_part ? local.x : local.y * 1.4;
	float seam = max(line(local.z * 0.62, 0.0035), line(across * 0.9 + shift, 0.005));
	float small = max(line(local.z * 1.9 + shift, 0.007), line(across * 2.3 + shift * 3.0, 0.008)) * step(0.62, fract(sin(row * 17.3 + floor(across * 0.9 + shift) * 7.7) * 91.3));
	vec2 dots = fract(vec2(local.z * 9.0, across * 0.9 + shift)) - vec2(0.5, 0.06);
	float close = 1.0 - smoothstep(6.0, 22.0, length(CAMERA_POSITION_WORLD - world_pos));
	float rivet = (1.0 - smoothstep(0.1, 0.2, length(dots * vec2(1.0, 11.0)))) * close;
	float panel = fract(sin(dot(vec2(row, floor(across * 0.9 + shift)), vec2(12.98, 78.23))) * 4375.5);

	vec4 grime = texture(noise_map, p * 0.11), fine = texture(noise_map, p * 0.63);
	float streak = texture(noise_map, vec2(across * 0.9, local.z * 0.045)).b;
	vec3 albedo = camouflage(p) * COLOR.rgb;
	float metal = 0.12, rough = finish;
	// Each panel was painted on a different day.
	albedo *= 0.93 + panel * 0.12;
	rough += (panel - 0.5) * 0.1 + (grime.g - 0.5) * 0.22;
	albedo *= mix(1.0, 0.78 + grime.r * 0.34, 0.8 * wear);
	albedo *= 1.0 - smoothstep(0.52, 0.85, streak) * 0.22 * wear;
	// Paint worn to bare metal along seams and front edges.
	float chips = smoothstep(0.68, 0.74, fine.r * 0.55 + grime.a * 0.45 + max(-local_normal.z, 0.0) * 0.16 + seam * 0.12) * wear;
	albedo = mix(albedo, vec3(0.56, 0.55, 0.53), chips * 0.75);
	metal = mix(metal, 0.9, chips);
	rough = mix(rough, 0.34, chips);
	float gap = max(seam, small * 0.6);
	albedo *= 1.0 - gap * 0.5;
	albedo *= 1.0 - rivet * 0.28;
	// Soot and heat-stained metal toward the exhausts.
	float soot = smoothstep(tail_z - 4.5, tail_z, local.z + (grime.b - 0.5) * 2.4);
	albedo = mix(albedo, albedo * vec3(0.42, 0.38, 0.35), soot * 0.75 * wear);
	if (COLOR.a < 0.5) {
		albedo = COLOR.rgb * mix(vec3(1.0), vec3(1.08, 0.94, 0.8), grime.r) * (0.75 + fine.g * 0.5);
		metal = 0.92;
		rough = 0.3 + grime.g * 0.25;
	}

	// Panels bend a little between their rivets, and their edges are sunk in.
	float bend = 1.0 - smoothstep(14.0, 60.0, length(CAMERA_POSITION_WORLD - world_pos));
	if (bend > 0.0) {
		float h = (grime.g * 0.010 + fine.b * 0.0016) - gap * 0.004 + rivet * 0.0012;
		vec3 q = -VERTEX, tx = dFdx(q), ty = dFdy(q), r1 = cross(ty, NORMAL), r2 = cross(NORMAL, tx);
		float det = dot(tx, r1);
		NORMAL = normalize(mix(NORMAL, normalize(abs(det) * NORMAL - sign(det) * (dFdx(h) * r1 + dFdy(h) * r2)), bend * 0.8));
	}
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz), view = normalize(CAMERA_POSITION_WORLD - world_pos);
	rough = clamp(rough, 0.08, 1.0);
	gloss_color = albedo;
	gloss_metal = metal;
	gloss_rough = rough;
	ALBEDO = albedo;
	SPECULAR = 0.0;
	ROUGHNESS = rough;
	EMISSION = soft_light(albedo, metal, rough, n, view, 1.0 - gap * 0.5);
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
