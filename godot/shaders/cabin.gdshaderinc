// Cockpit parts. They live around the pilot's eyes, not at their place in the world: far from the
// world's center, positions are only precise to about a millimeter, which would make a cockpit shake.
#include "gloss.gdshaderinc"
#include "helmet.gdshaderinc"

uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
// From the cockpit to the camera, and to the world.
uniform mat4 to_view;
uniform mat4 to_world;
// The camera in the cockpit.
uniform vec3 eye;
// Green lamps at night, 0..1.
uniform float flood = 0.0;
// How far the pilot's eyes open up for the shade in here.
uniform float gain = 1.0;

// Drawn as if everything were bigger and farther away: it looks the same, but the camera no longer has
// to see things a hand away, which would leave no precision for the depth of far mountains.
const float CLOSE_UP = 5.0;

#define PLACE_IN_COCKPIT(p, n) \
	in_shadow = IN_SHADOW_PASS ? 1.0 : 0.0; \
	if (IN_SHADOW_PASS) { \
		VERTEX = (VIEW_MATRIX * (to_world * vec4(p, 1.0))).xyz; \
		NORMAL = normalize(mat3(VIEW_MATRIX) * (mat3(to_world) * (n))); \
		POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0); \
	} else { \
		VERTEX = (to_view * vec4(p, 1.0)).xyz; \
		NORMAL = normalize(mat3(to_view) * (n)); \
		POSITION = PROJECTION_MATRIX * vec4(VERTEX * CLOSE_UP, 1.0); \
	}

// Tilts a normal by a height map h (meters) without texture coordinates.
vec3 bumped(vec3 n, vec3 p, float h) {
	vec3 dx = dFdx(p), dy = dFdy(p), r1 = cross(dy, n), r2 = cross(n, dx);
	float det = dot(dx, r1);
	return normalize(abs(det) * n - sign(det) * (dFdx(h) * r1 + dFdy(h) * r2));
}

// Less light reaches the floor of the cockpit.
// Light bounces around in the cabin, and the pilot's eyes adapt to its shade: hence more than 1.
float depth_shade(vec3 p) {
	return mix(0.75, 2.2, smoothstep(-0.72, -0.12, p.y)) * gain;
}

// Light in the shade of the cabin. Outdoors that light is blue; in here it has bounced off grey
// walls, sunlit parts and the pilot's suit first, so it is almost white.
vec3 cabin_light(vec3 albedo, float metal, float rough, vec3 n, vec3 view, float open) {
	float grey = dot(sky_light, vec3(0.3, 0.5, 0.2));
	vec3 fill = mix(sky_light, vec3(grey), 0.72) * vec3(1.05, 1.0, 0.93) + sun_light * max(sun_dir.y, 0.05) * 0.055 * sun_share;
	vec3 f0 = mix(vec3(0.04), albedo, metal);
	float nv = clamp(dot(n, view), 0.0, 1.0);
	vec3 f = f0 + (max(vec3(1.0 - rough), f0) - f0) * pow(1.0 - nv, 5.0);
	vec3 seen = surroundings(reflect(-view, n), rough);
	seen = mix(seen, vec3(dot(seen, vec3(0.3, 0.5, 0.2))), 0.4);
	return (albedo * (1.0 - metal) * fill * (0.74 + 0.26 * n.y) * open + seen * f * mix(1.0, 0.45, rough) * min(open, 1.0));
}

// Fades a fine pattern out before it gets smaller than a pixel.
float fine_detail(vec2 q, float size) {
	return 1.0 - smoothstep(0.25, 0.7, max(length(dFdx(q)), length(dFdy(q))) / size);
}
