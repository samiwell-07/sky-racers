shader_type spatial;
render_mode unshaded, fog_disabled, depth_test_disabled, depth_draw_never, cull_disabled;

#include "air.gdshaderinc"

// Runs over the finished picture of the solid world: adds the clouds, motion blur and the final
// look. Flames, vapor and gates are drawn after it, and the HUD after that, so they stay sharp.
uniform sampler2D screen : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D depth_map : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D cloud_view : filter_linear, repeat_disable;
uniform mat4 last_view;
// How much of the time between two frames the shutter is open.
uniform float blur = 0.2;
// Longest smear, in pixels of a 1080p screen.
uniform float longest = 16.0;
// Anything nearer than this (your own jet, the cockpit) stays sharp.
uniform float sharp_distance = 40.0;
uniform float vignette = 0.32;
uniform float blackout = 0.0;
uniform float redout = 0.0;
// Lightning: how brightly it lights up the clouds and the land.
uniform float flash = 0.0;
uniform float saturation = 1.1;
// Sunbeams: strength, and the sun's place on the screen (z < 0 when it is behind).
uniform float beams = 0.0;
uniform float lens = 1.0;
uniform vec3 sun_spot = vec3(0.5, 0.5, -1.0);

uniform float reach = 26000.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

vec3 view_position(vec2 uv, vec2 depth_at, mat4 inverse_projection) {
	vec4 v = inverse_projection * vec4(vec3(uv, textureLod(depth_map, depth_at, 0.0).r) * 2.0 - 1.0, 1.0);
	return v.xyz / v.w;
}

// How far the jet's own structure is seen through, 0 to 1 (see helmet.gdshaderinc).
uniform float helmet = 0.0;

// True where a pixel of the jet's structure marks this block of four.
bool marked(ivec2 block, float near_depth) {
	return texelFetch(depth_map, clamp(block * 2, ivec2(0), textureSize(depth_map, 0) - 1), 0).r > near_depth;
}

uniform bool plain = false;
uniform bool smooth_edges = true;
// A shock wave running over the picture: its middle, and how far it got (below 0 = none).
uniform vec3 pulse = vec3(0.5, 0.5, -1.0);
// Hot exhaust: where it starts and ends on the screen, how wide it is, and how strongly it shimmers.
uniform vec4 heat_line = vec4(0.5);
uniform vec2 heat_size = vec2(0.02, 0.0);
uniform float now = 0.0;

vec2 bent(vec2 uv, float aspect) {
	vec2 wide = vec2(aspect, 1.0);
	if (pulse.z >= 0.0) {
		vec2 off = (uv - pulse.xy) * wide;
		float r = length(off), at = (r - pulse.z * 1.3) / (0.035 + 0.09 * pulse.z);
		uv += off / max(r, 0.001) / wide * exp(-at * at) * (1.0 - pulse.z) * 0.045 * sin(at * 2.0 + 0.8);
	}
	if (heat_size.y > 0.0) {
		vec2 a = heat_line.xy * wide, b = heat_line.zw * wide - a, q = uv * wide - a;
		float t = clamp(dot(q, b) / max(dot(b, b), 0.000001), 0.0, 1.0), d = length(q - b * t) / (heat_size.x * (1.0 + t));
		if (d < 1.0) {
			vec2 k = uv * vec2(aspect, 1.0) / heat_size.x;
			uv += vec2(sin(k.y * 5.1 + now * 41.0) + sin(k.x * 3.7 - now * 29.0 + k.y * 2.0), sin(k.x * 4.6 + now * 37.0) + sin(k.y * 6.3 - now * 53.0)) * heat_size.x * 0.035 * (1.0 - d) * heat_size.y / wide;
		}
	}
	return uv;
}

void fragment() {
	vec2 uv = SCREEN_UV;
	if (plain) {
		ALBEDO = textureLod(screen, uv, 0.0).rgb + textureLod(depth_map, uv, 0.0).r * 0.0001;
	} else {
	uv = bent(uv, VIEWPORT_SIZE.x / VIEWPORT_SIZE.y);
	// The jet's structure in front of this place, if the helmet looks through it.
	vec2 size = vec2(textureSize(depth_map, 0)), depth_at = uv;
	bool structure = false;
	ivec2 pixel = ivec2(uv * size);
	if (helmet > 0.0) {
		vec4 limit = PROJECTION_MATRIX * vec4(0.0, 0.0, -sharp_distance, 1.0);
		float near_depth = limit.z / limit.w * 0.5 + 0.5;
		ivec2 block = pixel / 2;
		structure = marked(block, near_depth) || marked(block + ivec2(1, 0), near_depth) || marked(block - ivec2(1, 0), near_depth) || marked(block + ivec2(0, 1), near_depth) || marked(block - ivec2(0, 1), near_depth);
		if (structure) {
			depth_at = (vec2(block * 2) + 1.5) / size;
		}
	}
	vec3 view = view_position(uv, depth_at, INV_PROJECTION_MATRIX);
	float dist = length(view);
	vec3 world = (INV_VIEW_MATRIX * vec4(view, 1.0)).xyz;
	vec3 color = textureLod(screen, uv, 0.0).rgb;

	// Smooths edges: where brightness jumps, average along the edge.
	if (structure) {
		// Fill in what is behind from the pixels around that show it. That makes it a little blurry, as cameras are.
		vec3 seen = vec3(0.0);
		float count = 0.0;
		for (int i = 0; i < 20; i++) {
			float a = float(i) * 2.39996, r = sqrt((float(i) + 0.6) / 20.0) * 6.4 * size.y / 918.0;
			ivec2 at = clamp(pixel + ivec2(round(vec2(cos(a), sin(a)) * r)), ivec2(0), ivec2(size) - 1);
			float free = (at.x & 1) + (at.y & 1) > 0 ? 1.0 : 0.0;
			seen += texelFetch(screen, at, 0).rgb * free;
			count += free;
		}
		vec3 solid = texelFetch(screen, pixel / 2 * 2, 0).rgb;
		color = mix(solid, seen / max(count, 1.0), helmet);
	} else if (smooth_edges) {
	vec2 px = 1.0 / vec2(textureSize(screen, 0));
	const vec3 LUMA = vec3(0.3, 0.55, 0.15);
	float m = dot(color, LUMA), nw = dot(textureLod(screen, uv + vec2(-0.5, -0.5) * px, 0.0).rgb, LUMA), ne = dot(textureLod(screen, uv + vec2(0.5, -0.5) * px, 0.0).rgb, LUMA);
	float sw = dot(textureLod(screen, uv + vec2(-0.5, 0.5) * px, 0.0).rgb, LUMA), se = dot(textureLod(screen, uv + vec2(0.5, 0.5) * px, 0.0).rgb, LUMA);
	float least = min(m, min(min(nw, ne), min(sw, se))), most = max(m, max(max(nw, ne), max(sw, se)));
	if (most - least > max(0.02, most * 0.14)) {
		vec2 way = vec2((sw + se) - (nw + ne), (nw + sw) - (ne + se));
		way = clamp(way / (min(abs(way.x), abs(way.y)) + most * 0.06), vec2(-3.0), vec2(3.0)) * px;
		vec3 pair = 0.5 * (textureLod(screen, uv - way * 0.17, 0.0).rgb + textureLod(screen, uv + way * 0.17, 0.0).rgb);
		vec3 wide = pair * 0.5 + 0.25 * (textureLod(screen, uv - way * 0.5, 0.0).rgb + textureLod(screen, uv + way * 0.5, 0.0).rgb);
		float w = dot(wide, LUMA);
		color = w < least || w > most ? pair : wide;
	}
	}

	float moving = smoothstep(sharp_distance, sharp_distance * 1.6, dist);
	if (blur > 0.0 && moving > 0.0) {
		vec4 before = last_view * vec4(world, 1.0);
		vec2 path = (uv - (before.xy / before.w * 0.5 + 0.5)) * blur * moving;
		float len = length(path * VIEWPORT_SIZE);
		path *= min(1.0, longest * VIEWPORT_SIZE.y / 1080.0 / max(len, 0.001));
		if (len > 1.2) {
			float noise = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715)))) - 0.5;
			// Never smear the sharp jet into the background. Depth runs from 1 (near) to 0 (far).
			vec4 edge_at = PROJECTION_MATRIX * vec4(0.0, 0.0, -sharp_distance, 1.0);
			float total = 1.0, sharp_depth = edge_at.z / edge_at.w * 0.5 + 0.5;
			for (int i = 0; i < 5; i++) {
				vec2 at = uv + path * ((float(i) + 0.5 + noise) / 5.0 - 0.5);
				float use = step(textureLod(depth_map, at, 0.0).r, sharp_depth);
				color += textureLod(screen, at, 0.0).rgb * use;
				total += use;
			}
			color /= total;
		}
	}

	vec4 cloud = textureLod(cloud_view, uv - 0.5 / vec2(textureSize(cloud_view, 0)), 0.0);
	if (cloud.a > 0.003) {
		cloud.rgb /= cloud.a;
		float far = cloud.b * cloud.b * reach;
		bool sky = textureLod(depth_map, depth_at, 0.0).r < 0.0000001;
		float front = sky ? 1.0 : smoothstep(-250.0, 350.0, dist - far);
		vec3 dir = normalize(world - CAMERA_POSITION_WORLD), at = CAMERA_POSITION_WORLD + dir * far;
		vec3 tone = sun_light * cloud.r * 1.25 + sky_light * cloud.g * 0.95 + vec3(0.55, 0.62, 0.85) * flash * (0.25 + cloud.g);
		tone = mix(tone, haze_color(CAMERA_POSITION_WORLD, at), haze_amount(CAMERA_POSITION_WORLD, at));
		color = mix(color, tone, cloud.a * front);
	}

	// Sunbeams: air on the way to the sun glows where nothing blocks the light.
	if (beams > 0.0 && sun_spot.z > 0.0) {
		vec3 dir = normalize(world - CAMERA_POSITION_WORLD);
		float toward = max(dot(dir, sun_dir), 0.0), glow = toward * toward * toward * toward;
		glow *= 0.35 + 0.65 * glow;
		if (glow > 0.02) {
			vec2 way = (sun_spot.xy - uv) * 0.92;
			float noise = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715)))), sum = 0.0;
			for (int i = 0; i < 7; i++) {
				vec2 at = uv + way * (float(i) + noise) / 7.0;
				float open = step(0.0, at.x) * step(at.x, 1.0) * step(0.0, at.y) * step(at.y, 1.0);
				// Off the picture nothing is known: count it as half open.
				float free = mix(0.5, step(textureLod(depth_map, at, 0.0).r, 0.0000001) * (1.0 - textureLod(cloud_view, at, 0.0).a * 0.8), open);
				sum += free * (1.0 - float(i) * 0.04);
			}
			color += sun_light * vec3(1.0, 0.92, 0.8) * sum * 0.143 * glow * beams * sun_spot.z;
		}
	}

	// Anamorphic lens: the sun stretches into a wide blue streak, with soft ovals mirrored through the
	// middle of the picture. All of it is computed, not blurred, so it costs next to nothing.
	if (lens > 0.0 && sun_spot.z > 0.0) {
		vec2 d = uv - sun_spot.xy, wide = vec2(d.x * VIEWPORT_SIZE.x / VIEWPORT_SIZE.y, d.y);
		float streak = exp(-abs(wide.y) * 260.0) * exp(-abs(wide.x) * 1.7) + exp(-abs(wide.y) * 60.0) * exp(-abs(wide.x) * 4.5) * 0.35;
		vec3 flare = vec3(0.30, 0.55, 1.0) * streak * 0.9;
		flare += vec3(1.0, 0.75, 0.5) * exp(-dot(wide, wide) * 42.0) * 0.22;
		vec2 axis = 0.5 - sun_spot.xy;
		for (int i = 0; i < 4; i++) {
			float k = 0.55 + float(i) * 0.47, size = 0.030 + 0.028 * fract(float(i) * 0.618 + 0.3);
			vec2 g = uv - (sun_spot.xy + axis * k * 1.25);
			float oval = length(vec2(g.x * VIEWPORT_SIZE.x / VIEWPORT_SIZE.y * 0.72, g.y)) / size;
			flare += mix(vec3(0.25, 0.7, 0.55), vec3(0.75, 0.4, 0.85), fract(float(i) * 0.618)) * (smoothstep(1.0, 0.86, oval) * 0.5 + smoothstep(1.0, 0.9, oval) * smoothstep(0.7, 0.98, oval)) * 0.028;
		}
		// How much of the sun is in sight; only asked where the flare would show at all.
		if (max(flare.r, max(flare.g, flare.b)) > 0.003) {
			float sun_seen = 0.0;
			for (int i = 0; i < 8; i++) {
				float a = float(i) * 2.39996, r = sqrt((float(i) + 0.5) / 8.0) * 0.012;
				vec2 at = sun_spot.xy + vec2(cos(a) * VIEWPORT_SIZE.y / VIEWPORT_SIZE.x, sin(a)) * r;
				float inside = step(0.0, at.x) * step(at.x, 1.0) * step(0.0, at.y) * step(at.y, 1.0);
				sun_seen += inside * step(textureLod(depth_map, at, 0.0).r, 0.0000001) * (1.0 - textureLod(cloud_view, at, 0.0).a);
			}
			float power = dot(sun_light, vec3(0.3, 0.55, 0.15));
			color += flare * mix(vec3(1.0), sun_light / max(power, 0.001), 0.4) * power * 0.55 * sun_seen * sun_spot.z / 8.0 * lens;
		}
	}

	color *= 1.0 + vec3(0.9, 1.0, 1.25) * flash * 0.9;
	vec2 c = uv - 0.5;
	color *= 1.0 - dot(c, c) * vignette * 1.6;
	color *= 1.0 - helmet * 0.62 * smoothstep(0.22, 0.74, length(c * vec2(1.05, 1.0)));
	float grey = dot(color, vec3(0.25, 0.6, 0.15));
	color = max(mix(vec3(grey), color, saturation), vec3(0.0));
	// Warm light, slightly cool shadows.
	color *= mix(vec3(0.95, 0.99, 1.07), vec3(1.035, 1.0, 0.955), smoothstep(0.0, 0.7, grey));
	float edge = smoothstep(0.75, 0.1, length(c * vec2(1.15, 1.0)) / max(1.0 - blackout, 0.001) * 0.8 + blackout * 0.5);
	color = mix(color, mix(vec3(grey), color, 0.2) * edge, blackout);
	color = mix(color, vec3(grey * 0.8 + 0.1, 0.0, 0.0), redout * 0.75);
	ALBEDO = color;
	}
}
