shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, fog_disabled, blend_add, shadows_disabled;

// The wall around a dogfight: a net of light that shows only when you come close to it.
uniform vec3 tone : source_color = vec3(1.0, 0.32, 0.16);
uniform float now = 0.0;

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float far = distance(world, CAMERA_POSITION_WORLD);
	vec2 p = vec2(UV.x * 240.0, world.y / 80.0);
	vec2 line = abs(fract(p) - 0.5), wide = fwidth(p) * 1.4 + 0.01;
	float net = max(smoothstep(0.5 - wide.x, 0.5, line.x), smoothstep(0.5 - wide.y, 0.5, line.y));
	float near = 1.0 - smoothstep(250.0, 1500.0, far);
	float wave = 0.6 + 0.4 * sin(world.y * 0.02 - now * 3.0);
	ALBEDO = tone * near * (net * 0.55 * wave + 0.05);
	ALPHA = 1.0;
}
