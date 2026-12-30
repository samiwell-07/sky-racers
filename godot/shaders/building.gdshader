shader_type spatial;
render_mode ambient_light_disabled, specular_disabled;

#include "air.gdshaderinc"

// Houses and towers: windows are drawn by the shader, reflect the sky by day and light up at dusk.
uniform bool tower = false;

varying vec3 world_pos;
varying vec3 world_normal;
varying vec3 local;
varying vec3 side;
varying float lit;
varying float id;

void vertex() {
	vec3 scale = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	local = VERTEX * scale;
	side = NORMAL;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	lit = sun_visible(world_pos + vec3(0.0, 4.0, 0.0));
	id = fract(sin(dot(floor(MODEL_MATRIX[3].xz), vec2(12.9898, 78.233))) * 43758.5);
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7)) + id * 91.0) * 43758.5453);
}

void fragment() {
	vec3 albedo = COLOR.rgb, glow = vec3(0.0);
	float dist = length(world_pos - CAMERA_POSITION_WORLD);
	if (abs(side.y) < 0.5) {
		vec2 cell = tower ? vec2(3.1, 3.7) : vec2(3.6, 3.0);
		vec2 g = vec2(abs(side.x) > 0.5 ? local.z : local.x, local.y - (tower ? 1.0 : 0.7)) / cell;
		vec2 f = fract(g), room = floor(g);
		// Soft edges, wider with distance, so far windows blend instead of flickering.
		vec2 e = fwidth(g) * 0.75 + 0.02;
		vec2 lo = tower ? vec2(0.12, 0.2) : vec2(0.3, 0.32), hi = tower ? vec2(0.88, 0.86) : vec2(0.7, 0.8);
		vec2 inside = smoothstep(lo - e, lo + e, f) * (1.0 - smoothstep(hi - e, hi + e, f));
		float win = inside.x * inside.y * step(0.0, g.y);
		vec3 view = normalize(CAMERA_POSITION_WORLD - world_pos), r = reflect(-view, world_normal);
		r.y = abs(r.y);
		vec3 sky = air_color(normalize(r + vec3(0.0, 0.05, 0.0)));
		float mirror = 0.12 + 0.88 * pow(1.0 - clamp(dot(view, world_normal), 0.0, 1.0), 4.0);
		float dusk = 1.0 - smoothstep(0.02, 0.2, sun_dir.y);
		float on = step(1.0 - dusk * 0.62, hash(room + side.xz * 17.0));
		vec3 lamp = mix(vec3(1.0, 0.62, 0.28), vec3(0.85, 0.9, 1.0), step(0.8, hash(room.yx + 3.0))) * (0.5 + hash(room + 7.0));
		albedo = mix(albedo * mix(0.86, 1.0, smoothstep(0.0, 14.0, local.y)), vec3(0.02), win);
		glow = win * (sky * mirror * 0.8 + lamp * on * 1.5);
	} else if (tower) {
		albedo = vec3(0.1, 0.1, 0.105);
	}
	ALBEDO = albedo;
	ROUGHNESS = 1.0;
	EMISSION = albedo * (sky_light * (0.6 + 0.4 * world_normal.y) + sun_light * max(sun_dir.y, 0.0) * 0.08 * lit) + glow;
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	DIFFUSE_LIGHT += clamp(dot(NORMAL, LIGHT), 0.0, 1.0) * ATTENUATION * LIGHT_COLOR * lit / PI;
}
