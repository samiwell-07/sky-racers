shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;

#include "air.gdshaderinc"

uniform float view_distance = 4400.0;
uniform float now = 0.0;

varying vec3 world_pos;
varying vec3 tone;
varying float lit;
varying float up;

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
}

void fragment() {
	// Round shading on both sides of the thin branches.
	vec3 n = FRONT_FACING ? NORMAL : -NORMAL, sun = (VIEW_MATRIX * vec4(sun_dir, 0.0)).xyz;
	float shade = mix(0.45, 1.0, smoothstep(0.05, 0.7, up));
	// Leaves let some light through, so trees glow when the sun is behind them.
	float front = clamp(dot(n, sun) * 0.7 + 0.3, 0.0, 1.0), through = pow(clamp(dot(-VIEW, sun), 0.0, 1.0), 4.0) * 0.55;
	vec3 light = sky_light * shade * 0.95 + sun_light * lit * (max(sun_dir.y, 0.0) * 0.06 + front + through);
	ALBEDO = mix(tone * light, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
