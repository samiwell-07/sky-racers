shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// The long white line behind an airliner. UV.x runs across, UV.y back from the engines (0 to 1).
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float x = abs(UV.x * 2.0 - 1.0), old = UV.y;
	float n = texture(noise_map, vec2(UV.x * 0.10, UV.y * 6.0)).r * 0.6 + texture(noise_map, vec2(UV.x * 0.3 + 0.4, UV.y * 23.0)).g * 0.4;
	float body = smoothstep(1.0, 0.25, x + (n - 0.5) * (0.5 + old * 1.6)) * smoothstep(0.0, 0.004, old) * (1.0 - smoothstep(0.35, 1.0, old)) * mix(1.0, 0.6 + n * 0.6, old);
	float haze = haze_amount(CAMERA_POSITION_WORLD, world_pos);
	ALBEDO = mix(sky_light * 0.9 + sun_light * 0.42, haze_color(CAMERA_POSITION_WORLD, world_pos), haze);
	ALPHA = body * mix(0.85, 0.5, old);
}