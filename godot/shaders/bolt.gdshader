shader_type spatial;
render_mode unshaded, fog_disabled, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

uniform float power = 0.0;

void fragment() {
	float edge = 1.0 - abs(UV.x);
	ALBEDO = (vec3(0.75, 0.82, 1.0) * pow(edge, 8.0) * 30.0 + vec3(0.35, 0.42, 1.0) * edge * edge * 1.6) * power * COLOR.r;
	ALPHA = 1.0;
}