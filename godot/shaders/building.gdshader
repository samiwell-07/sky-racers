shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"

// Houses and towers. Windows, floors and balconies are drawn from the position on the wall, always a
// whole number of them, so none is cut off at a corner. COLOR.a tells the style (BuildingStyle).
uniform bool house = false;
// 0 box, 1 round, 2 narrowing toward the top.
uniform int form = 0;
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float now = 0.0;

varying vec3 world_pos;
varying vec3 world_normal;
varying vec3 local;
varying vec3 side;
varying flat vec3 size;
varying flat float style;
varying flat float id;

void vertex() {
	size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	local = VERTEX * size;
	side = NORMAL;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	style = floor(COLOR.a * 8.0);
	id = fract(sin(dot(floor(MODEL_MATRIX[3].xz), vec2(12.9898, 78.233))) * 43758.5);
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7)) + id * 91.0) * 43758.5453);
}

// What glass mirrors: the sky, and below a ragged line the buildings across the street.
vec3 mirrored(vec3 r) {
	float skyline = 0.05 + 0.20 * texture(noise_map, vec2(atan(r.x, r.z) * 1.4 + id, id)).r;
	vec3 sky = air_color(normalize(vec3(r.x, max(r.y, 0.0) + 0.02, r.z)));
	return mix(sky_light * vec3(0.17, 0.18, 0.19) + sun_light * 0.035, sky, smoothstep(skyline - 0.02, skyline + 0.03, r.y));
}

void fragment() {
	vec3 albedo = COLOR.rgb, glow = vec3(0.0), n = normalize(world_normal), to_eye = CAMERA_POSITION_WORLD - world_pos;
	float dist = length(to_eye), glint = 0.0;
	vec3 view = to_eye / dist;
	if (side.y < 0.5) {
		bool turned = abs(side.x) > 0.5;
		// Place on the wall in meters: along it, and up.
		vec2 wall = form == 1 ? vec2((atan(local.z / size.z, local.x / size.x) / PI + 1.0) * size.x * 1.5708, local.y) : vec2(turned ? local.z + size.z * 0.5 : local.x + size.x * 0.5, local.y);
		float width = form == 1 ? size.x * PI : (turned ? size.z : size.x);
		vec3 along = normalize(cross(vec3(0.0, 1.0, 0.0), n));

		// Stains running down, uneven patches, fine bumps up close.
		vec3 patchy = texture(noise_map, wall * 0.045 + id).rgb, grain = texture(noise_map, wall * 0.42 + id * 3.0).rgb;
		float runs = texture(noise_map, vec2(wall.x * 0.33 + id, wall.y * 0.012)).b;
		albedo *= (0.80 + patchy.r * 0.36) * (0.9 + grain.g * 0.2) * (1.0 - smoothstep(0.55, 0.9, runs) * 0.2);

		// Size of a window with its share of wall; and the opening in it.
		vec2 want = house ? vec2(3.4, 3.0) : style < 1.5 ? vec2(3.2, 3.6) : style < 2.5 ? vec2(3.4, 3.8) : style < 3.5 ? vec2(1.9, 4.0) : vec2(4.6, 3.1);
		vec2 lo = house ? vec2(0.3, 0.32) : style < 1.5 ? vec2(0.2, 0.26) : style < 2.5 ? vec2(0.03, 0.34) : style < 3.5 ? vec2(0.05, 0.2) : vec2(0.1, 0.16);
		vec2 hi = house ? vec2(0.7, 0.8) : style < 1.5 ? vec2(0.8, 0.84) : style < 2.5 ? vec2(0.97, 0.88) : style < 3.5 ? vec2(0.95, 0.98) : vec2(0.9, 0.9);
		vec2 count = max(round(vec2(width, size.y) / want), vec2(1.0)), g = wall / vec2(width, size.y) * count;
		vec2 f = fract(g), room = floor(g);
		// Soft edges, wider with distance, so far windows blend instead of flickering.
		vec2 e = min(fwidth(g) * 0.75, vec2(0.6)) + 0.02;
		vec2 inside = smoothstep(lo - e, lo + e, f) * (1.0 - smoothstep(hi - e, hi + e, f));
		// Too small to see one by one: their average.
		vec2 share = hi - lo;
		inside = mix(inside, share, smoothstep(vec2(0.35), vec2(1.0), fwidth(g)));
		float win = inside.x * inside.y;
		if (!house && style > 4.5) {
			win = 0.0;
			albedo *= 0.8 + 0.2 * smoothstep(0.3, 0.5, abs(fract(wall.y * 0.9) - 0.5));
		}
		// The street floor has high shop windows.
		if (!house && style < 4.5 && size.y > 9.0 && wall.y < 5.0) {
			vec2 shop = vec2(fract(wall.x / 6.2), wall.y / 5.0);
			win = smoothstep(0.05, 0.09, shop.x) * (1.0 - smoothstep(0.91, 0.95, shop.x)) * smoothstep(0.08, 0.12, shop.y) * (1.0 - smoothstep(0.74, 0.78, shop.y));
			room = floor(vec2(wall.x / 6.2, 0.0));
		}
		// Balconies: pale slabs with a railing in front of deep, dark openings.
		if (!house && style > 3.5 && style < 4.5) {
			float slab = 1.0 - smoothstep(0.10, 0.10 + e.y, f.y), rail = (1.0 - smoothstep(0.36, 0.36 + e.y, f.y)) * inside.x;
			albedo = mix(albedo, vec3(0.62, 0.61, 0.58), slab * 0.6);
			win *= 1.0 - rail * 0.6;
		}

		// Each pane hangs a hair differently, which breaks up the mirror picture.
		float near = 1.0 - smoothstep(300.0, 2500.0, dist);
		vec2 tilt = (vec2(hash(room), hash(room.yx + 5.0)) - 0.5) * mix(0.012, 0.05, near);
		vec3 pane = normalize(n + along * tilt.x + vec3(0.0, tilt.y, 0.0)), r = reflect(-view, pane);
		float coated = style > 2.5 && style < 3.5 && !house ? 0.30 : 0.10;
		float mirror = coated + (1.0 - coated) * pow(1.0 - clamp(dot(view, pane), 0.0, 1.0), 4.0);
		float on = step(1.0 - lamps * 0.55, hash(room + side.xz * 17.0));
		on = mix(on, lamps * 0.55, smoothstep(0.35, 1.0, max(fwidth(g).x, fwidth(g).y)));
		vec3 lamp = mix(vec3(1.0, 0.66, 0.34), vec3(0.82, 0.9, 1.0), step(style > 1.5 && style < 3.5 ? 0.45 : 0.85, hash(room.yx + 3.0))) * (0.35 + 0.8 * hash(room + 7.0));
		// Behind the glass: dark rooms, some with blinds.
		vec3 behind = mix(vec3(0.018, 0.021, 0.024), vec3(0.16, 0.155, 0.14), step(0.72, hash(room + 11.0)) * 0.6) + (style > 2.5 && style < 3.5 && !house ? COLOR.rgb * 0.22 : vec3(0.0));
		albedo = mix(albedo, behind, win);
		glow = win * (mirrored(r) * mirror + lamp * on * 0.55);
		glint = win * pow(max(dot(r, sun_dir), 0.0), 900.0) * mirror * 14.0;
		n = normalize(mix(n + (along * (grain.r - 0.5) + vec3(0.0, grain.b - 0.5, 0.0)) * 0.4 * (1.0 - smoothstep(80.0, 500.0, dist)), n, win));
		if (house) {
			albedo *= mix(0.62, 1.0, smoothstep(0.0, 0.9, local.y));
		}
	} else if (!house) {
		// Roofs: gravel, a parapet, pipes and boxes.
		vec2 p = local.xz;
		float edge = form == 1 ? size.x * 0.5 - length(p) : min(size.x * 0.5 - abs(p.x), size.z * 0.5 - abs(p.y));
		vec2 box = abs(fract(p / 7.3 + id) - 0.5);
		albedo = mix(vec3(0.17, 0.17, 0.175), vec3(0.30, 0.29, 0.27), hash(vec2(3.0, 9.0))) * (0.7 + 0.6 * texture(noise_map, p * 0.11 + id).r);
		albedo = mix(albedo, vec3(0.38), step(0.3, hash(floor(p / 7.3 + id))) * (1.0 - smoothstep(0.12, 0.16, max(box.x, box.y * 1.7))) * 0.6);
		albedo = mix(COLOR.rgb * 0.8, albedo, smoothstep(0.5, 0.8, edge));
	}
	if (!house && style > 5.5) {
		// Masts: striped, with a red lamp that blinks in the dark.
		albedo = mix(vec3(0.6, 0.07, 0.04), vec3(0.72), step(0.5, fract(local.y / 16.0)));
		glow += vec3(6.0, 0.25, 0.1) * lamps * step(size.y - 3.0, local.y) * (0.3 + 0.7 * step(0.5, fract(now * 0.5 + id)));
	}
	// The sky is narrow down in the streets.
	float open = house ? 1.0 : mix(0.5, 1.0, smoothstep(0.0, 65.0, local.y));
	float lit = sun_visible(world_pos + n * 24.0);
	vec3 light = sky_light * (0.6 + 0.4 * n.y) * open + sun_light * (lit * (max(sun_dir.y, 0.0) * 0.07 + clamp(dot(n, sun_dir), 0.0, 1.0)) + 0.012);
	// Lamps in the street shine on the lowest floors.
	light += vec3(1.0, 0.62, 0.3) * lamps * 0.35 * (1.0 - smoothstep(0.0, 22.0, local.y)) * (house ? 0.4 : 1.0);
	ALBEDO = mix(albedo * light + glow + sun_light * glint * lit, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
