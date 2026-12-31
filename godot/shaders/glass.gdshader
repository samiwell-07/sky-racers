shader_type spatial;
render_mode ambient_light_disabled, depth_draw_opaque, cull_back;

#include "gloss.gdshaderinc"
#include "close_up.gdshaderinc"

// Canopy glass: mostly a reflection of the sky, tinted, clearer when looking straight through.
uniform vec3 tint : source_color = vec3(0.3, 0.24, 0.1);
uniform float strength = 0.45;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	CLOSE_UP_POSITION
}

void fragment() {
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz), view = normalize(CAMERA_POSITION_WORLD - world_pos);
	float rim = pow(1.0 - clamp(dot(n, view), 0.0, 1.0), 4.0);
	vec3 seen = surroundings(reflect(-view, n), 0.03);
	gloss_color = vec3(1.0);
	gloss_metal = 0.0;
	gloss_rough = 0.12;
	ALBEDO = vec3(0.0);
	SPECULAR = 0.0;
	EMISSION = seen * (0.12 + 0.88 * rim) + tint * sky_light * 0.22;
	ALPHA = clamp(strength + rim * 0.6, 0.0, 1.0);
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	vec3 unused = vec3(0.0);
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, unused, SPECULAR_LIGHT);
}
