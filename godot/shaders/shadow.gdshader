shader_type spatial;
render_mode unshaded, fog_disabled, blend_mul, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// The soft shadow of one tree, rock or building, laid over the ground. Each instance's matrix is not
// a matrix but a description: column 0 = (radius or half width, height, kind), column 1 = the
// ground's normal, column 2 = (half depth, cos, sin of the heading), column 3 = the place.
// Kinds: 0 conifer, 1 broadleaf, 2 rock, 3 building, 4 the foot of a tower (its shadow is in the shade map).
uniform float reach = 1100.0;

varying vec2 at;
varying flat vec4 shape;
varying flat vec3 turn;
varying flat float strength;

void vertex() {
	vec3 a = MODEL_MATRIX[0].xyz, n = MODEL_MATRIX[1].xyz, c = MODEL_MATRIX[2].xyz, root = MODEL_MATRIX[3].xyz;
	float up = max(sun_dir.y, 0.05), slope = length(sun_dir.xz) / up;
	// Low sun: very long shadows get cut, they would leave the ground.
	float run = a.z > 3.5 ? 0.0 : min(a.y * slope, a.y * 2.6);
	float wide = (a.z > 2.5 ? length(vec2(a.x, c.x)) : a.x) * 1.35 + 0.4;
	vec2 dir = -normalize(sun_dir.xz + vec2(1e-5)), side = vec2(-dir.y, dir.x);
	at = vec2(mix(-wide, run + wide, VERTEX.x), VERTEX.z * wide);
	vec2 flat_at = dir * at.x + side * at.y;
	vec3 p = root + vec3(flat_at.x, 0.1 - dot(n.xz, flat_at) / max(n.y, 0.3), flat_at.y);
	float dist = length(p - CAMERA_POSITION_WORLD);
	shape = vec4(a, run);
	// The building's own axes, seen from the shadow's.
	turn = vec3(c.x, c.y * dir.x - c.z * dir.y, c.y * dir.y + c.z * dir.x);
	float sun = dot(sun_light, vec3(0.3, 0.55, 0.15)) * max(dot(n, sun_dir), 0.0), sky = dot(sky_light, vec3(0.3, 0.55, 0.15));
	strength = 1.0 - smoothstep(reach * 0.6, reach, dist);
	float lit = sun_visible(root + vec3(0.0, 3.0, 0.0));
	shape.w = run;
	// Share of light that comes straight from the sun.
	turn.x = c.x;
	COLOR = vec4(sun * lit / (sun * lit + sky), lit, 0.0, 1.0);
	strength *= 1.0 - haze_amount(CAMERA_POSITION_WORLD, p);
	// A little toward the eye, so the ground never cuts it.
	p += normalize(CAMERA_POSITION_WORLD - p) * min(0.25 + dist * 0.012, 6.0);
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(p, 1.0);
}

void fragment() {
	float r = shape.x, tall = shape.y, kind = shape.z, mask = 0.0;
	for (int i = 0; i < 7; i++) {
		float t = float(i) / 6.0;
		vec2 q = at - vec2(shape.w * t, 0.0);
		// Edges get softer the higher the part that throws them.
		float soft = 0.12 + t * 0.35, d;
		if (kind > 2.5) {
			vec2 b = abs(vec2(q.x * turn.y + q.y * turn.z, q.x * turn.z - q.y * turn.y)) - vec2(r, turn.x);
			d = 1.0 + max(b.x, b.y) / (1.0 + tall * t * 0.12 + 0.6);
			soft = 1.0;
		} else {
			float size = kind < 0.5 ? r * (1.05 - t) : (kind < 1.5 ? r * (t < 0.3 ? 0.14 : sin(clamp((t - 0.25) / 0.75, 0.0, 1.0) * 2.7 + 0.3)) : r);
			d = length(q) / max(size, 0.12);
		}
		mask = max(mask, 1.0 - smoothstep(1.0 - soft, 1.0 + soft * 0.6, d));
	}
	mask *= step(kind, 3.5);
	// The sky's light is missing right around the foot, even without sun.
	float foot = kind > 2.5 ? length(max(abs(vec2(at.x * turn.y + at.y * turn.z, at.x * turn.z - at.y * turn.y)) - vec2(r, turn.x), vec2(0.0))) / 2.2 : length(at) / max(r, 0.3);
	float close = exp(-foot * foot * 2.2) * 0.42;
	ALBEDO = vec3(1.0) - vec3(0.96, 0.93, 0.86) * mask * COLOR.r * strength * 0.94;
	ALBEDO *= 1.0 - close * strength;
}
