shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;

#include "air.gdshaderinc"
#include "leave_out.gdshaderinc"

// Trees too far away for their leaves to show: everything is worked out per corner, so that
// thousands of them cost the graphics chip almost nothing.
uniform float view_distance = 4400.0;

varying vec3 color;

void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	float dist = length(root - CAMERA_POSITION_WORLD);
	VERTEX *= kept(root) * (1.0 - smoothstep(view_distance * 0.82, view_distance * 0.98, dist));
	vec3 pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, n = normalize(MODEL_NORMAL_MATRIX * NORMAL), view = normalize(CAMERA_POSITION_WORLD - pos);
	n = dot(n, view) < 0.0 ? -n : n;
	vec3 tone = COLOR.rgb * (0.8 + 0.4 * fract(sin(dot(floor(root.xz), vec2(12.9898, 78.233))) * 43758.5));
	float lit = sun_visible(root + vec3(0.0, 8.0, 0.0)), shade = mix(0.55, 1.0, smoothstep(0.05, 0.7, VERTEX.y));
	float front = clamp(dot(n, sun_dir) * 0.7 + 0.3, 0.0, 1.0), through = pow(clamp(dot(-view, sun_dir), 0.0, 1.0), 4.0) * 0.55;
	vec3 light = sky_light * shade * 0.95 + sun_light * lit * (max(sun_dir.y, 0.0) * 0.06 + front + through);
	color = mix(tone * 1.3 * light, haze_color(CAMERA_POSITION_WORLD, pos), haze_amount(CAMERA_POSITION_WORLD, pos));
}

void fragment() {
	ALBEDO = color;
}
