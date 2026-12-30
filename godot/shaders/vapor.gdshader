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
	float n = texture(noise_map, vec2(UV.x * 0.13, UV.y * 0.05)).r;
	ALPHA = COLOR.a * smoothstep(0.0, 0.7, edge) * (0.55 + n * 0.7);
	vec3 light = sky_light * 1.1 + sun_light * 0.3 * sun_visible(world_pos);
	ALBEDO = mix(tone * COLOR.rgb * light, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
