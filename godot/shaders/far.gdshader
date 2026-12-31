shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"

// Land and sea beyond about 18 km in one simple surface, for the view from high up. The colors are
// the averages of what ground.gdshader and water.gdshader show from a distance.
// COLOR: R = water, G = sand above one half and forest below, B = open to the sky, A = depth of the water.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float snow_line = 620.0;

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = NORMAL;
	// The earth is round: at 100 km the ground lies 800 m lower.
	vec2 away = world_pos.xz - CAMERA_POSITION_WORLD.xz;
	VERTEX.y -= dot(away, away) / 12742000.0;
}

void fragment() {
	vec4 info = clamp(COLOR, 0.0, 1.0);
	vec3 n = normalize(world_normal), view = normalize(CAMERA_POSITION_WORLD - world_pos);
	vec4 big = texture(noise_map, world_pos.xz / 2600.0), huge = texture(noise_map, world_pos.xz / 17000.0);
	float patches = big.r * 0.6 + big.g * 0.4, slope = 1.0 - n.y, y = world_pos.y;
	float steep = smoothstep(0.12, 0.28, slope + (big.g - 0.5) * 0.12);
	steep = max(steep, smoothstep(snow_line - 220.0, snow_line, y + (patches - 0.5) * 260.0) * 0.75);
	float snow = smoothstep(snow_line - 40.0, snow_line + 130.0, y + (patches - 0.5) * 240.0) * (1.0 - smoothstep(0.30, 0.55, slope));
	float sand = clamp(info.g * 2.0 - 1.0, 0.0, 1.0), woods = clamp(1.0 - info.g * 2.0, 0.0, 1.0), sea = smoothstep(0.4, 0.6, info.r);
	vec3 grass = mix(vec3(0.118, 0.106, 0.030), vec3(0.090, 0.092, 0.022), smoothstep(0.38, 0.6, patches));
	vec3 land = mix(grass, mix(vec3(0.150, 0.118, 0.070), vec3(0.168, 0.155, 0.142), smoothstep(140.0, 460.0, y)), steep);
	land = mix(land, vec3(0.245, 0.205, 0.150), sand * (1.0 - steep));
	land = mix(land, mix(vec3(0.050, 0.078, 0.024), vec3(0.026, 0.047, 0.022), smoothstep(80.0, 320.0, y)), smoothstep(0.1, 0.5, woods));
	land *= mix(0.82, 1.16, huge.a) * mix(0.9, 1.1, big.b);
	land = mix(land, vec3(0.80, 0.84, 0.90), snow);
	float lit = cloud_shadow(world_pos), open = clamp(0.35 + info.b * 1.1, 0.0, 1.0);
	vec3 light = sky_light * (0.55 + 0.45 * n.y) * open + sun_light * (clamp(dot(n, sun_dir), 0.0, 1.0) + max(sun_dir.y, 0.0) * 0.05) * lit;
	vec3 seen = land * light;
	if (sea > 0.0) {
		vec3 water = mix(vec3(0.05, 0.17, 0.165), vec3(0.009, 0.040, 0.066), 1.0 - exp(-info.a * 7.0)) * (sky_light + sun_light * max(sun_dir.y, 0.0) * 0.32 * lit);
		vec3 r = vec3(-view.x, abs(view.y) + 0.12, -view.z), h = normalize(sun_dir + view);
		water = mix(water, air_color(normalize(r)), 0.02 + 0.70 * pow(1.0 - clamp(view.y, 0.0, 1.0), 5.0));
		// The sun on a rough sea, spread out wide.
		water += sun_light * lit * pow(max(h.y, 0.0), 90.0) * 0.30 * (0.7 + 0.6 * big.a);
		seen = mix(seen, water, sea);
	}
	ALBEDO = mix(seen, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}