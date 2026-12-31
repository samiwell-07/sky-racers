shader_type spatial;
render_mode unshaded, fog_disabled, cull_front, depth_test_disabled, depth_draw_never, shadows_disabled;

#include "air.gdshaderinc"

// Water vapor around a jet, as a real volume: walks along each line of sight through the box around
// the jet and adds up how thick the vapor is. Two kinds: the cloud that hard turns tear off the
// wings, and the cone that forms around the body at very high speed. Everything is in jet axes.
uniform sampler2D depth_map : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler3D puff_map : filter_linear, repeat_enable;
uniform float wing = 0.0;
uniform float cone = 0.0;
// Meters flown, so that the pattern streams back with the air.
uniform float flown = 0.0;
uniform float sun_share = 1.0;
// Front edge at the root and at the tip, then back edge at the root and at the tip (z).
uniform vec4 edges = vec4(-2.0, 1.0, 4.0, 2.5);
uniform float half_span = 6.5;
uniform vec3 box_middle = vec3(0.0);
uniform vec3 box_half = vec3(8.0, 3.0, 7.0);

varying vec3 local;
varying flat vec3 eye_local;

void vertex() {
	local = VERTEX;
	eye_local = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

float density(vec3 p) {
	float d = 0.0;
	if (wing > 0.0) {
		float s = abs(p.x) / half_span, front = mix(edges.x, edges.y, s), back = mix(edges.z, edges.w, s), along = (p.z - front) / max(back - front, 0.3);
		// A thin sheet that starts just behind the front edge, swells toward the back and trails off.
		float thick = (0.35 + 2.7 * smoothstep(0.05, 0.9, along)) * (1.0 - 0.5 * s) * (0.5 + 0.5 * wing), lift = 0.10 + 0.35 * smoothstep(0.3, 1.2, along);
		float sheet = smoothstep(0.10, 0.45, along) * (1.0 - smoothstep(1.0, 1.75, along)) * smoothstep(lift - 0.12, lift + 0.10, p.y) * (1.0 - smoothstep(thick * 0.4, thick, p.y));
		d += sheet * smoothstep(1.02, 0.78, s) * smoothstep(0.08, 0.24, s) * wing * 1.5;
	}
	if (cone > 0.0) {
		// Opens toward the back and ends abruptly, where the air snaps back to normal pressure.
		float r = length(p.xy * vec2(0.82, 1.0)), t = (p.z + 2.6) / 5.2, wide = mix(1.0, 4.9, clamp(t, 0.0, 1.0));
		d += smoothstep(0.0, 0.35, t) * (1.0 - smoothstep(0.93, 1.0, t)) * smoothstep(0.35, 0.92, r / wide) * (1.0 - smoothstep(0.92, 1.04, r / wide)) * cone * 0.8;
	}
	if (d <= 0.004) {
		return 0.0;
	}
	vec3 q = vec3(p.x, p.y, p.z - flown);
	// Streaks along the flow, much longer than they are wide.
	float puff = texture(puff_map, q * vec3(0.42, 0.50, 0.075)).r * 0.6 + texture(puff_map, q * vec3(1.3, 1.5, 0.22)).r * 0.4;
	return clamp(d * (0.15 + 1.9 * puff) - (1.0 - puff) * 0.66, 0.0, 1.0);
}

void fragment() {
	vec3 dir = normalize(local - eye_local), step_in = 1.0 / dir;
	vec3 a = (box_middle - box_half - eye_local) * step_in, b = (box_middle + box_half - eye_local) * step_in, lo = min(a, b), hi = max(a, b);
	float t0 = max(max(max(lo.x, lo.y), lo.z), 0.0), t1 = min(min(hi.x, hi.y), hi.z);
	vec4 seen = INV_PROJECTION_MATRIX * vec4(vec3(SCREEN_UV, textureLod(depth_map, SCREEN_UV, 0.0).r) * 2.0 - 1.0, 1.0);
	t1 = min(t1, length(seen.xyz / seen.w));
	if (t1 <= t0) {
		discard;
	}
	const int STEPS = 14;
	float jitter = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715)))), dt = (t1 - t0) / float(STEPS), through = 1.0, light = 0.0;
	for (int i = 0; i < STEPS; i++) {
		vec3 p = eye_local + dir * (t0 + (float(i) + jitter) * dt);
		float d = density(p);
		if (d <= 0.0) {
			continue;
		}
		float block = exp(-d * dt * 0.85);
		// The upper side is in the sun, the lower side in its own shade.
		light += through * (1.0 - block) * (0.62 + 0.38 * smoothstep(0.0, 1.0, p.y));
		through *= block;
		if (through < 0.03) {
			break;
		}
	}
	float alpha = 1.0 - through;
	if (alpha < 0.004) {
		discard;
	}
	vec3 world_dir = normalize((INV_VIEW_MATRIX * vec4(-VIEW, 0.0)).xyz);
	float glow = 0.30 + 0.55 * pow(max(dot(world_dir, sun_dir), 0.0), 6.0);
	ALBEDO = (sun_light * sun_share * glow + sky_light * 0.85) * (light / alpha);
	ALPHA = alpha * 0.90;
}
