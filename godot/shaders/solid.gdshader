shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"
#include "leave_out.gdshaderinc"

// Rocks, concrete, stone and roofs: a flat color, with a photo's texture on top.
uniform sampler2DArray ground_color : source_color, filter_linear_mipmap, repeat_enable;
uniform int photo_layer = 2;
uniform float photo_strength = 1.0;
uniform float photo_size = 14.0;

varying vec3 world_pos;
varying vec3 world_normal;
varying float lit;

void vertex() {
	VERTEX *= kept(MODEL_MATRIX[3].xyz);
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
	vec3 light = sky_light * (0.6 + 0.4 * world_normal.y) + sun_light * lit * (max(sun_dir.y, 0.0) * 0.07 + clamp(dot(world_normal, sun_dir), 0.0, 1.0)) + landing_light(world_pos, world_normal);
	ALBEDO = mix(albedo * light, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
