shader_type spatial;
render_mode ambient_light_disabled, specular_disabled;

#include "air.gdshaderinc"

// Rocks, concrete, stone and roofs: a flat color, with a photo's texture on top.
uniform sampler2DArray ground_color : source_color, filter_linear_mipmap, repeat_enable;
uniform int photo_layer = 2;
uniform float photo_strength = 1.0;
uniform float photo_size = 14.0;

varying vec3 world_pos;
varying vec3 world_normal;
varying float lit;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	lit = sun_visible(world_pos + vec3(0.0, 6.0, 0.0));
}

void fragment() {
	vec3 albedo = COLOR.rgb;
	if (photo_strength > 0.0) {
		vec3 p = world_pos / photo_size, a = abs(world_normal);
		vec2 uv = a.y > 0.6 ? p.xz : (a.x > a.z ? p.zy : p.xy);
		vec3 photo = texture(ground_color, vec3(uv, float(photo_layer))).rgb;
		float grey = dot(photo, vec3(0.33));
		albedo *= mix(vec3(1.0), mix(photo, vec3(grey), 0.6) * (photo_layer == 2 ? 1.0 : 3.6), photo_strength);
	}
	ALBEDO = albedo;
	ROUGHNESS = 1.0;
	EMISSION = albedo * (sky_light * (0.6 + 0.4 * world_normal.y) + sun_light * max(sun_dir.y, 0.0) * 0.07 * lit);
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	DIFFUSE_LIGHT += clamp(dot(NORMAL, LIGHT), 0.0, 1.0) * ATTENUATION * LIGHT_COLOR * lit / PI;
}
