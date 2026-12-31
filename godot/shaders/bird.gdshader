shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// A gull. COLOR.r = how far out on the wing; INSTANCE_CUSTOM: x = its own beat, y = how hard it flaps.
uniform float now = 0.0;

varying vec3 world_pos;
varying float out_on_wing;

void vertex() {
	out_on_wing = COLOR.r;
	float beat = sin(now * (7.0 + INSTANCE_CUSTOM.y * 7.0) + INSTANCE_CUSTOM.x * 6.283), glide = mix(0.25, 1.0, INSTANCE_CUSTOM.y);
	VERTEX.y += (beat * 0.75 * glide + 0.22) * COLOR.r * COLOR.r * 0.8;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 white = mix(vec3(0.62), vec3(0.05), smoothstep(0.80, 0.95, out_on_wing));
	vec3 seen = white * (sky_light * 0.9 + sun_light * 0.35 * max(sun_dir.y, 0.1));
	ALBEDO = mix(seen, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}