shader_type spatial;
render_mode unshaded, skip_vertex_transform, blend_add, cull_disabled, depth_draw_never, fog_disabled, shadows_disabled;

#include "cabin.gdshaderinc"

// Glass that only adds light: the head-up display's plate and the canopy.
// The head-up picture is placed by viewing direction, not by position on the glass, so it seems to
// float far away over the landscape and stays put when the pilot's head moves.
uniform sampler2D picture : filter_linear, repeat_disable;
uniform bool head_up = false;
uniform float brightness = 1.0;
// Width of the head-up picture in radians.
const float FIELD = 0.41888;

varying vec3 spot;
varying vec3 facing;

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	facing = normalize(mat3(MODEL_MATRIX) * NORMAL);
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	if (helmet > 0.5) {
		discard;
	}
	vec3 view = normalize(eye - spot), n = normalize(mat3(to_world) * facing), v = mat3(to_world) * view;
	n = dot(n, v) < 0.0 ? -n : n;
	float rim = pow(1.0 - clamp(dot(n, v), 0.0, 1.0), 4.0);
	float toward = max(dot(-v, sun_dir), 0.0);
	vec4 smear = texture(noise_map, spot.xy * 1.3 + spot.z), fine = texture(noise_map, spot.yx * vec2(9.0, 23.0) + spot.z * 7.0);
	vec3 color = surroundings(reflect(-v, n), 0.08) * (0.012 + 0.3 * rim);
	// Fine scratches and dust light up around the sun.
	float scratch = smoothstep(0.62, 0.95, fine.r * 0.6 + smear.g * 0.4);
	color += sun_light * sun_share * scratch * (pow(toward, 14.0) * 0.045 + pow(toward, 220.0) * 0.25);
	if (head_up) {
		vec2 at = vec2(atan(-view.x, view.z), atan(-view.y, view.z));
		vec2 uv = vec2(at.x, -at.y) / FIELD + 0.5;
		float ink = texture(picture, uv).g + texture(picture, uv, 2.0).g * 0.35;
		vec2 inside = step(vec2(0.0), uv) * step(uv, vec2(1.0));
		color += vec3(0.16, 1.0, 0.34) * ink * inside.x * inside.y * brightness;
		// Bright edge of the plate.
		vec2 edge = abs(UV - 0.5) * 2.0;
		color += sky_light * smoothstep(0.965, 0.99, max(edge.x, edge.y)) * 0.22;
	}
	ALBEDO = color;
	ALPHA = 1.0;
}
