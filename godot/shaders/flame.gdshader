shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, fog_disabled;

// Afterburner: a hot core with shock diamonds inside a soft orange flame.
uniform float power = 0.0;
uniform float now = 0.0;

varying float along;
varying vec3 normal_view;

void vertex() {
	along = UV.y;
	float flutter = 1.0 + sin(now * 61.0 + along * 9.0) * 0.03 + sin(now * 37.0 + along * 5.0) * 0.04;
	VERTEX.xy *= flutter;
	VERTEX.z *= (0.25 + 0.75 * power) * (1.0 + sin(now * 47.0) * 0.05);
	normal_view = normalize((MODELVIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	float facing = abs(dot(normalize(normal_view), VIEW));
	float body = pow(facing, 1.7);
	float fade = pow(1.0 - along, 1.6) * smoothstep(0.0, 0.03, along);
	float diamonds = pow(0.5 + 0.5 * cos(along * 44.0 / (0.4 + 0.6 * power)), 5.0) * (1.0 - smoothstep(0.1, 0.62, along));
	vec3 outer = vec3(1.0, 0.33, 0.08) * 1.3, core = vec3(0.62, 0.7, 1.0) * 2.2;
	vec3 color = outer * body * fade + mix(vec3(1.0, 0.66, 0.4), core, 0.55) * pow(facing, 5.0) * fade * (0.8 + diamonds * 3.2);
	ALBEDO = color * power * 2.6;
	ALPHA = 1.0;
}
