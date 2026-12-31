shader_type spatial;
render_mode unshaded, fog_disabled, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// Rain as a pilot sees it: drops hang almost still in the air and the jet races through them, so
// they become streaks that spread from the point it flies to. Each layer is a tube of drops around
// the line of flight; where a view ray meets the tube tells which drop it sees.
uniform sampler2D depth_map : hint_depth_texture, filter_nearest, repeat_disable;
// Direction the drops come from, and how fast (m/s).
uniform vec3 toward = vec3(0.0, 1.0, 0.0);
uniform vec3 across = vec3(1.0, 0.0, 0.0);
uniform float speed = 10.0;
uniform float flown = 0.0;
uniform float amount = 0.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void fragment() {
	vec4 seen = INV_PROJECTION_MATRIX * vec4(vec3(SCREEN_UV, textureLod(depth_map, SCREEN_UV, 0.0).r) * 2.0 - 1.0, 1.0);
	float limit = length(seen.xyz / seen.w);
	vec3 dir = normalize((INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 0.0)).xyz);
	float along = dot(dir, toward), side = sqrt(max(1.0 - along * along, 0.000001));
	vec3 up = cross(toward, across);
	float turn = atan(dot(dir, up), dot(dir, across)) / 6.2831853 + 0.5, sum = 0.0;
	// A camera's shutter is open for about 1/70 s.
	float streak = max(0.12, speed / 70.0);
	for (int i = 0; i < 4; i++) {
		float radius = 6.0 * pow(1.75, float(i)), cells = 90.0 * pow(1.45, float(i)), z = radius * along / side + flown;
		if (radius / side > limit) {
			continue;
		}
		float cell = floor(turn * cells), length_of = streak * 2.2 + 5.0;
		z += hash(vec2(cell, float(i))) * length_of * 7.0;
		float row = floor(z / length_of), h = hash(vec2(cell + float(i) * 57.0, row));
		if (h > amount * 0.75) {
			continue;
		}
		float x = abs(fract(turn * cells) - 0.3 - 0.4 * hash(vec2(row, cell))) / cells * 6.2831853 * radius, y = abs(fract(z / length_of) - 0.5) * length_of;
		// Never thinner than a pixel, but fainter instead.
		float pixel = radius / side * 0.0011, thick = max(0.006, pixel);
		sum += smoothstep(thick, thick * 0.3, x) * smoothstep(streak * 0.5, streak * 0.35, y) * 0.006 / thick * (1.0 - 0.15 * float(i));
	}
	vec3 light = sky_light * 1.5 + sun_light * 0.25;
	ALBEDO = light;
	ALPHA = clamp(sum * 0.42, 0.0, 0.5) * smoothstep(0.02, 0.10, side);
}