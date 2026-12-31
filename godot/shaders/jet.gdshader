shader_type spatial;
render_mode ambient_light_disabled;

#include "gloss.gdshaderinc"
#include "close_up.gdshaderinc"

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

// National markings: 1 star and bars, 2 grey star and bars, 3 roundel, 4 three crowns, 5 red star.
uniform int nation = 0;
// Middle (x and z on the wings, z and y on the sides) and radius.
uniform vec3 wing_mark = vec3(0.0);
uniform vec3 side_mark = vec3(0.0);

// How far the wing tips bend up (meters), and 1 / half span squared.
uniform vec2 flex = vec2(0.0);
// Light of the afterburner on the tail.
uniform float burn = 0.0;

varying vec3 local;
varying vec3 local_normal;
varying vec3 world_pos;

void vertex() {
	// COLOR.rgb tints parts, COLOR.a = 0 marks bare metal. UV2 is not used.
	local = VERTEX;
	if (COLOR.a > 0.95 || COLOR.a < 0.5) {
		VERTEX.y += flex.x * VERTEX.x * VERTEX.x * flex.y;
	}
	local_normal = NORMAL;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	CLOSE_UP_POSITION
}

float line(float v, float width) {
	float f = abs(fract(v) - 0.5), w = fwidth(v);
	return (1.0 - smoothstep(width, width + w * 1.5, 0.5 - f)) * clamp(width * 2.2 / max(w, 0.0001), 0.0, 1.0);
}

// Distance to a five-pointed star of radius 1 with a tip up; negative inside.
float star(vec2 p) {
	const vec2 k1 = vec2(0.809016994, -0.587785252), k2 = vec2(-0.809016994, -0.587785252);
	p.x = abs(p.x);
	p -= 2.0 * max(dot(k1, p), 0.0) * k1;
	p -= 2.0 * max(dot(k2, p), 0.0) * k2;
	p.x = abs(p.x);
	p.y -= 1.0;
	vec2 ba = 0.4 * vec2(-k1.y, k1.x) - vec2(0.0, 1.0);
	float h = clamp(dot(p, ba) / dot(ba, ba), 0.0, 1.0);
	return length(p - ba * h) * sign(p.y * ba.x - p.x * ba.y);
}

float cover(float dist, float soft) {
	return 1.0 - smoothstep(-soft, soft, dist);
}

float block(vec2 p, vec2 half_size) {
	vec2 q = abs(p) - half_size;
	return max(q.x, q.y);
}

// Paints a marking over `skin`; q is measured in radii.
vec3 insignia(vec3 skin, vec2 q) {
	if (abs(q.x) > 2.4 || abs(q.y) > 1.3) {
		return skin;
	}
	float soft = clamp(fwidth(q.y) + fwidth(q.x), 0.01, 0.4) * 0.6;
	if (nation <= 2) {
		vec3 dark = nation == 1 ? vec3(0.012, 0.028, 0.10) : skin * 0.45, light = nation == 1 ? vec3(0.62) : skin * 1.25, stripe = nation == 1 ? vec3(0.40, 0.02, 0.02) : dark;
		skin = mix(skin, dark, max(cover(length(q) - 1.08, soft), cover(block(q, vec2(2.1, 0.36)), soft)));
		skin = mix(skin, light, cover(block(q, vec2(2.0, 0.27)), soft));
		skin = mix(skin, stripe, cover(block(q, vec2(2.0, 0.08)), soft));
		skin = mix(skin, dark, cover(length(q) - 1.0, soft));
		return mix(skin, light, cover(star(q), soft));
	}
	if (nation == 3) {
		skin = mix(skin, vec3(0.02, 0.045, 0.16), cover(length(q) - 1.0, soft));
		return mix(skin, vec3(0.36, 0.03, 0.035), cover(length(q) - 0.45, soft));
	}
	if (nation == 4) {
		vec3 gold = vec3(0.60, 0.40, 0.03);
		skin = mix(skin, gold, cover(length(q) - 1.0, soft));
		skin = mix(skin, vec3(0.012, 0.08, 0.25), cover(length(q) - 0.88, soft));
		// Two crowns above, one below.
		vec2 c = q.y > 0.02 ? vec2(abs(q.x) - 0.40, q.y - 0.30) : vec2(q.x, q.y + 0.36);
		float teeth = 0.20 - abs(fract(c.x * 4.5 + 0.5) - 0.5) * 0.42;
		return mix(skin, gold, cover(max(abs(c.x) - 0.27, max(-c.y - 0.16, c.y - teeth)), soft));
	}
	skin = mix(skin, vec3(0.014, 0.04, 0.17), cover(star(q) - 0.17, soft));
	skin = mix(skin, vec3(0.60), cover(star(q) - 0.10, soft));
	return mix(skin, vec3(0.42, 0.012, 0.012), cover(star(q), soft));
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
	c = mix(c, paint_c, smoothstep(0.4 + edge, 0.4 - edge, n));
	// Fighters are painted lighter below, so that they are harder to see against the sky.
	return wrap == 0 ? mix(c, paint_c * 1.08, smoothstep(0.15, 0.6, -local_normal.y)) : c;
}

void fragment() {
	HELMET_WINDOW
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
	// Moving parts are marked with a lower alpha: their axes differ, so they carry no markings.
	if (nation > 0 && COLOR.a > 0.95) {
		if (flat_part && (nation > 2 || local.x * local_normal.y < 0.0)) {
			albedo = insignia(albedo, vec2(local.x - sign(local.x) * wing_mark.x, wing_mark.y - local.z) / wing_mark.z);
		} else if (a.x > 0.5 && side_mark.z > 0.0) {
			albedo = insignia(albedo, (local.zy - side_mark.xy) / side_mark.z);
		}
	}
	float metal = 0.12, rough = finish;
	// Each panel was painted on a different day.
	albedo *= 0.93 + panel * 0.12;
	rough += (panel - 0.5) * 0.1 + (grime.g - 0.5) * 0.22;
	albedo *= mix(1.0, 0.78 + grime.r * 0.34, 0.8 * wear);
	albedo *= 1.0 - smoothstep(0.52, 0.85, streak) * 0.15 * wear;
	// Paint worn to bare metal along seams and front edges.
	float chips = smoothstep(0.76, 0.81, fine.r * 0.62 + grime.a * 0.36 + max(-local_normal.z, 0.0) * 0.16 + seam * 0.10) * wear;
	albedo = mix(albedo, vec3(0.56, 0.55, 0.53), chips * 0.75);
	metal = mix(metal, 0.35, chips);
	rough = mix(rough, 0.34, chips);
	float gap = max(seam, small * 0.6);
	albedo *= 1.0 - gap * 0.38;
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
	EMISSION = soft_light(albedo, metal, rough, n, view, 1.0 - gap * 0.5) + albedo * vec3(1.0, 0.36, 0.10) * burn * smoothstep(tail_z - 3.2, tail_z + 0.4, local.z) * 0.9;
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
