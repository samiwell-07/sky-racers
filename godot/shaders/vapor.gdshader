shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, fog_disabled, blend_mix;

#include "air.gdshaderinc"

// Vapor trails, dust and smoke: soft, lit by the sun and the sky.
uniform vec3 tone : source_color = vec3(1.0);
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float edge = 1.0 - abs(UV.x * 2.0 - 1.0);
	// Wisps that wind around the middle, torn more and more as they get older and thinner.
	float n = texture(noise_map, vec2(UV.x * 0.13, UV.y * 0.05)).r, fine = texture(noise_map, vec2(UV.x * 0.35 + UV.y * 0.06, UV.y * 0.21)).g;
	float torn = n * 0.6 + fine * 0.4;
	edge = clamp(edge + (torn - 0.5) * 0.9, 0.0, 1.0);
	ALPHA = clamp(COLOR.a * smoothstep(0.05, 0.95, edge) * edge * (0.25 + torn * 1.35), 0.0, 1.0);
	vec3 light = sky_light * 1.1 + sun_light * 0.3 * sun_visible(world_pos);
	ALBEDO = mix(tone * COLOR.rgb * light, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
