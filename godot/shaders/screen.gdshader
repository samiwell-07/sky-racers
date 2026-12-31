shader_type spatial;
render_mode ambient_light_disabled, skip_vertex_transform;

#include "cabin.gdshaderinc"

// A lit screen behind glass, with a few fingerprints.
uniform sampler2D page_0 : filter_linear, repeat_disable;
uniform sampler2D page_1 : filter_linear, repeat_disable;
uniform sampler2D page_2 : filter_linear, repeat_disable;
uniform sampler2D page_3 : filter_linear, repeat_disable;
// Set against the camera's exposure, so screens look equally bright at noon and at night.
uniform float brightness = 1.0;

varying vec3 spot;
varying vec3 facing;

void vertex() {
	spot = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	facing = normalize(mat3(MODEL_MATRIX) * NORMAL);
	PLACE_IN_COCKPIT(spot, facing)
}

void fragment() {
	HELMET_WINDOW
	vec2 at = vec2(fract(UV.x * 4.0), UV.y);
	vec3 shown = UV.x < 0.25 ? textureLod(page_0, at, 0.0).rgb : (UV.x < 0.5 ? textureLod(page_1, at, 0.0).rgb : (UV.x < 0.75 ? textureLod(page_2, at, 0.0).rgb : textureLod(page_3, at, 0.0).rgb));
	shown = pow(shown, vec3(2.2));
	// The fine grid of pixels, seen only up close.
	vec2 dots = abs(fract(UV * vec2(2048.0, 512.0)) - 0.5);
	float grid = 1.0 - 0.25 * smoothstep(0.3, 0.5, max(dots.x, dots.y)) * (1.0 - smoothstep(0.4, 1.2, fwidth(UV.y) * 512.0));
	vec4 smear = texture(noise_map, spot.xy * 7.0), print = texture(noise_map, spot.xy * 31.0);
	float dirt = smoothstep(0.6, 0.85, smear.r) * (0.4 + print.g);
	vec3 view = normalize(eye - spot), n = normalize(mat3(to_world) * facing), v = mat3(to_world) * view;
	float rim = 0.045 + 0.95 * pow(1.0 - clamp(dot(n, v), 0.0, 1.0), 5.0);
	vec3 mirror = surroundings(reflect(-v, n), 0.12 + dirt * 0.3) * rim * depth_shade(spot);
	gloss_color = vec3(0.02);
	gloss_metal = 0.0;
	gloss_rough = 0.16 + dirt * 0.35;
	ALBEDO = vec3(0.006);
	SPECULAR = 0.0;
	EMISSION = shown * brightness * grid + mirror + sky_light * dirt * 0.012;
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
