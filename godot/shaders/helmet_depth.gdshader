shader_type spatial;
render_mode unshaded, fog_disabled, blend_mix, depth_draw_always, depth_test_inverted, cull_disabled, shadows_disabled;

// Runs right after post.gdshader while the pilot looks through the jet's structure. The pixels that mark
// the structure get the distance of the world behind them, so that shadows, vapor and foam, which are
// drawn later, do not show a hole there. The picture itself does not change.
uniform sampler2D depth_map : hint_depth_texture, filter_nearest, repeat_disable;
uniform float sharp_distance = 14.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

void fragment() {
	ivec2 pixel = ivec2(FRAGCOORD.xy);
	vec4 limit = PROJECTION_MATRIX * vec4(0.0, 0.0, -sharp_distance, 1.0);
	if ((pixel.x & 1) + (pixel.y & 1) > 0 || texelFetch(depth_map, pixel, 0).r < limit.z / limit.w * 0.5 + 0.5) {
		discard;
	}
	DEPTH = texelFetch(depth_map, min(pixel + 1, textureSize(depth_map, 0) - 1), 0).r;
	ALBEDO = vec3(0.0);
	ALPHA = 0.0;
}