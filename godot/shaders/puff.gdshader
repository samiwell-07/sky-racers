shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, shadows_disabled, cull_disabled;

#include "air.gdshaderinc"

// One puff of fire, smoke, spray or dust. Particles hand over their turn (INSTANCE_CUSTOM.x) and age
// (INSTANCE_CUSTOM.y, 0 to 1). COLOR = tint of the smoke, and how thick it is.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
// How hot a puff starts, and how fast it cools down to plain smoke.
uniform float heat = 0.0;
uniform float cooling = 2.2;
uniform float sun_share = 1.0;
// 1 = fine spray, which light passes through: no dark side.
uniform float airy = 0.0;

varying flat float age;
varying flat float id;
varying vec2 spread;

void vertex() {
	float size = length(MODEL_MATRIX[0].xyz), c = cos(INSTANCE_CUSTOM.x), s = sin(INSTANCE_CUSTOM.x);
	spread = UV * 2.0 - 1.0;
	VERTEX = vec3(mat2(vec2(c, s), vec2(-s, c)) * VERTEX.xy * size, 0.0);
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
	age = INSTANCE_CUSTOM.y;
	id = fract(float(INSTANCE_ID) * 0.61803);
}

void fragment() {
	float r = length(spread);
	vec2 q = spread * 0.16 + vec2(id * 7.0, id * 3.0);
	vec4 big = texture(noise_map, q + vec2(0.0, age * 0.10)), fine = texture(noise_map, q * 2.9 - vec2(age * 0.13, 0.0));
	float lump = big.r * 0.62 + fine.g * 0.38;
	// Ragged edges that eat their way inward as the puff gets old.
	float body = smoothstep(1.0, 0.45, r + (0.5 - lump) * 1.15 + age * age * 0.35);
	float alpha = body * COLOR.a * smoothstep(0.0, 0.06, age) * (1.0 - smoothstep(0.45, 1.0, age));
	if (alpha < 0.004) {
		discard;
	}
	// Round shading: the side toward the sun is bright.
	vec3 n = normalize(vec3(spread + (big.gb - 0.5) * 1.3, 0.75)), sun = (VIEW_MATRIX * vec4(sun_dir, 0.0)).xyz;
	vec3 smoke = COLOR.rgb * (sky_light * (0.65 + 0.35 * n.y) + sun_light * sun_share * mix(clamp(dot(n, sun) * 0.6 + 0.32, 0.0, 1.0), 0.62, airy) * 0.8) * mix(0.55 + 0.7 * lump, 1.0, airy * 0.7);
	float hot = clamp(heat * (1.15 - age * cooling) + (lump - 0.55) * 1.1 - r * 0.35, 0.0, 1.0) * step(0.001, heat);
	vec3 fire = mix(vec3(0.75, 0.07, 0.008), vec3(1.0, 0.62, 0.20), smoothstep(0.25, 0.9, hot)) * hot * hot * 9.0;
	ALBEDO = smoke * (1.0 - hot * 0.8) + fire;
	ALPHA = clamp(alpha * (1.0 + hot), 0.0, 1.0);
}
