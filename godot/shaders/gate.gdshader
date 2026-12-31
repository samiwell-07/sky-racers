shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, fog_disabled, blend_mix, shadows_disabled;

// A gate made of light. NORMAL points from the middle of its bar outward: the bar gets thicker with
// distance, so that it can still be seen from far away.
uniform vec4 tone : source_color = vec4(0.3, 1.0, 0.6, 1.0);
uniform float power = 2.0;
uniform float now = 0.0;

varying float far;
varying float curtain;

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	far = distance(world, CAMERA_POSITION_WORLD);
	curtain = COLOR.r;
	VERTEX += NORMAL * max(0.45, far * 0.0019) * (1.0 - curtain);
}

void fragment() {
	float seen = exp(-far / 12000.0);
	if (curtain > 0.5) {
		// Faint arrows run toward the middle and show where to fly.
		vec2 p = abs(UV * 2.0 - 1.0);
		float ring = max(p.x, p.y), wave = fract(ring * 2.5 + now * 0.7);
		ALPHA = tone.a * seen * smoothstep(0.35, 1.0, ring) * (0.05 + 0.17 * smoothstep(0.55, 0.95, wave) * (1.0 - smoothstep(0.95, 1.0, wave))) * smoothstep(40.0, 200.0, far);
		ALBEDO = tone.rgb * power;
	} else {
		ALPHA = tone.a * seen;
		ALBEDO = tone.rgb * power;
	}
}
