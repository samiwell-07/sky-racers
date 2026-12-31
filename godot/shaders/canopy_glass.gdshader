shader_type spatial;
render_mode unshaded, skip_vertex_transform, blend_add, cull_disabled, depth_draw_never, fog_disabled, shadows_disabled;

#include "cabin.gdshaderinc"

// The canopy: covers the whole view, so nearly everything is worked out per corner. Only around the
// sun do fine scratches and dust light up, and only there do they cost anything.
varying vec3 spot;
varying vec3 shine;

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 facing = normalize(mat3(MODEL_MATRIX) * NORMAL), n = normalize(mat3(to_world) * facing), v = mat3(to_world) * normalize(eye - spot);
	n = dot(n, v) < 0.0 ? -n : n;
	float rim = pow(1.0 - clamp(dot(n, v), 0.0, 1.0), 4.0);
	shine = surroundings(reflect(-v, n), 0.08) * (0.012 + 0.3 * rim);
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	vec3 color = shine;
	float toward = dot(mat3(to_world) * normalize(spot - eye), sun_dir);
	if (toward > 0.72) {
		float scratch = smoothstep(0.62, 0.95, texture(noise_map, spot.yx * vec2(9.0, 23.0) + spot.z * 7.0).r * 0.6 + texture(noise_map, spot.xy * 1.3 + spot.z).g * 0.4);
		color += sun_light * sun_share * scratch * (pow(toward, 14.0) * 0.045 + pow(toward, 220.0) * 0.25);
	}
	ALBEDO = color;
	ALPHA = 1.0;
}