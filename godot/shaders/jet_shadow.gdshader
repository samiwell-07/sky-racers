shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// The shadow of a jet, laid over the ground: its outline from above, blurred more the higher it flies.
uniform sampler2D outline : filter_linear_mipmap, repeat_disable;
uniform float strength = 0.6;
uniform float blur = 0.0;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	ALBEDO = haze_color(CAMERA_POSITION_WORLD, world_pos) * haze_amount(CAMERA_POSITION_WORLD, world_pos);
	ALPHA = textureLod(outline, UV, blur).r * strength * (1.0 - haze_amount(CAMERA_POSITION_WORLD, world_pos));
}