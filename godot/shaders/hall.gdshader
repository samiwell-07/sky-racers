shader_type spatial;
render_mode ambient_light_disabled;

#include "gloss.gdshaderinc"

// The hangar: concrete, painted steel and lamps. COLOR.a = 0 marks a lamp.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform bool floor_part = false;

varying vec3 local;
varying vec3 local_n;
varying vec3 world_pos;

void vertex() {
	local = VERTEX;
	local_n = NORMAL;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

// Light of the three long lamps under the roof (at x = -14, 0 and 14) and of the open door.
vec3 hall_light(vec3 p, vec3 n) {
	float sum = 0.10;
	for (int k = -1; k <= 1; k++) {
		vec2 to = vec2(float(k) * 14.0 - p.x, 10.6 - p.y);
		float d = max(length(to), 0.8), ends = smoothstep(26.0, 14.0, abs(p.z));
		sum += (max(dot(n.xy, to / d), 0.0) + 0.12) / d * 2.6 * ends;
	}
	vec3 door = sky_light * 0.55 * smoothstep(30.0, -30.0, p.z) * (0.35 + 0.65 * max(-n.z, 0.0) + 0.2 * max(n.y, 0.0));
	return vec3(1.0, 0.95, 0.86) * sum * hall_power + door;
}

void fragment() {
	vec3 a = abs(local_n);
	vec2 q = a.y > 0.6 ? local.xz : (a.x > a.z ? local.zy : local.xy);
	vec4 big = texture(noise_map, q * 0.031), mid = texture(noise_map, q * 0.21), fine = texture(noise_map, q * 1.7);
	vec3 albedo = COLOR.rgb;
	float rough = 0.7, metal = 0.0;
	if (floor_part) {
		// Sealed concrete: slabs, tire marks, oil, and a shine that comes and goes.
		vec2 slab = abs(fract(q / 6.0) - 0.5) * 6.0;
		float joint = 1.0 - smoothstep(0.015, 0.05, 3.0 - max(slab.x, slab.y));
		albedo *= (0.72 + big.r * 0.4) * (0.86 + fine.g * 0.26) * (1.0 - joint * 0.6);
		float oil = smoothstep(0.68, 0.86, mid.b * 0.5 + big.g * 0.5);
		albedo *= 1.0 - oil * 0.45;
		rough = clamp(0.16 + mid.r * 0.30 + joint * 0.4 - oil * 0.08, 0.06, 1.0);
	} else {
		albedo *= (0.78 + big.r * 0.36) * (0.9 + mid.g * 0.2);
		// Ribbed steel sheets on the walls and roof.
		rough = 0.5 + mid.r * 0.25;
	}
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz), view = normalize(CAMERA_POSITION_WORLD - world_pos);
	gloss_color = albedo;
	gloss_metal = metal;
	gloss_rough = max(rough, 0.35);
	ALBEDO = albedo;
	SPECULAR = 0.0;
	ROUGHNESS = rough;
	vec3 light = hall_light(local, local_n);
	if (COLOR.a < 0.5) {
		EMISSION = COLOR.rgb;
		ALPHA = 1.0;
	} else if (floor_part) {
		float rim = 0.035 + 0.5 * pow(1.0 - clamp(dot(n, view), 0.0, 1.0), 4.0);
		// What the floor mirrors is really drawn, upside down, below it.
		float mirror = rim * (1.0 - smoothstep(0.12, 0.5, rough) * 0.75);
		EMISSION = albedo * light / max(1.0 - mirror * 1.6, 0.3);
		ALPHA = 1.0 - mirror * 1.6;
	} else {
		EMISSION = albedo * light;
		ALPHA = 1.0;
	}
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
