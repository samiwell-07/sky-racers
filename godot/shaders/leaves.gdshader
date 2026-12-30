shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;

#include "air.gdshaderinc"

uniform float view_distance = 4400.0;
uniform float now = 0.0;

varying vec3 world_pos;
varying vec3 tone;
varying float lit;
varying float up;
varying vec3 local;
varying float leafy;
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;

void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	float dist = length(root - CAMERA_POSITION_WORLD);
	// Trees grow out of the ground at the edge of the view instead of popping in.
	VERTEX *= 1.0 - smoothstep(view_distance * 0.82, view_distance * 0.98, dist);
	float sway = VERTEX.y * VERTEX.y * 0.012 * (1.0 - smoothstep(150.0, 400.0, dist));
	VERTEX.x += sin(now * 1.7 + root.x * 0.21 + root.z * 0.13) * sway;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	tone = COLOR.rgb * (0.8 + 0.4 * fract(sin(dot(floor(root.xz), vec2(12.9898, 78.233))) * 43758.5));
	lit = sun_visible(root + vec3(0.0, 8.0, 0.0));
	up = VERTEX.y;
	local = VERTEX * length(MODEL_MATRIX[1].xyz);
	// Trunks are the only brown parts.
	leafy = COLOR.g > COLOR.r ? 1.0 : 0.0;
}

void fragment() {
	// Clumps of leaves or needles up close: they break the outline and catch light one by one.
	float near = 1.0 - smoothstep(120.0, 420.0, length(world_pos - CAMERA_POSITION_WORLD));
	vec3 clump = vec3(0.5);
	if (near > 0.0 && leafy > 0.4) {
		vec3 q = local * 0.21;
		clump = (texture(noise_map, q.xy + q.z * 0.37).rgb + texture(noise_map, q.zy * 1.13 + q.x * 0.29).gbr) * 0.5;
		float edge = 1.0 - abs(dot(NORMAL, VIEW));
		if (clump.r < 0.30 + edge * 0.22 && near > 0.3) {
			discard;
		}
	}
	// Round shading on both sides of the thin branches.
	vec3 n = FRONT_FACING ? NORMAL : -NORMAL, sun = (VIEW_MATRIX * vec4(sun_dir, 0.0)).xyz;
	n = normalize(n + (clump - 0.5) * 1.5 * near);
	float shade = mix(0.55, 1.0, smoothstep(0.05, 0.7, up)) * mix(1.0, 0.45 + clump.g * 1.15, near);
	// Leaves let some light through, so trees glow when the sun is behind them.
	float front = clamp(dot(n, sun) * 0.7 + 0.3, 0.0, 1.0), through = pow(clamp(dot(-VIEW, sun), 0.0, 1.0), 4.0) * 0.55;
	vec3 light = sky_light * shade * 0.95 + sun_light * lit * (max(sun_dir.y, 0.0) * 0.06 + front + through);
	ALBEDO = mix(tone * 1.3 * mix(vec3(1.0), vec3(1.25, 1.05, 0.7), (clump.b - 0.5) * near) * light, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
